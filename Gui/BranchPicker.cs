using Avalonia.Controls;
using Avalonia.Interactivity;
using GitSubstation.Core;

namespace GitSubstation.Gui;

public partial class BranchPicker : Window
{
    private readonly List<string> selected = [];

    public BranchPicker(GitSvnConfigurator core, string url, bool svn, bool multiple)
    {
        InitializeComponent();
        Title = svn ? "选择 SVN 分支" : "选择 Git 分支";
        Current.Text = url;
        Confirm.IsVisible = multiple;
        Confirm.IsEnabled = false;
        Info.Text = "正在查询分支…";
        Opened += async (_, _) =>
        {
            try
            {
                var branches = await Task.Run(() => svn ? core.ListSvnBranches(url) : core.ListGit(url));
                foreach (var branch in branches) AddBranch(branch, multiple);
                Info.Text = branches.Length == 0 ? "未找到分支" : $"共 {branches.Length} 个分支";
            }
            catch (Exception ex) { Info.Text = ex.Message; }
        };
    }

    private void AddBranch(string branch, bool multiple)
    {
        var check = new CheckBox { Content = branch == "." ? Current.Text?.TrimEnd('/').Split('/').Last() : branch };
        check.Click += (_, _) =>
        {
            if (!multiple) { Close(new[] { branch }); return; }
            if (check.IsChecked == true) selected.Add(branch);
            else selected.Remove(branch);
            Confirm.IsEnabled = selected.Count > 0;
            Info.Text = $"已选 {selected.Count} 个分支";
        };
        Entries.Children.Add(check);
    }

    private void Accept(object? sender, RoutedEventArgs e) => Close(selected.ToArray());
}
