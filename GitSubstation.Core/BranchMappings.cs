namespace GitSubstation.Core;

/// <summary>
/// 一条尚未解析的映射。路径或上游为 null 表示不关联，SVN 路径“.”表示远端根目录。
/// Tracking 为 null 表示由 Core 命名，显式名称不参与自动改名。
/// </summary>
public sealed class BranchInput(string local, string? svnPath = null, string? tracking = null, string? gitName = null)
{
    public string Local { get; internal set; } = local;
    public string? SvnPath { get; internal set; } = svnPath;
    public string? Tracking { get; internal set; } = tracking;
    public string? GitName { get; internal set; } = gitName;
}

/// <summary>在一组输入上合并远端分支，生成配置所需的映射。整个过程不读写仓库。</summary>
public sealed class BranchMappings(Remote svn, Remote git, Repository? repository = null)
{
    public List<BranchInput> Entries { get; init; } = [];

    // 只有正在编辑的远端会被替换，其他远端仍沿用原分支的关联。
    public Remote? EditedSvn { get; init; }
    public Remote? EditedGit { get; init; }

    /// <summary>优先关联同名本地分支。指定目标时，只更新该分支的 Git 上游。</summary>
    public void AddGitBranches(IEnumerable<string> names, BranchInput? target = null)
    {
        foreach (string name in names)
        {
            BranchInput? entry = target ?? Entries.Find(item => item.Local == name);
            if (entry == null)
            {
                entry = Entries.Find(item => item.Local == "");
            }

            if (entry == null)
            {
                entry = new BranchInput(name);
                Entries.Add(entry);
            }
            else if (entry.Local == "")
            {
                entry.Local = name;
            }

            entry.GitName = name;
        }
    }

    /// <summary>按路径匹配已有映射，优先将默认 SVN 分支关联到预留的本地分支。</summary>
    public Branch[] AddSvnBranches(string[] paths, BranchInput? target = null, BranchInput? preferred = null)
    {
        string? defaultPath = SvnBranch.PreferredPath(paths);
        foreach (string path in paths)
        {
            string local = SvnBranch.SuggestNames(svn, path).Local;
            BranchInput? entry = target ?? Entries.Find(item => item.SvnPath == path);
            if (entry == null && path == defaultPath)
            {
                entry = preferred;
            }

            // 先选中的其他分支不能占用预留名称，即使它们也叫 trunk。
            entry ??= Entries.Find(item => item != preferred && item.Local == local && item.SvnPath == null);
            entry ??= Entries.Find(item => item != preferred && item.Local == "" && item.SvnPath == null);
            if (entry == null)
            {
                entry = new BranchInput("");
                Entries.Add(entry);
            }

            if (entry.Local == "")
            {
                entry.Local = Branch.GetAvailableName(local, Entries.Select(item => item.Local));
            }
            entry.SvnPath = path;
        }
        return Resolve();
    }

    /// <summary>只补全尚未关联的 SVN 分支，保留输入中编辑过的路径和 Git 上游。</summary>
    public int FillFromHistory()
    {
        if (repository == null)
        {
            return 0;
        }

        int count = 0;
        foreach (Branch branch in repository.FromHistory(svn))
        {
            BranchInput? entry = Entries.Find(item => item.Local == branch.Local);
            if (entry == null || entry.SvnPath != null || branch.Svn == null)
            {
                continue;
            }

            entry.SvnPath = branch.Svn.Path == "" ? "." : branch.Svn.Path;
            entry.Tracking ??= branch.Svn.Tracking;
            count++;
        }
        return count;
    }

    /// <summary>按输入顺序分配自动引用。显式名称原样保留，重复时由配置阶段报错。</summary>
    public Branch[] Resolve()
    {
        // 先占用显式名称，避免自动命名抢走排在后面的手写引用。
        var occupied = new HashSet<string>();
        foreach (BranchInput entry in Entries)
        {
            if (entry.SvnPath != null && entry.Tracking != null)
            {
                occupied.Add(entry.Tracking);
            }
        }

        var branches = new List<Branch>();
        foreach (BranchInput entry in Entries)
        {
            Branch? original = repository?.Branches.Find(branch => branch.Local == entry.Local);
            SvnBranch? svnBranch = null;
            if (entry.SvnPath != null)
            {
                Remote remote = svn;
                if (EditedSvn != null && original?.Svn != null && original.Svn.Remote != EditedSvn)
                {
                    remote = original.Svn.Remote;
                }

                svnBranch = SvnBranch.FromPath(remote, entry.SvnPath, entry.Tracking);
                if (entry.Tracking == null)
                {
                    // 重复编辑同一路径时可复用原引用，不能因它已存在就再加一次序号。
                    IEnumerable<string> used = occupied;
                    if (repository != null)
                    {
                        string url = svnBranch.Url;
                        used = used.Concat(repository.Mappings.Where(mapping => mapping.Url != url)
                            .Select(mapping => mapping.Tracking));
                    }

                    string tracking = Branch.GetAvailableName(svnBranch.Tracking, used);
                    occupied.Add(tracking);
                    svnBranch = svnBranch with { Tracking = tracking };
                }
            }

            GitBranch? gitBranch = null;
            if (entry.GitName != null)
            {
                Remote remote = git;
                if (EditedGit != null && original?.Git != null && original.Git.Remote != EditedGit)
                {
                    remote = original.Git.Remote;
                }
                gitBranch = new GitBranch(remote, entry.GitName);
            }
            branches.Add(new Branch(entry.Local, svnBranch, gitBranch));
        }
        return branches.ToArray();
    }
}
