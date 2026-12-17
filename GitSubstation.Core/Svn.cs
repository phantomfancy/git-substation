using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace GitSubstation.Core;

public sealed partial class GitSvnConfigurator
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

        var baseUri = new Uri(root + "/");
        var results = new List<SvnBranchInfo>();
        foreach (var (path, revision) in branches)
        {
            if (InsideBranch(path, branches))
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

    private string[] ListDirectories(string url)
    {
        string xml = Svn(url, "list", "--xml", "--depth", "immediates").Run();
        return XDocument.Parse(xml).Descendants("entry")
            .Where(entry => (string?)entry.Attribute("kind") == "dir")
            .Select(entry => entry.Element("name")!.Value)
            .ToArray();
    }

    private static bool IsBranchContainer(string name) => name.Equals("branches", StringComparison.OrdinalIgnoreCase)
        || name.Equals("branch", StringComparison.OrdinalIgnoreCase);

    // A directory copied within a branch is not another branch.
    private static bool InsideBranch(string path, Dictionary<string, long?> branches)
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
        if (!match.Success)
        {
            return (path, "");
        }

        int slash = match.Groups["project"].Index - 1;
        return (path[..slash], project);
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
}
