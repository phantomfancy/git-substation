using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;

namespace GitSubstation.Avalonia;

public partial class BranchLine : UserControl
{
    public Branch? Original { get; }
    public BranchLine() => InitializeComponent();
    public BranchLine(Branch branch) : this()
    {
        Original = branch;
        Local.Text = branch.Local;
        Local.IsReadOnly = true;
        SvnBranch.Text = branch.Svn?.Path == "" ? "." : branch.Svn?.Path;
        Tracking.Text = branch.Svn?.Tracking;
        Upstream.Text = branch.Git?.Name;
        Remove.IsVisible = false;
    }
}

public partial class MainWindow : Window
{
    private Tools tools = new();
    private Repository? repository;
    private IEnumerable<BranchLine> Lines => Rows.Children.Cast<BranchLine>();
    private Remote Svn => new(Value(SvnName), GitSvnConfigurator.SvnUrl(Value(SvnUrl)).TrimEnd('/'));
    private Remote Git => new(Value(GitName), Value(GitUrl));
    internal static string Value(TextBox box) => box.Text?.Trim() ?? "";

    public MainWindow()
    {
        InitializeComponent();
        try { tools = Tools.Load(); }
        catch (Exception ex) { Report(ex.Message); }
        AddLine();
    }

    private void Report(string message)
    {
        // git-svn can print several warnings before the actual error.
        var lines = message.Split('\n');
        var error = lines.Skip(1).FirstOrDefault(line =>
            line.StartsWith("Error from SVN,") || line.StartsWith("svn: E") ||
            line.StartsWith("fatal:") || line.StartsWith("error:"));
        Status.Text = error == null ? message : $"{lines[0]}\n{error}";
        ToolTip.SetTip(Status, message);
    }

    private void New(object? sender, RoutedEventArgs e)
    {
        repository = null;
        History.IsVisible = false;
        Rows.Children.Clear();
        Location.IsReadOnly = false;
        BrowseButton.IsEnabled = Source.IsVisible = SourceLabel.IsVisible = true;
        ((RadioButton)Source.Children[0]).IsChecked = true;
        TitleText.Text = "新建仓库";
        GitUrl.Text = SvnUrl.Text = Location.Text = "";
        GitName.Text = "origin";
        SvnName.Text = "svn";
        Report("");
        AddLine();
    }

