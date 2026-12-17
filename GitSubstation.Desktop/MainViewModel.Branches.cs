using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

public sealed partial class MainViewModel
{
    // 每个窗口独立维护分支表，界面根据集合通知增删行控件。
    public ObservableCollection<BranchRowViewModel> Rows { get; } = [];
    [ObservableProperty] public partial BranchRowViewModel? Primary { get; set; }

    /// <summary>首行只预填本地名 main，默认跟踪引用等选定 SVN 路径后再生成。</summary>
    public BranchRowViewModel AddBranch()
    {
        var row = new BranchRowViewModel();
        if (Rows.Count == 0 && IsNew && !FromGit)
        {
            row.LocalName = "main";
        }

        Rows.Add(row);
        if (Rows.Count == 1)
        {
            Primary = row;
        }
        return row;
    }

    public void RemoveBranch(BranchRowViewModel row)
    {
        // 已有本地分支只能修改映射，移除行不应删除本地分支。
        if (row.Original != null)
        {
            return;
        }

        Rows.Remove(row);
        if (Primary == row)
        {
            Primary = Rows.FirstOrDefault();
        }
    }

    /// <summary>行内选择只改目标行，批量选择先匹配本地同名分支。</summary>
    public void ApplyGitSelection(string[] selected, BranchRowViewModel? target = null)
    {
        foreach (string branchName in selected)
        {
            BranchRowViewModel? line = target;
            if (line == null)
            {
                line = Rows.FirstOrDefault(row => row.LocalName.Trim() == branchName);
            }

            if (line == null)
            {
                line = Rows.FirstOrDefault(row => row.LocalName.Trim() == "") ?? AddBranch();
            }

            if (line.LocalName.Trim() == "")
            {
                line.LocalName = branchName;
            }
            line.GitName = branchName;
        }
    }

    /// <summary>按 SVN 路径回填映射，保留用户手动填写的引用。</summary>
    public void ApplySvnSelection(string[] selected, BranchRowViewModel? target = null)
    {
        Remote svn = Svn;
        // 先选了其他分支时，仍把用户预填的本地名称留给默认 SVN 分支。
        BranchRowViewModel? reservedLine = null;
        if (IsNew && !FromGit && Primary?.SvnPath.Trim() == "")
        {
            reservedLine = Primary;
        }
        string? defaultPath = SvnBranch.PreferredPath(selected);
        foreach (string path in selected)
        {
            var (localName, trackingName) = SvnBranch.SuggestNames(svn, path);

            BranchRowViewModel? line = target ?? Rows.FirstOrDefault(row => row.SvnPath.Trim() == path);
            if (line == null && path == defaultPath)
            {
                line = reservedLine;
            }

            line ??= Rows.FirstOrDefault(row =>
                row != reservedLine && row.LocalName.Trim() == localName && row.SvnPath.Trim() == "");

            if (line == null)
            {
                localName = Branch.GetAvailableName(localName, Rows.Select(row => row.LocalName.Trim()));
                line = Rows.FirstOrDefault(row => row.LocalName.Trim() == "") ?? AddBranch();
            }

            if (line.LocalName.Trim() == "")
            {
                line.LocalName = localName;
            }

            // 切换分支时，只有原先自动生成的引用随路径更新。
            string tracking = line.TrackingRef.Trim();
            string previousPath = line.SvnPath.Trim();
            bool usedDefaultRef = line.Original == null && previousPath != "" &&
                tracking == SvnBranch.SuggestNames(svn, previousPath).Tracking;

            if (tracking == "" || usedDefaultRef)
            {
                IEnumerable<string> otherRefs = Rows.Where(other => other != line)
                    .Select(other => other.TrackingRef.Trim());
                line.TrackingRef = Branch.GetAvailableName(trackingName, otherRefs);
            }

            line.SvnPath = path;
        }
    }

    /// <summary>把编辑中的行转换为 Core 输入，直接执行与导出共用这一份转换规则。</summary>
    public Branch[] ReadBranches()
    {
        var branches = new List<Branch>();

        // 表头只编辑第一组远端，其他分支关联的远端沿用仓库原值。
        Remote svn = Svn;
        Remote git = Git;
        Remote? firstSvn = Repository?.SvnRemotes.FirstOrDefault();
        Remote? firstGit = Repository?.GitRemotes.FirstOrDefault();
        foreach (BranchRowViewModel row in Rows)
        {
            SvnBranch? svnBranch = null;
            string path = row.SvnPath.Trim();
            if (path != "")
            {
                Remote? remote = row.Original?.Svn?.Remote;
                if (remote == null || remote == firstSvn)
                {
                    remote = svn;
                }

                string tracking = row.TrackingRef.Trim();
                svnBranch = SvnBranch.FromPath(remote, path, tracking == "" ? null : tracking);
            }

            GitBranch? gitBranch = null;
            if (row.GitName.Trim() != "")
            {
                Remote? remote = row.Original?.Git?.Remote;
                if (remote == null || remote == firstGit)
                {
                    remote = git;
                }

                gitBranch = new GitBranch(remote, row.GitName.Trim());
            }

            branches.Add(new Branch(row.LocalName.Trim(), svnBranch, gitBranch));
        }

        return branches.ToArray();
    }
}
