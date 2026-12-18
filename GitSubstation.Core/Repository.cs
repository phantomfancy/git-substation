using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public record Remote(string Name, string Url)
{
    /// <summary>按名称查找远端。未指定名称时沿用首个远端，显式输入优先于已保存的值。</summary>
    public static Remote Resolve(List<Remote>? remotes, string? name, string? url, string defaultName)
    {
        Remote? existing = name == null ? remotes?.FirstOrDefault() : remotes?.Find(remote => remote.Name == name);
        return new Remote(name ?? existing?.Name ?? defaultName, url ?? existing?.Url ?? "");
    }
}
public record SvnBranchInfo(string Path, long? Revision);

public record Repository(string Directory, string Current, List<Branch> Branches,
    List<Remote> GitRemotes, List<Remote> SvnRemotes, List<SvnBranch> Mappings,
    Dictionary<string, string> Candidates, HashSet<string> Refs)
{
    /// <summary>已配置 fetch，但没有本地分支关联的 SVN 映射。</summary>
    public IEnumerable<SvnBranch> UnassignedSvnMappings =>
        Mappings.Where(mapping => !Branches.Any(branch => branch.Svn == mapping));

    /// <summary>从 git-svn-id 恢复映射，沿用历史恢复的本地分支命名约定。</summary>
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
                Svn = SvnBranch.FromPath(svn, path, SvnBranch.TrackingFor(branch.Local))
            };
        }
    }
}

public sealed partial class GitSvnConfigurator(Tools tools)
{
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

        // With --null, Git separates records with NUL and each key from its value with LF.
        string settings = Git("config", "--local", "--null", "--list");
        var config = settings.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Select(entry => entry.Split('\n', 2))
            .ToLookup(parts => parts[0], parts => parts.Length == 2 ? parts[1] : "");

        var gitRemotes = new List<Remote>();
        var svnRemotes = new List<Remote>();
        foreach (var setting in config)
        {
            // Remote names may themselves contain dots.
            Match key = Regex.Match(setting.Key, @"^(remote|svn-remote)\.(.+)\.url$");
            if (!key.Success)
            {
                continue;
            }

            string name = key.Groups[2].Value;
            string url = setting.First();
            if (key.Groups[1].Value == "remote")
            {
                gitRemotes.Add(new Remote(name, url));
            }
            else
            {
                svnRemotes.Add(new Remote(name, SvnUrl(url)));
            }
        }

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
