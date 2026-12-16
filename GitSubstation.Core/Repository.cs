using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GitSubstation.Core;

public record Remote(string Name, string Url);
public record SvnBranchInfo(string Path, long? Revision);

public record GitBranch(Remote Remote, string Name)
{
    public string Ref => $"refs/remotes/{Remote.Name}/{Name}";
}

public record SvnBranch(Remote Remote, string Path, string Tracking)
{
    // git-svn-id contains the escaped URL even when the fetch path is plain text.
    public string Url
    {
        get
        {
            string url = Remote.Url.TrimEnd('/') + "/" + Path.Trim('/');
            return GitSvnConfigurator.EncodedUrl(url.TrimEnd('/'));
        }
    }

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
        string root = GitSvnConfigurator.EncodedUrl(svn.Url).TrimEnd('/');
        if (root == "")
        {
            yield break;
        }

        foreach (Branch branch in Branches)
        {
            if (!Candidates.TryGetValue(branch.Local, out string? url))
            {
                continue;
            }

            if (url != root && !url.StartsWith(root + "/", StringComparison.Ordinal))
            {
                continue;
            }

            string path = Uri.UnescapeDataString(url[root.Length..].TrimStart('/'));
            yield return branch with
            {
                Svn = new SvnBranch(svn, path, "svn/" + branch.Local)
            };
        }
    }
}

public sealed partial class GitSvnConfigurator(Tools tools)
{
    // Native svn.exe and the MSYS build of git-svn use different file URLs.
    public static string SvnUrl(string url)
    {
        if (OperatingSystem.IsWindows())
        {
            url = Regex.Replace(url, "^file:///([A-Za-z]):/", m => $"file:///{m.Groups[1].Value.ToLowerInvariant()}/");
        }

        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.ToString() : url;
    }

    internal static string EncodedUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsoluteUri : url;

    private Command Svn(string url, params string[] args)
    {
        if (OperatingSystem.IsWindows())
        {
            url = Regex.Replace(url, "^file:///([A-Za-z])/", "file:///$1:/");
        }

        // Windows svn writes UTF-8 XML to stdout but uses the system code page for diagnostics.
        Encoding? errorEncoding = OperatingSystem.IsWindows() ? Encoding.GetEncoding(0) : null;
        return new Command(tools.Svn, [.. args, "--non-interactive", "--", EncodedUrl(url)], errorEncoding);
    }

    public SvnBranchInfo[] ListSvnBranches(string projectUrl)
    {
        string[] ListDirectories(string url)
        {
            string xml = Svn(url, "list", "--xml", "--depth", "immediates").Run();
            return XDocument.Parse(xml).Descendants("entry")
                .Where(entry => (string?)entry.Attribute("kind") == "dir")
                .Select(entry => entry.Element("name")!.Value)
                .ToArray();
        }

        static bool IsBranchContainer(string name) => name.Equals("branches", StringComparison.OrdinalIgnoreCase)
            || name.Equals("branch", StringComparison.OrdinalIgnoreCase);

        string root = projectUrl.TrimEnd('/');
        string[] entries = ListDirectories(root);
        string name = root.Split('/').Last();
        if (Regex.IsMatch(name, @"(?i)^tags?$"))
        {
            return [];
        }

        var branches = new Dictionary<string, long?>();
        if (IsBranchContainer(name))
        {
            foreach (string entry in entries)
            {
                branches.Add(entry, null);
            }
        }
        else
        {
            foreach (string container in entries.Where(IsBranchContainer))
            {
                foreach (string child in ListDirectories($"{root}/{container}"))
                {
                    branches.Add($"{container}/{child}", null);
                }
            }

            if (branches.Count == 0)
            {
                FindSvnBranchesInHistory(root, branches);
            }

            foreach (string entry in entries.Where(entry => entry.Equals("trunk", StringComparison.OrdinalIgnoreCase)))
            {
                branches.TryAdd(entry, null);
            }
        }

        // A directory copied within a branch is not another branch.
        bool InsideBranch(string path)
        {
            for (int slash = path.IndexOf('/'); slash >= 0; slash = path.IndexOf('/', slash + 1))
            {
                if (branches.ContainsKey(path[..slash]))
                {
                    return true;
                }
            }

            return false;
        }

        var baseUri = new Uri(root + "/");
        var results = new List<SvnBranchInfo>();
        foreach (var (path, revision) in branches)
        {
            if (InsideBranch(path))
            {
                continue;
            }

            long? creationRevision = revision;
            if (creationRevision == null)
            {
                string branchUrl = new Uri(baseUri, path).AbsoluteUri;
                creationRevision = FirstRevision(branchUrl, "--stop-on-copy");
            }

            results.Add(new SvnBranchInfo(path, creationRevision));
        }

        return results.OrderBy(branch => branch.Revision ?? long.MaxValue)
            .ThenByDescending(branch => branch.Path.Split('/').Last().Equals("trunk", StringComparison.OrdinalIgnoreCase))
            .ThenBy(branch => branch.Path, StringComparer.Ordinal)
            .ToArray();
    }

