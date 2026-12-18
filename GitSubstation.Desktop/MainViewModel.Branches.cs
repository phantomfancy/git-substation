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

    private BranchMappings CreateMappings()
    {
        // 窗口只展示第一组远端，其他远端的映射由 Core 保留。
        return new BranchMappings(Svn, Git, Repository)
        {
            Entries = Rows.Select(row => row.ToInput()).ToList(),
            EditedSvn = Repository?.SvnRemotes.FirstOrDefault(),
            EditedGit = Repository?.GitRemotes.FirstOrDefault()
        };
    }

    /// <summary>行内选择指定目标，批量选择由 Core 匹配已有分支。</summary>
    public void ApplyGitSelection(string[] selected, BranchRowViewModel? target = null)
    {
        BranchMappings mappings = CreateMappings();
        BranchInput? destination = target == null ? null : mappings.Entries[Rows.IndexOf(target)];
        mappings.AddGitBranches(selected, destination);
        for (int i = 0; i < mappings.Entries.Count; i++)
        {
            BranchInput input = mappings.Entries[i];
            BranchRowViewModel row = i < Rows.Count ? Rows[i] : AddBranch();
            row.LocalName = input.Local;
            row.GitName = input.GitName ?? "";
        }
    }

    public void ApplySvnSelection(string[] selected, BranchRowViewModel? target = null)
    {
        BranchMappings mappings = CreateMappings();
        BranchInput? destination = target == null ? null : mappings.Entries[Rows.IndexOf(target)];
        BranchInput? preferred = null;
        if (IsNew && !FromGit && Primary?.SvnPath.Trim() == "")
        {
            preferred = mappings.Entries[Rows.IndexOf(Primary)];
        }

        Branch[] branches = mappings.AddSvnBranches(selected, destination, preferred);
        DisplaySvnMappings(mappings, branches);
    }

    private void DisplaySvnMappings(BranchMappings mappings, Branch[] branches)
    {
        // Core 保留输入顺序并在末尾追加新映射，原行和默认选中状态可以直接复用。
        for (int i = 0; i < branches.Length; i++)
        {
            if (branches[i].Svn is SvnBranch svn)
            {
                BranchRowViewModel row = i < Rows.Count ? Rows[i] : AddBranch();
                row.LocalName = branches[i].Local;
                row.SetSvnMapping(svn, automatic: mappings.Entries[i].Tracking == null);
            }
        }
    }

    /// <summary>直接执行和导出都按当前输入一次性确定映射。</summary>
    public Branch[] ReadBranches() => CreateMappings().Resolve();
}
