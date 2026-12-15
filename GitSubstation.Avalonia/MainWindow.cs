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
        FromGit.IsCheckedChanged += (_, _) =>
        {
            if (Rows.Children.Count != 1 || repository != null) return;
            var row = Lines.First();
            if (Value(row.SvnBranch) != "" || Value(row.Upstream) != "" || Value(row.Tracking) != "") return;
            if (Value(row.Local) is "" or "main") row.Local.Text = FromGit.IsChecked == true ? "" : "main";
        };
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
        Location.IsReadOnly = false;
        BrowseButton.IsEnabled = Source.IsVisible = SourceLabel.IsVisible = true;
        ((RadioButton)Source.Children[0]).IsChecked = true;
        TitleText.Text = "新建仓库";
        GitUrl.Text = SvnUrl.Text = "";
        GitName.Text = "origin";
        SvnName.Text = "svn";
        Report("");
        ClearTarget();
    }

    private void ClearTarget()
    {
        Location.Text = "";
        Rows.Children.Clear();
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
        if (repository == null && FromGit.IsChecked != true && Rows.Children.Count == 1)
            line.Local.Text = "main";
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

    private async Task Pick(bool svn, BranchLine? line = null)
    {
        var url = svn ? Svn.Url : Git.Url;
        if (url == "") { Report(svn ? "请先填写 SVN 地址。" : "请先填写 Git 地址。"); return; }
        var active = line ?? Lines.FirstOrDefault(r => r.Primary.IsChecked == true);
        var current = active == null ? "" : Value(active.SvnBranch);
        var picker = new BranchPicker(new(tools), url, svn, line == null, current == "" ? "." : current);
        if (await picker.ShowDialog<string[]?>(this) is not { } selected) return;
        var primary = svn && repository == null && FromGit.IsChecked != true && current == "" ? active : null;
        var first = primary == null ? null : selected.MinBy(path => path == "." ? 0 :
            path.Split('/').Last().ToLowerInvariant() switch { "trunk" => 1, "main" => 2, _ => 3 });
        foreach (var item in selected)
        {
            string branchName = svn ? GetSvnBranchName(url, item) : item;
            string localName = svn && branchName.Equals("trunk", StringComparison.OrdinalIgnoreCase) ? "main" : branchName;
            var row = line;
            if (svn) row ??= Lines.FirstOrDefault(r => Value(r.SvnBranch) == item);
            if (item == first) row ??= primary;
            row ??= Lines.FirstOrDefault(r => r != primary && Value(r.Local) == localName &&
                (!svn || Value(r.SvnBranch) == ""));
            if (row == null)
            {
                localName = GetAvailableName(localName, Lines.Select(other => Value(other.Local)));
                row = Lines.FirstOrDefault(r => Value(r.Local) == "") ?? AddLine();
            }
            if (Value(row.Local) == "")
            {
                row.Local.Text = localName;
            }
            if (svn)
            {
                string tracking = Value(row.Tracking);
                string previousPath = Value(row.SvnBranch);
                bool usedDefaultRef = row.Original == null && previousPath != "" &&
                    tracking == "svn/" + GetSvnBranchName(url, previousPath);
                if (tracking == "" || usedDefaultRef)
                {
                    IEnumerable<string> otherRefs = Lines.Where(other => other != row)
                        .Select(other => Value(other.Tracking));
                    row.Tracking.Text = GetAvailableName("svn/" + branchName, otherRefs);
                }

                row.SvnBranch.Text = item;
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
        SvnBranch? svnBranch = null;
        if (path != "")
        {
            if (tracking == "")
            {
                tracking = "svn/" + GetSvnBranchName(svn.Url, path);
            }

            svnBranch = new SvnBranch(svn, path == "." ? "" : path, tracking);
        }

        return new Branch(local, svnBranch, upstream == "" ? null : new GitBranch(git, upstream));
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
        if (repository == null) ClearTarget();
        else await LoadRepository(path);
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