    // Branch listings stop at the copy. Imports must include the source history.
    private long? FirstRevision(string url, params string[] options)
    {
        string log = Svn(url, ["log", "--xml", "-q", .. options, "-r", "0:HEAD", "--limit", "1"]).Run();
        return (long?)XDocument.Parse(log).Root?.Element("logentry")?.Attribute("revision");
    }

    private static (string Root, string Project) BranchScope(string path)
    {
        Match match = Regex.Match(path, @"(?i)/(?:branch(?:es)?/(?<project>.+)|(?<project>trunk))$");
        string project = match.Groups["project"].Value;
        return project == "" ? (path, "") : (path[..^(project.Length + 1)], project);
    }

    private void FindSvnBranchesInHistory(string url, Dictionary<string, long?> branches)
    {
        string info = Svn(url, "info", "--xml").Run();
        XElement entry = XDocument.Parse(info).Root!.Element("entry")!;
        if ((string?)entry.Attribute("kind") != "dir")
        {
            return;
        }

        string path = Uri.UnescapeDataString(entry.Element("relative-url")!.Value[1..]).TrimEnd('/');
        if (Regex.IsMatch(path, @"(?i)(^|/)tags?(/|$)"))
        {
            return;
        }

        // A copy changes the destination, so the source's log alone cannot show its branches.
        var (scope, project) = BranchScope(path);
        if (project != "")
        {
            url = BranchScope(url).Root;
        }

        Svn(url, "log", "--xml", "-q", "-v", "--stop-on-copy", "-r", "0:HEAD").Run(readOutput: output =>
        {
            foreach (SvnBranchInfo branch in ReadBranchHistory(output, scope, project))
            {
                branches.Add(branch.Path, branch.Revision);
            }
        });
    }

    internal static IEnumerable<SvnBranchInfo> ReadBranchHistory(TextReader output, string scope, string project)
    {
        var origins = new Dictionary<string, (string Origin, long? Revision)>();

        string? RelativePath(string absolute)
        {
            if (absolute == scope)
            {
                return ".";
            }

            if (!absolute.StartsWith(scope + "/", StringComparison.Ordinal))
            {
                return null;
            }

            string relative = absolute[(scope.Length + 1)..];
            return Regex.IsMatch(relative, @"(?i)(^|/)tags?(/|$)") ? null : relative;
        }

        // Read directory changes in revision order without loading the entire log into memory.
        using XmlReader log = XmlReader.Create(output);
        long? revision = null;
        long? firstRevision = null;
        while (log.Read())
        {
            if (log.NodeType != XmlNodeType.Element)
            {
                continue;
            }

            if (log.Name == "logentry")
            {
                revision = long.TryParse(log.GetAttribute("revision"), out long number) ? number : null;
                firstRevision ??= revision;
            }

            if (log.Name != "path")
            {
                continue;
            }

            // Older servers may omit kind. Only follow unknown nodes when tracing a known directory.
            string? kind = log.GetAttribute("kind");
            if (kind == "file" || (kind != "dir" && project == ""))
            {
                continue;
            }

            string? action = log.GetAttribute("action");
            if (action == "M")
            {
                continue;
            }

            string? source = log.GetAttribute("copyfrom-path");
            string? target = RelativePath(log.ReadString());
            if (target == null)
            {
                continue;
            }

            if (action is "D" or "R")
            {
                string[] removed = origins.Keys
                    .Where(path => path == target || path.StartsWith(target + "/", StringComparison.Ordinal))
                    .ToArray();
                foreach (string key in removed)
                {
                    origins.Remove(key);
                }
            }

            if (action == "D")
            {
                continue;
            }

            if (source != null)
            {
                string from = RelativePath(source) ?? source;
                origins.TryAdd(from, (from, null));
                origins[target] = (origins[from].Origin, revision);
            }
            else if (target == project || (project == "" && Regex.IsMatch(target, @"(?i)(^|/)(trunk|branch(es)?/[^/]+)$")))
            {
                origins.TryAdd(target, (target, revision));
            }
        }

        if (project == "")
        {
            // A directly addressed project can have no layout or copy history.
            if (origins.Count == 0)
            {
                yield return new SvnBranchInfo(".", firstRevision);
            }

            foreach (var (branch, info) in origins)
            {
                if (!branch.StartsWith('/'))
                {
                    yield return new SvnBranchInfo(branch, info.Revision);
                }
            }

            yield break;
        }

        if (!origins.TryGetValue(project, out var current))
        {
            yield return new SvnBranchInfo(".", null);
            yield break;
        }
        yield return new SvnBranchInfo(".", current.Revision);
        string parentPrefix = string.Concat(Enumerable.Repeat("../", project.Split('/').Length));
        foreach (var (branch, info) in origins)
        {
            if (info.Origin == current.Origin && branch != project && !branch.StartsWith('/'))
            {
                yield return new SvnBranchInfo(parentPrefix + branch, info.Revision);
            }
        }
    }

