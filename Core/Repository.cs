using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GitSubstation.Core;

public record Remote(string Name, string Url);
public record GitBranch(Remote Remote, string Name)
{
    public string Ref => $"refs/remotes/{Remote.Name}/{Name}";
}

public record SvnBranch(Remote Remote, string Path, string Tracking)
{
    public string Url => (Remote.Url.TrimEnd('/') + "/" + Path.Trim('/')).TrimEnd('/');
    public string Ref => $"refs/remotes/{Tracking}";
    internal string Fetch => $"{Path.Trim('/')}:{Ref}";
}

public record Branch(string Local, SvnBranch? Svn, GitBranch? Git);
public record Repository(string Directory, string Current, List<Branch> Branches,
    List<Remote> GitRemotes, List<Remote> SvnRemotes, List<SvnBranch> Mappings,
    Dictionary<string, string> Candidates, HashSet<string> Refs)
{
    public IEnumerable<Branch> FromHistory(Remote svn)
    {
        var root = svn.Url.TrimEnd('/');
        if (root == "") yield break;
        foreach (var branch in Branches)
        {
            if (!Candidates.TryGetValue(branch.Local, out var url)) continue;
            if (url != root && !url.StartsWith(root + "/", StringComparison.Ordinal)) continue;
            var path = url[root.Length..].TrimStart('/');
            yield return branch with { Svn = new(svn, path, "svn/" + branch.Local) };
        }
    }
}

public sealed partial class GitSvnConfigurator(Tools tools)
{
    // Native svn.exe and the MSYS build of git-svn use different file URLs.
    public static string SvnUrl(string url) => OperatingSystem.IsWindows()
        ? Regex.Replace(url, "^file:///([A-Za-z]):/", m => $"file:///{m.Groups[1].Value.ToLowerInvariant()}/")
        : url;

    private Command Svn(string url, params string[] args)
    {
        if (OperatingSystem.IsWindows())
            url = Regex.Replace(url, "^file:///([A-Za-z])/", "file:///$1:/");
        return new Command(tools.Svn, [..args, "--non-interactive", "--", url]);
    }

