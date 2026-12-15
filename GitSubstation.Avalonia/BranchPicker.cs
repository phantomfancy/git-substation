using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using GitSubstation.Core;

namespace GitSubstation.Avalonia;

public partial class BranchPicker : Window
{
    private readonly List<string> _selected = [];

    public BranchPicker(GitSvnConfigurator core, string url, bool svn, bool multiple, string current)
    {
        InitializeComponent();
        Title = svn ? "选择 SVN 分支" : "选择 Git 分支";
        Current.Text = url;
        Confirm.IsVisible = multiple;
        Confirm.IsEnabled = false;
        Info.Text = "正在查询分支…";
        Opened += async (_, _) => await LoadBranchesAsync(core, url, svn, multiple, current);
    }

    private async Task LoadBranchesAsync(GitSvnConfigurator core, string url, bool isSvn, bool multiple, string current)
    {
        try
        {
            if (isSvn)
            {
                SvnBranchInfo[] branches = await Task.Run(() => core.ListSvnBranches(url));
                foreach (SvnBranchInfo branch in branches)
                {
                    string name = branch.Path == "." ? url.TrimEnd('/').Split('/').Last() : branch.Path;
                    string label = branch.Revision is long rev ? $"r{rev}   {name}" : name;
                    AddBranch(branch.Path, label, multiple, branch.Path == current);
                }
            }
            else
            {
                string[] branches = await Task.Run(() => core.ListGit(url));
                foreach (string branch in branches)
                {
                    AddBranch(branch, branch, multiple, false);
                }
            }

            int count = Entries.Children.Count;
            Info.Text = count == 0 ? "未找到分支" : $"共 {count} 个分支";
        }
        catch (Exception ex)
        {
            Info.Text = ex.Message;
        }
    }

    private void AddBranch(string branch, string label, bool multiple, bool current)
    {
        var check = new CheckBox { Content = label };
        if (current)
        {
            check.FontWeight = FontWeight.Bold;
        }

        check.Click += (_, _) =>
        {
            if (!multiple)
            {
                Close(new[] { branch });
                return;
            }

            if (check.IsChecked == true)
            {
                _selected.Add(branch);
            }
            else
            {
                _selected.Remove(branch);
            }

            Confirm.IsEnabled = _selected.Count > 0;
            Info.Text = $"已选 {_selected.Count} 个分支";
        };
        Entries.Children.Add(check);
    }

    private void Accept(object? sender, RoutedEventArgs e) => Close(_selected.ToArray());
}
