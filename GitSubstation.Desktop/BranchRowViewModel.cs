using CommunityToolkit.Mvvm.ComponentModel;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

/// <summary>一行可编辑的分支映射。Original 只记录打开仓库时的值，新行没有原始分支。</summary>
public sealed partial class BranchRowViewModel : ObservableObject
{
    public Branch? Original { get; }
    public string? HistoryUrl { get; }

    [ObservableProperty] public partial string LocalName { get; set; } = "";
    [ObservableProperty] public partial string SvnPath { get; set; } = "";
    [ObservableProperty] public partial string TrackingRef { get; set; } = "";
    [ObservableProperty] public partial string GitName { get; set; } = "";

    // 用户手改后即使名称恰好与默认值相同，也不再跟随下一次选中的路径。
    private bool _automaticTracking;

    partial void OnTrackingRefChanged(string value) => _automaticTracking = false;

    public BranchRowViewModel(Branch? original = null, string? historyUrl = null)
    {
        Original = original;
        HistoryUrl = historyUrl;
        if (original != null)
        {
            LocalName = original.Local;
            GitName = original.Git?.Name ?? "";
            if (original.Svn != null)
            {
                SetSvnMapping(original.Svn);
            }
        }
    }

    internal BranchInput ToInput()
    {
        string path = SvnPath.Trim();
        string tracking = TrackingRef.Trim();
        string git = GitName.Trim();
        return new BranchInput(LocalName.Trim(), path == "" ? null : path,
            _automaticTracking || tracking == "" ? null : tracking, git == "" ? null : git);
    }

    internal void SetSvnMapping(SvnBranch svn, bool automatic = false)
    {
        // 表格用点表示远端根目录，空白则表示解除关联。
        SvnPath = svn.Path == "" ? "." : svn.Path;
        TrackingRef = svn.Tracking;
        _automaticTracking = automatic;
    }
}