    public string[] ListSvnBranches(string projectUrl)
    {
        string[] Children(string url) =>
            XDocument.Parse(Svn(url, "list", "--xml", "--depth", "immediates").Run()).Descendants("entry")
                .Where(e => (string?)e.Attribute("kind") == "dir")
                .Select(e => e.Element("name")!.Value).ToArray();

        static bool IsContainer(string name) => name.Equals("branches", StringComparison.OrdinalIgnoreCase)
            || name.Equals("branch", StringComparison.OrdinalIgnoreCase);

        var root = projectUrl.TrimEnd('/');
        var entries = Children(root);
        var name = root.Split('/').Last();
        if (IsContainer(name)) return entries;
        if (Regex.IsMatch(name, @"(?i)^tags?$")) return [];

        var branches = new HashSet<string>();
        foreach (var container in entries.Where(IsContainer))
            foreach (var child in Children($"{root}/{container}"))
                branches.Add($"{container}/{child}");

        // Keep the standard layout fast. Other projects may use sibling copies or nested project roots.
        if (branches.Count == 0)
            FindSvnBranchesInHistory(root, branches);
        branches.UnionWith(entries.Where(e => e.Equals("trunk", StringComparison.OrdinalIgnoreCase)));

        // A directory copied within a branch is not another branch.
        bool InsideBranch(string path)
        {
            for (int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
                if (branches.Contains(path[..slash])) return true;
            return false;
        }
        return branches.Where(p => !InsideBranch(p))
            .OrderByDescending(p => p.Split('/').Last().Equals("trunk", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => p, StringComparer.Ordinal).ToArray();
    }

    private static (string Root, string Project) BranchScope(string path)
    {
        var match = Regex.Match(path, @"(?i)/(?:branch(?:es)?/(?<project>.+)|(?<project>trunk))$");
        var project = match.Groups["project"].Value;
        return project == "" ? (path, "") : (path[..^(project.Length + 1)], project);
    }

    private void FindSvnBranchesInHistory(string url, HashSet<string> branches)
    {
        var entry = XDocument.Parse(Svn(url, "info", "--xml").Run()).Root!.Element("entry")!;
        if ((string?)entry.Attribute("kind") != "dir") return;
        var path = Uri.UnescapeDataString(entry.Element("relative-url")!.Value[1..]).TrimEnd('/');
        if (Regex.IsMatch(path, @"(?i)(^|/)tags?(/|$)")) return;
        // A copy changes the destination, so the source's log alone cannot show its branches.
        var (scope, project) = BranchScope(path);
        if (project != "") url = BranchScope(url).Root;
        Svn(url, "log", "--xml", "-q", "-v", "--stop-on-copy", "-r", "0:HEAD").Run(
            readOutput: output => branches.UnionWith(ReadBranchHistory(output, scope, project)));
    }

    internal static IEnumerable<string> ReadBranchHistory(TextReader output, string scope, string project)
    {
        var origins = new Dictionary<string, string>();

        string? Relative(string absolute)
        {
            if (absolute == scope) return ".";
            if (!absolute.StartsWith(scope + "/", StringComparison.Ordinal)) return null;
            var relative = absolute[(scope.Length + 1)..];
            return Regex.IsMatch(relative, @"(?i)(^|/)tags?(/|$)") ? null : relative;
        }

        // Read directory changes in revision order without loading the entire log into memory.
        using var log = XmlReader.Create(output);
        while (log.ReadToFollowing("path"))
        {
            // Older servers may omit kind. Only follow unknown nodes when tracing a known directory.
            var kind = log.GetAttribute("kind");
            if (kind == "file" || (kind != "dir" && project == "")) continue;
            var action = log.GetAttribute("action");
            if (action == "M") continue;
            var source = log.GetAttribute("copyfrom-path");
            if (Relative(log.ReadString()) is not { } target) continue;
            if (action is "D" or "R")
            {
                var removed = origins.Keys.Where(k => k == target || k.StartsWith(target + "/", StringComparison.Ordinal));
                foreach (var key in removed.ToArray()) origins.Remove(key);
            }
            if (action == "D") continue;
            if (source != null)
            {
                var from = Relative(source) ?? source;
                origins.TryAdd(from, from);
                origins[target] = origins[from];
            }
            else if (project == "" && Regex.IsMatch(target, @"(?i)(^|/)(trunk|branch(es)?/[^/]+)$"))
                origins.TryAdd(target, target);
        }

        if (project == "")
        {
            if (origins.Count == 0) yield return ".";
            foreach (var branch in origins.Keys)
                if (!branch.StartsWith('/')) yield return branch;
            yield break;
        }
        yield return ".";
        if (!origins.TryGetValue(project, out var family)) yield break;
        var up = string.Concat(Enumerable.Repeat("../", project.Split('/').Length));
        foreach (var (branch, origin) in origins)
            if (origin == family && branch != project && !branch.StartsWith('/'))
                yield return up + branch;
    }

    public string[] ListGit(string url) =>
        Lines(new Command(tools.Git, ["ls-remote", "--heads", "--", url]).Run())
            .Select(line => line.Split("refs/heads/", 2)[1]).ToArray();

    private static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private string? HistoryUrl(string directory, string reference)
    {
        var history = new Command(tools.Git, ["log", "-1", "--first-parent",
            "--grep=^git-svn-id: ", "--format=%B", reference]).Run(directory);
        var id = Regex.Match(history, @"(?m)^git-svn-id: (.+)@\d+ [\da-fA-F-]+");
        return id.Success ? id.Groups[1].Value : null;
    }

    public Repository Open(string directory)
    {
        string Git(params string[] args) => new Command(tools.Git, args).Run(directory);
        var root = Git("rev-parse", "--show-toplevel");
        var config = Git("config", "--local", "--null", "--list")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\n', 2))
            .ToLookup(parts => parts[0], parts => parts.ElementAtOrDefault(1) ?? "");

        List<Remote> Remotes(string prefix) => config
            .Where(group => group.Key.StartsWith(prefix) && group.Key.EndsWith(".url"))
            .Select(group => new Remote(group.Key[prefix.Length..^4], group.First())).ToList();

        var git = Remotes("remote.");
        var svn = Remotes("svn-remote.");
        var mappings = new List<SvnBranch>();
        foreach (var remote in svn)
        foreach (var fetch in config[$"svn-remote.{remote.Name}.fetch"])
        {
            var pair = fetch.Split(":refs/remotes/", 2);
            if (pair.Length == 2) mappings.Add(new(remote, pair[0], pair[1]));
        }

        var candidates = new Dictionary<string, string>();
        var branches = new List<Branch>();
        var refs = Lines(Git("for-each-ref", "--format=%(refname)", "refs/remotes")).ToHashSet();
        var current = "";
        foreach (var line in Lines(Git("for-each-ref", "--format=%(HEAD)%(refname:strip=2)", "refs/heads")))
        {
            var local = line[1..];
            if (line[0] == '*') current = local;
            var upstream = git.Find(r => r.Name == config[$"branch.{local}.remote"].FirstOrDefault());
            var merge = config[$"branch.{local}.merge"].FirstOrDefault();
            var link = upstream != null && merge?.StartsWith("refs/heads/") == true
                ? new GitBranch(upstream, merge[11..]) : null;
            SvnBranch? mapping = null;
            if (HistoryUrl(root, $"refs/heads/{local}") is { } url)
            {
                mapping = mappings.Find(m => m.Url == url);
                if (mapping == null) candidates.Add(local, url);
            }
            branches.Add(new(local, mapping, link));
        }
        return new(root, current, branches, git, svn, mappings, candidates, refs);
    }
}
