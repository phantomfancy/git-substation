using GitSubstation.Core;

namespace GitSubstation.Desktop;

internal interface IBranchRow
{
    Branch? Original { get; }
    string LocalName { get; set; }
    string SvnPath { get; set; }
    string TrackingRef { get; set; }
    string GitName { get; set; }
}

internal sealed class BranchMappings(IEnumerable<IBranchRow> rows, Func<IBranchRow> addRow)
{
    public void Apply(string url, bool isSvn, string[] selected, IBranchRow? target, IBranchRow? activeLine, bool fromSvn)
    {
        if (isSvn)
        {
            IBranchRow? reservedLine = null;
            if (fromSvn && activeLine?.SvnPath == "")
            {
                reservedLine = activeLine;
            }

            ApplySvnSelection(url, selected, target, reservedLine);
        }
        else
        {
            foreach (string branchName in selected)
            {
                IBranchRow? match = target ?? rows.FirstOrDefault(row => row.LocalName == branchName);
                IBranchRow line = GetOrCreateLine(match, branchName);
                line.GitName = branchName;
            }
        }
    }

    private static string GetSvnBranchName(string url, string path)
    {
        string name = (path == "." ? url : path).TrimEnd('/').Split('/').Last();
        if (path.StartsWith("../", StringComparison.Ordinal) && url.EndsWith("/" + name, StringComparison.Ordinal))
        {
            // A sibling such as ../team/Orbit shares the project's directory name.
            return path.Split('/').First(part => part != "..");
        }

        return name;
    }

    private static string GetAvailableName(string name, IEnumerable<string> usedNames)
    {
        string candidate = name;
        int suffix = 2;
        while (usedNames.Contains(candidate))
        {
            candidate = $"{name}-{suffix++}";
        }

        return candidate;
    }

    private void ApplySvnSelection(string url, string[] selected, IBranchRow? target, IBranchRow? reservedLine)
    {
        // Reserve the prefilled local branch even if another SVN branch was selected first.
        string? defaultPath = selected.MinBy(DefaultBranchPriority);
        foreach (string path in selected)
        {
            string branchName = GetSvnBranchName(url, path);
            string localName = branchName.Equals("trunk", StringComparison.OrdinalIgnoreCase) ? "main" : branchName;

            IBranchRow? match = target ?? rows.FirstOrDefault(row => row.SvnPath == path);
            if (match == null && path == defaultPath)
            {
                match = reservedLine;
            }

            match ??= rows.FirstOrDefault(row =>
                row != reservedLine && row.LocalName == localName && row.SvnPath == "");

            IBranchRow line = GetOrCreateLine(match, localName);
            SetSvnBranch(line, url, path, branchName);
        }
    }

    private static int DefaultBranchPriority(string path)
    {
        if (path == ".")
        {
            return 0;
        }

        return path.Split('/').Last().ToLowerInvariant() switch
        {
            "trunk" => 1,
            "main" => 2,
            _ => 3
        };
    }

    private IBranchRow GetOrCreateLine(IBranchRow? line, string localName)
    {
        if (line == null)
        {
            localName = GetAvailableName(localName, rows.Select(row => row.LocalName));
            line = rows.FirstOrDefault(row => row.LocalName == "") ?? addRow();
        }

        if (line.LocalName == "")
        {
            line.LocalName = localName;
        }

        return line;
    }

    private void SetSvnBranch(IBranchRow line, string url, string path, string branchName)
    {
        string tracking = line.TrackingRef;
        string previousPath = line.SvnPath;
        bool usedDefaultRef = line.Original == null && previousPath != "" &&
            tracking == "svn/" + GetSvnBranchName(url, previousPath);

        if (tracking == "" || usedDefaultRef)
        {
            IEnumerable<string> otherRefs = rows.Where(other => other != line)
                .Select(other => other.TrackingRef);
            line.TrackingRef = GetAvailableName("svn/" + branchName, otherRefs);
        }

        line.SvnPath = path;
    }

    public static Branch ReadBranch(IBranchRow line, Remote svn, Remote git, Repository? repository)
    {
        string local = line.LocalName;
        string path = line.SvnPath;
        string tracking = line.TrackingRef;
        string upstream = line.GitName;

        // The form edits only the first remote of each kind. Preserve mappings to other remotes.
        Remote? svnRemote = line.Original?.Svn?.Remote;
        if (svnRemote == null || svnRemote == repository?.SvnRemotes.FirstOrDefault())
        {
            svnRemote = svn;
        }

        Remote? gitRemote = line.Original?.Git?.Remote;
        if (gitRemote == null || gitRemote == repository?.GitRemotes.FirstOrDefault())
        {
            gitRemote = git;
        }

        SvnBranch? svnBranch = null;
        if (path != "")
        {
            if (tracking == "")
            {
                tracking = "svn/" + GetSvnBranchName(svnRemote.Url, path);
            }

            svnBranch = new SvnBranch(svnRemote, path == "." ? "" : path, tracking);
        }

        GitBranch? gitBranch = upstream == "" ? null : new GitBranch(gitRemote, upstream);
        return new Branch(local, svnBranch, gitBranch);
    }
}