    public string[] ListGit(string url)
    {
        var command = new Command(tools.Git, ["ls-remote", "--heads", "--", url]);
        return Lines(command.Run()).Select(line => line.Split("refs/heads/", 2)[1]).ToArray();
    }

    private static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    private string? HistoryUrl(string directory, string reference)
    {
        string history = new Command(tools.Git, ["log", "-1", "--first-parent",
            "--grep=^git-svn-id: ", "--format=%B", reference]).Run(directory);
        Match id = Regex.Match(history, @"(?m)^git-svn-id: (.+)@\d+ [\da-fA-F-]+");
        return id.Success ? EncodedUrl(id.Groups[1].Value) : null;
    }

    public Repository Open(string directory)
    {
        string Git(params string[] args) => new Command(tools.Git, args).Run(directory);
        string root = Git("rev-parse", "--show-toplevel");
        ILookup<string, string> config = Git("config", "--local", "--null", "--list")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\n', 2))
            .ToLookup(parts => parts[0], parts => parts.ElementAtOrDefault(1) ?? "");

        List<Remote> ReadRemotes(string prefix) => config
            .Where(group => group.Key.StartsWith(prefix) && group.Key.EndsWith(".url"))
            .Select(group => new Remote(group.Key[prefix.Length..^4], group.First())).ToList();

        List<Remote> gitRemotes = ReadRemotes("remote.");
        List<Remote> svnRemotes = ReadRemotes("svn-remote.")
            .Select(remote => remote with { Url = SvnUrl(remote.Url) })
            .ToList();

        var mappings = new List<SvnBranch>();
        foreach (Remote remote in svnRemotes)
        {
            foreach (string fetch in config[$"svn-remote.{remote.Name}.fetch"])
            {
                string[] pair = fetch.Split(":refs/remotes/", 2);
                if (pair.Length == 2)
                {
                    mappings.Add(new SvnBranch(remote, pair[0], pair[1]));
                }
            }
        }

        var candidates = new Dictionary<string, string>();
        var branches = new List<Branch>();
        HashSet<string> remoteRefs = Lines(Git("for-each-ref", "--format=%(refname)", "refs/remotes")).ToHashSet();
        string current = "";
        string localRefs = Git("for-each-ref", "--format=%(HEAD)%(refname:strip=2)", "refs/heads");
        foreach (string line in Lines(localRefs))
        {
            string local = line[1..];
            if (line[0] == '*')
            {
                current = local;
            }

            string? remoteName = config[$"branch.{local}.remote"].FirstOrDefault();
            Remote? upstream = gitRemotes.Find(remote => remote.Name == remoteName);
            string? mergeRef = config[$"branch.{local}.merge"].FirstOrDefault();
            GitBranch? gitBranch = null;
            const string headsPrefix = "refs/heads/";
            if (upstream != null && mergeRef?.StartsWith(headsPrefix) == true)
            {
                gitBranch = new GitBranch(upstream, mergeRef[headsPrefix.Length..]);
            }

            SvnBranch? mapping = null;
            string? url = HistoryUrl(root, headsPrefix + local);
            if (url != null)
            {
                mapping = mappings.Find(branch => branch.Url == url);
                if (mapping == null)
                {
                    candidates.Add(local, url);
                }
            }

            branches.Add(new Branch(local, mapping, gitBranch));
        }

        return new Repository(root, current, branches, gitRemotes, svnRemotes, mappings, candidates, remoteRefs);
    }
}
