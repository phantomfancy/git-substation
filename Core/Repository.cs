using System.Text.RegularExpressions;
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

    private string Svn(string url, params string[] args)
    {
        if (OperatingSystem.IsWindows())
            url = Regex.Replace(url, "^file:///([A-Za-z])/", "file:///$1:/");
        return new Command(tools.Svn, [..args, "--non-interactive", "--", url]).Run();
    }

    public string[] ListSvn(string url) =>
        XDocument.Parse(Svn(url, "list", "--xml")).Descendants("entry")
            .Where(e => (string?)e.Attribute("kind") == "dir")
            .Select(e => e.Element("name")!.Value).ToArray();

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