    private async Task<string?> Folder() =>
        (await StorageProvider.OpenFolderPickerAsync(new() { AllowMultiple = false })).FirstOrDefault()?.TryGetLocalPath();

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        if (await Folder() is { } path) Location.Text = path;
    }

    private async void Open(object? sender, RoutedEventArgs e)
    {
        if (await Folder() is { } path) await Work(() => LoadRepository(path));
    }

    private async Task LoadRepository(string path)
    {
        var repo = await Task.Run(() => new GitSvnConfigurator(tools).Open(path));
        repository = repo;
        History.IsVisible = repo.Candidates.Count > 0;
        TitleText.Text = Path.GetFileName(repo.Directory);
        Location.Text = repo.Directory;
        Location.IsReadOnly = true;
        BrowseButton.IsEnabled = Source.IsVisible = SourceLabel.IsVisible = false;
        GitName.Text = repo.GitRemotes.FirstOrDefault()?.Name ?? "origin";
        GitUrl.Text = repo.GitRemotes.FirstOrDefault()?.Url;
        SvnName.Text = repo.SvnRemotes.FirstOrDefault()?.Name ?? "svn";
        SvnUrl.Text = repo.SvnRemotes.FirstOrDefault()?.Url;
        Rows.Children.Clear();
        foreach (var branch in repo.Branches)
        {
            var line = AddLine(branch);
            line.Primary.IsChecked = branch.Local == repo.Current;
            if (repo.Candidates.TryGetValue(branch.Local, out var url))
            {
                line.SvnBranch.PlaceholderText = "历史 · " + url;
                ToolTip.SetTip(line.SvnBranch, url);
            }
        }
        if (repo.Branches.Count == 0) AddLine();
        Report($"已读取 {repo.Branches.Count} 个本地分支，{repo.Mappings.Count} 条 SVN 映射。");
    }

    private void FillHistory(object? sender, RoutedEventArgs e)
    {
        var count = 0;
        foreach (var branch in repository!.FromHistory(Svn))
        {
            var line = Lines.First(r => r.Original?.Local == branch.Local);
            if (Value(line.SvnBranch) != "") continue;
            line.SvnBranch.Text = branch.Svn!.Path == "" ? "." : branch.Svn.Path;
            line.Tracking.Text = branch.Svn.Tracking;
            count++;
        }
        Report(count == 0 ? "请检查 SVN 地址，未找到可填入的分支。" : $"已填入 {count} 条 SVN 映射。");
    }

    private void Add(object? sender, RoutedEventArgs e) => AddLine().Local.Focus();

    private BranchLine AddLine(Branch? branch = null)
    {
        var line = branch == null ? new BranchLine() : new BranchLine(branch);
        Rows.Children.Add(line);
        line.Primary.IsCheckedChanged += (_, _) =>
        {
            if (line.Primary.IsChecked == true)
                foreach (var other in Lines.Where(r => r != line)) other.Primary.IsChecked = false;
        };
        line.Primary.IsChecked = Rows.Children.Count == 1;
        line.Remove.Click += (_, _) =>
        {
            Rows.Children.Remove(line);
            if (line.Primary.IsChecked == true && Lines.FirstOrDefault() is { } first) first.Primary.IsChecked = true;
        };
        line.PickGit.Click += async (_, _) => await Pick(false, line);
        line.PickSvn.Click += async (_, _) => await Pick(true, line);
        return line;
    }

    private async void AddSvn(object? sender, RoutedEventArgs e) => await Pick(true);
    private async void AddGit(object? sender, RoutedEventArgs e) => await Pick(false);

    private async Task Pick(bool svn, BranchLine? line = null)
    {
        var url = svn ? Svn.Url : Git.Url;
        if (url == "") { Report(svn ? "请先填写 SVN 地址。" : "请先填写 Git 地址。"); return; }
        var active = line ?? Lines.FirstOrDefault(r => r.Primary.IsChecked == true);
        var current = active == null ? "" : Value(active.SvnBranch);
        var picker = new BranchPicker(new(tools), url, svn, line == null, current == "" ? "." : current);
        if (await picker.ShowDialog<string[]?>(this) is not { } selected) return;
        foreach (var item in selected)
        {
            var name = svn ? (item == "." ? url : item).Split('/').Last() : item;
            if (svn && item.StartsWith("../", StringComparison.Ordinal) && url.EndsWith("/" + name, StringComparison.Ordinal))
                name = item.Split('/').First(part => part != "..");
            if (svn && name.Equals("trunk", StringComparison.OrdinalIgnoreCase)) name = "main";
            var row = line ?? Lines.FirstOrDefault(r => Value(r.Local) == name &&
                (!svn || Value(r.SvnBranch) == "" || Value(r.SvnBranch) == item));
            if (row == null)
            {
                var suffix = 2;
                var stem = name;
                while (Lines.Any(r => Value(r.Local) == name)) name = stem + "-" + suffix++;
                row = Lines.FirstOrDefault(r => Value(r.Local) == "") ?? AddLine();
            }
            if (Value(row.Local) == "") row.Local.Text = name;
            if (svn)
            {
                row.SvnBranch.Text = item;
                if (Value(row.Tracking) == "") row.Tracking.Text = "svn/" + Value(row.Local);
            }
            else row.Upstream.Text = item;
        }
    }

    private Branch Read(BranchLine line)
    {
        var local = Value(line.Local);
        var path = Value(line.SvnBranch);
        var tracking = Value(line.Tracking);
        var upstream = Value(line.Upstream);
        var prior = line.Original;
        var svn = prior?.Svn?.Remote is { } s && s != repository?.SvnRemotes.FirstOrDefault() ? s : Svn;
        var git = prior?.Git?.Remote is { } g && g != repository?.GitRemotes.FirstOrDefault() ? g : Git;
        return new(local, path == "" ? null : new(svn, path == "." ? "" : path, tracking == "" ? $"svn/{local}" : tracking),
            upstream == "" ? null : new(git, upstream));
    }

    private async Task Work(Func<Task> action)
    {
        IsEnabled = false;
        Report("正在读取仓库…");
        try { await action(); }
        catch (Exception ex) { Report(ex.Message); }
        finally { IsEnabled = true; }
    }

    private async void Run(object? sender, RoutedEventArgs e) => await Work(async () =>
    {
        var path = Value(Location);
        var rows = Lines.Select(Read).ToArray();
        var primary = Lines.FirstOrDefault(r => r.Primary.IsChecked == true)?.Local.Text?.Trim() ?? "";
        var git = repository == null && FromGit.IsChecked == true;
        var progress = new Progress<string>(name => Report("正在执行 " + name));
        await Task.Run(() => new GitSvnConfigurator(tools).Configure(path, rows, primary, git, repository)
            .Execute(((IProgress<string>)progress).Report));
        await LoadRepository(path);
        Report("配置完成。");
    });

    private async void Settings(object? sender, RoutedEventArgs e)
    {
        if (await new SettingsWindow(tools).ShowDialog<Tools?>(this) is { } updated)
            tools = updated;
    }

    private async void Export(object? sender, RoutedEventArgs e)
    {
        var primary = Lines.FirstOrDefault(r => r.Primary.IsChecked == true)?.Local.Text?.Trim() ?? "";
        var dialog = new ExportWindow(tools, repository, Value(Location), Lines.Select(Read).ToArray(),
            primary, repository == null && FromGit.IsChecked == true);
        if (await dialog.ShowDialog<string?>(this) is { } file) Report($"已导出 {file}");
    }
}
