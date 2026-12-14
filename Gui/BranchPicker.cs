using Avalonia.Controls;
using Avalonia.Interactivity;
using GitSubstation.Core;

namespace GitSubstation.Gui;

public partial class BranchPicker : Window
{
    private readonly HashSet<string> selected = [];
    private readonly GitSvnConfigurator core;
    private readonly string url;
    private readonly bool svn;
    private readonly bool multiple;
    private string path = "";

    public BranchPicker(GitSvnConfigurator core, string url, bool svn, bool multiple)
    {
        InitializeComponent();
        this.core = core;
        this.url = url;
        this.svn = svn;
        this.multiple = multiple;
        Title = svn ? "选择 SVN 目录" : "选择 Git 分支";
        Up.IsVisible = svn;
        Opened += async (_, _) => await Load("");
    }

    private async Task Load(string folder)
    {
        IsEnabled = false;
        Info.Text = "正在读取…";
        try
        {
            var names = await Task.Run(() => svn ? core.ListSvn(url + (folder == "" ? "" : "/" + folder)) : core.ListGit(url));
            path = folder;
            Current.Text = folder == "" ? url : folder;
            Up.IsEnabled = folder != "";
            Entries.Children.Clear();
            if (svn && folder == "") AddItem(".", "根目录", false);
            foreach (var name in names) AddItem(folder == "" ? name : folder + "/" + name, name, svn);
            Info.Text = $"已选 {selected.Count} 项";
        }
        catch (Exception ex) { Info.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private void AddItem(string key, string name, bool browse)
    {
        var row = new DockPanel();
        if (browse)
        {
            var open = new Button { Content = "进入 ›", Classes = { "small" } };
            open.Click += async (_, _) => await Load(key);
            DockPanel.SetDock(open, Dock.Right);
            row.Children.Add(open);
        }
        var check = new CheckBox { Content = name, IsChecked = selected.Contains(key) };
        check.Click += (_, _) =>
        {
            if (check.IsChecked == true)
            {
                if (!multiple) { Close(new[] { key }); return; }
                selected.Add(key);
            }
            else selected.Remove(key);
            Info.Text = $"已选 {selected.Count} 项";
        };
        row.Children.Add(check);
        Entries.Children.Add(row);
    }

    private async void Back(object? sender, RoutedEventArgs e) =>
        await Load(path.Contains('/') ? path[..path.LastIndexOf('/')] : "");

    private void Accept(object? sender, RoutedEventArgs e) => Close(selected.ToArray());
}
