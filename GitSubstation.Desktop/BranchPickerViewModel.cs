using CommunityToolkit.Mvvm.ComponentModel;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

/// <summary>Path 是写入映射的值，Label 可包含修订号，不能用作分支路径。</summary>
public sealed record BranchChoice(string Path, string Label, bool IsCurrent = false);

public sealed partial class BranchPickerViewModel(string title, string url, bool multiple) : ObservableObject
{
    public string Title { get; } = title;
    public string Url { get; } = url;
    public bool Multiple { get; } = multiple;
    public List<string> Selected { get; } = [];

    [ObservableProperty] public partial BranchChoice[] Choices { get; private set; } = [];
    [ObservableProperty] public partial string Status { get; private set; } = Strings.LoadingBranches;

    internal async Task LoadGitAsync(Tools tools)
    {
        try
        {
            var core = new GitSvnConfigurator(tools);
            string[] branches = await Task.Run(() => core.ListGit(Url));
            Choices = branches.Select(name => new BranchChoice(name, name)).ToArray();
            Status = Choices.Length == 0 ? Strings.NoBranches : string.Format(Strings.BranchCount, Choices.Length);
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    internal async Task LoadSvnAsync(Tools tools, string? current)
    {
        try
        {
            var core = new GitSvnConfigurator(tools);
            SvnBranchInfo[] branches = await Task.Run(() => core.ListSvnBranches(Url));
            string rootName = Url.TrimEnd('/').Split('/').Last();
            if (string.IsNullOrEmpty(current))
            {
                current = ".";
            }

            // 保留 Core 的分支点排序。根目录显示项目名，选中后仍提交相对路径“.”。
            var choices = new List<BranchChoice>();
            foreach (SvnBranchInfo branch in branches)
            {
                string name = branch.Path == "." ? rootName : branch.Path;
                string label = branch.Revision is long revision ? $"r{revision}   {name}" : name;
                choices.Add(new BranchChoice(branch.Path, label, branch.Path == current));
            }
            Choices = choices.ToArray();
            Status = Choices.Length == 0 ? Strings.NoBranches : string.Format(Strings.BranchCount, Choices.Length);
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
    }

    /// <summary>多选保留用户勾选顺序，用于决定分支表的新增行顺序。</summary>
    public void SetSelected(string path, bool selected)
    {
        if (selected)
        {
            Selected.Add(path);
        }
        else
        {
            Selected.Remove(path);
        }
        Status = string.Format(Strings.SelectedCount, Selected.Count);
    }
}
