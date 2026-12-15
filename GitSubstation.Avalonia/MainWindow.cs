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
    private Tools _tools = new();
    private Repository? _repository;

    private BranchLine? PrimaryLine => Lines.FirstOrDefault(line => line.Primary.IsChecked == true);
    private string PrimaryBranch => PrimaryLine?.Local.Text?.Trim() ?? "";
    private bool CreateFromGit => _repository == null && FromGit.IsChecked == true;
    private IEnumerable<BranchLine> Lines => Rows.Children.Cast<BranchLine>();
    private Remote Svn => new(Value(SvnName), GitSvnConfigurator.SvnUrl(Value(SvnUrl)).TrimEnd('/'));
    private Remote Git => new(Value(GitName), Value(GitUrl));
    internal static string Value(TextBox box) => box.Text?.Trim() ?? "";

    public MainWindow()
    {
        InitializeComponent();

        try
        {
            _tools = Tools.Load();
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
        AddLine();
        FromGit.IsCheckedChanged += OnSourceChanged;
    }

    private void OnSourceChanged(object? sender, RoutedEventArgs e)
    {
        if (Rows.Children.Count != 1 || _repository != null)
        {
            return;
        }

        BranchLine row = Lines.First();
        if (Value(row.SvnBranch) != "" || Value(row.Upstream) != "" || Value(row.Tracking) != "")
        {
            return;
        }

        if (Value(row.Local) is "" or "main")
        {
            row.Local.Text = FromGit.IsChecked == true ? "" : "main";
        }
    }

    private void Report(string message)
    {
        // git-svn can print several warnings before the actual error.
        string[] lines = message.Split('\n');
        string? error = lines.Skip(1).FirstOrDefault(line =>
            line.StartsWith("Error from SVN,") || line.StartsWith("svn: E") ||
            line.StartsWith("fatal:") || line.StartsWith("error:"));
        Status.Text = error == null ? message : $"{lines[0]}\n{error}";
        ToolTip.SetTip(Status, message);
    }

    private void New(object? sender, RoutedEventArgs e)
    {
        _repository = null;
        History.IsVisible = false;
        Location.IsReadOnly = false;
        BrowseButton.IsEnabled = true;
        Source.IsVisible = true;
        SourceLabel.IsVisible = true;
        ((RadioButton)Source.Children[0]).IsChecked = true;
        TitleText.Text = "新建仓库";
        GitUrl.Text = "";
        SvnUrl.Text = "";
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

    private async Task<string?> PickFolderAsync()
    {
        var options = new FolderPickerOpenOptions { AllowMultiple = false };
        IReadOnlyList<IStorageFolder> folders = await StorageProvider.OpenFolderPickerAsync(options);
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        string? path = await PickFolderAsync();
        if (path != null)
        {
            Location.Text = path;
        }
    }

    private async void Open(object? sender, RoutedEventArgs e)
    {
        string? path = await PickFolderAsync();
        if (path != null)
        {
            await RunWithStatusAsync(() => LoadRepositoryAsync(path));
        }
    }

    private async Task LoadRepositoryAsync(string path)
    {
        Repository repository = await Task.Run(() => new GitSvnConfigurator(_tools).Open(path));
        _repository = repository;

        History.IsVisible = repository.Candidates.Count > 0;
        TitleText.Text = Path.GetFileName(repository.Directory);
        Location.Text = repository.Directory;
        Location.IsReadOnly = true;
        BrowseButton.IsEnabled = false;
        Source.IsVisible = false;
        SourceLabel.IsVisible = false;

        Remote? gitRemote = repository.GitRemotes.FirstOrDefault();
        Remote? svnRemote = repository.SvnRemotes.FirstOrDefault();
        GitName.Text = gitRemote?.Name ?? "origin";
        GitUrl.Text = gitRemote?.Url;
        SvnName.Text = svnRemote?.Name ?? "svn";
        SvnUrl.Text = svnRemote?.Url;

        Rows.Children.Clear();
        foreach (Branch branch in repository.Branches)
        {
            BranchLine line = AddLine(branch);
            line.Primary.IsChecked = branch.Local == repository.Current;
            if (repository.Candidates.TryGetValue(branch.Local, out string? url))
            {
                line.SvnBranch.PlaceholderText = "历史 · " + url;
                ToolTip.SetTip(line.SvnBranch, url);
            }
        }

        if (repository.Branches.Count == 0)
        {
            AddLine();
        }

        Report($"已读取 {repository.Branches.Count} 个本地分支，{repository.Mappings.Count} 条 SVN 映射。");
    }

    private void FillHistory(object? sender, RoutedEventArgs e)
    {
        int count = 0;
        foreach (Branch branch in _repository!.FromHistory(Svn))
        {
            BranchLine line = Lines.First(row => row.Original?.Local == branch.Local);
            if (Value(line.SvnBranch) != "")
            {
                continue;
            }

            line.SvnBranch.Text = branch.Svn!.Path == "" ? "." : branch.Svn.Path;
            line.Tracking.Text = branch.Svn.Tracking;
            count++;
        }

        Report(count == 0 ? "请检查 SVN 地址，未找到可填入的分支。" : $"已填入 {count} 条 SVN 映射。");
    }

    private void Add(object? sender, RoutedEventArgs e) => AddLine().Local.Focus();

    private BranchLine AddLine(Branch? branch = null)
    {
        BranchLine line = branch == null ? new BranchLine() : new BranchLine(branch);
        Rows.Children.Add(line);
        line.Primary.IsCheckedChanged += (_, _) =>
        {
            if (line.Primary.IsChecked == true)
            {
                foreach (BranchLine other in Lines.Where(row => row != line))
                {
                    other.Primary.IsChecked = false;
                }
            }
        };
        line.Primary.IsChecked = Rows.Children.Count == 1;
        if (_repository == null && FromGit.IsChecked != true && Rows.Children.Count == 1)
        {
            line.Local.Text = "main";
        }

        line.Remove.Click += (_, _) =>
        {
            Rows.Children.Remove(line);
            if (line.Primary.IsChecked == true && Lines.FirstOrDefault() is BranchLine first)
            {
                first.Primary.IsChecked = true;
            }
        };
        line.PickGit.Click += async (_, _) => await PickBranchesAsync(isSvn: false, line);
        line.PickSvn.Click += async (_, _) => await PickBranchesAsync(isSvn: true, line);
        return line;
    }

    private async void AddSvn(object? sender, RoutedEventArgs e) => await PickBranchesAsync(isSvn: true);

    private async void AddGit(object? sender, RoutedEventArgs e) => await PickBranchesAsync(isSvn: false);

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

    private async Task PickBranchesAsync(bool isSvn, BranchLine? target = null)
    {
        string url = isSvn ? Svn.Url : Git.Url;
        if (url == "")
        {
            Report(isSvn ? "请先填写 SVN 地址。" : "请先填写 Git 地址。");
            return;
        }

        BranchLine? activeLine = target ?? PrimaryLine;
        string currentPath = activeLine == null ? "" : Value(activeLine.SvnBranch);
        var picker = new BranchPicker(new GitSvnConfigurator(_tools), url, isSvn,
            multiple: target == null, current: currentPath == "" ? "." : currentPath);

        string[]? selected = await picker.ShowDialog<string[]?>(this);
        if (selected == null)
        {
            return;
        }

        if (isSvn)
        {
            BranchLine? reservedLine = null;
            if (_repository == null && FromGit.IsChecked != true && currentPath == "")
            {
                reservedLine = activeLine;
            }

            ApplySvnSelection(url, selected, target, reservedLine);
        }
        else
        {
            foreach (string branchName in selected)
            {
                BranchLine? match = target ?? Lines.FirstOrDefault(row => Value(row.Local) == branchName);
                BranchLine line = GetOrCreateLine(match, branchName);
                line.Upstream.Text = branchName;
            }
        }
    }

    private void ApplySvnSelection(string url, string[] selected, BranchLine? target, BranchLine? reservedLine)
    {
        // Reserve the prefilled local branch even if another SVN branch was selected first.
        string? defaultPath = selected.MinBy(DefaultBranchPriority);
        foreach (string path in selected)
        {
            string branchName = GetSvnBranchName(url, path);
            string localName = branchName.Equals("trunk", StringComparison.OrdinalIgnoreCase) ? "main" : branchName;

            BranchLine? match = target ?? Lines.FirstOrDefault(row => Value(row.SvnBranch) == path);
            if (match == null && path == defaultPath)
            {
                match = reservedLine;
            }

            match ??= Lines.FirstOrDefault(row =>
                row != reservedLine && Value(row.Local) == localName && Value(row.SvnBranch) == "");

            BranchLine line = GetOrCreateLine(match, localName);
            SetSvnBranch(line, url, path, branchName);
        }
    }

    private static int DefaultBranchPriority(string path)
    {
        if (path == ".")
        {
            return 0;
        }

        return path.Split('/').Last().ToLowerInvariant() switch
        {
            "trunk" => 1,
            "main" => 2,
            _ => 3
        };
    }

    private BranchLine GetOrCreateLine(BranchLine? line, string localName)
    {
        if (line == null)
        {
            localName = GetAvailableName(localName, Lines.Select(row => Value(row.Local)));
            line = Lines.FirstOrDefault(row => Value(row.Local) == "") ?? AddLine();
        }

        if (Value(line.Local) == "")
        {
            line.Local.Text = localName;
        }

        return line;
    }

    private void SetSvnBranch(BranchLine line, string url, string path, string branchName)
    {
        string tracking = Value(line.Tracking);
        string previousPath = Value(line.SvnBranch);
        bool usedDefaultRef = line.Original == null && previousPath != "" &&
            tracking == "svn/" + GetSvnBranchName(url, previousPath);

        if (tracking == "" || usedDefaultRef)
        {
            IEnumerable<string> otherRefs = Lines.Where(other => other != line)
                .Select(other => Value(other.Tracking));
            line.Tracking.Text = GetAvailableName("svn/" + branchName, otherRefs);
        }

        line.SvnBranch.Text = path;
    }

    private Branch ReadBranch(BranchLine line)
    {
        string local = Value(line.Local);
        string path = Value(line.SvnBranch);
        string tracking = Value(line.Tracking);
        string upstream = Value(line.Upstream);

        // The form edits only the first remote of each kind. Preserve mappings to other remotes.
        Remote? svnRemote = line.Original?.Svn?.Remote;
        if (svnRemote == null || svnRemote == _repository?.SvnRemotes.FirstOrDefault())
        {
            svnRemote = Svn;
        }

        Remote? gitRemote = line.Original?.Git?.Remote;
        if (gitRemote == null || gitRemote == _repository?.GitRemotes.FirstOrDefault())
        {
            gitRemote = Git;
        }

        SvnBranch? svnBranch = null;
        if (path != "")
        {
            if (tracking == "")
            {
                tracking = "svn/" + GetSvnBranchName(svnRemote.Url, path);
            }

            svnBranch = new SvnBranch(svnRemote, path == "." ? "" : path, tracking);
        }

        GitBranch? gitBranch = upstream == "" ? null : new GitBranch(gitRemote, upstream);
        return new Branch(local, svnBranch, gitBranch);
    }

    private async Task RunWithStatusAsync(Func<Task> action)
    {
        IsEnabled = false;
        Report("正在读取仓库…");
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Report(ex.Message);
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private async void Run(object? sender, RoutedEventArgs e)
    {
        await RunWithStatusAsync(ConfigureRepositoryAsync);
    }

    private async Task ConfigureRepositoryAsync()
    {
        string path = Value(Location);
        Branch[] branches = Lines.Select(ReadBranch).ToArray();
        string primary = PrimaryBranch;
        bool fromGit = CreateFromGit;
        IProgress<string> progress = new Progress<string>(name => Report("正在执行 " + name));

        await Task.Run(() =>
        {
            var configurator = new GitSvnConfigurator(_tools);
            Setup setup = configurator.Configure(path, branches, primary, fromGit, _repository);
            setup.Execute(progress.Report);
        });

        if (_repository == null)
        {
            ClearTarget();
        }
        else
        {
            await LoadRepositoryAsync(path);
        }

        Report("配置完成。");
    }

    private async void Settings(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(_tools);
        Tools? updated = await dialog.ShowDialog<Tools?>(this);
        if (updated != null)
        {
            _tools = updated;
        }
    }

    private async void Export(object? sender, RoutedEventArgs e)
    {
        Branch[] branches = Lines.Select(ReadBranch).ToArray();
        var dialog = new ExportWindow(_tools, _repository, Value(Location), branches, PrimaryBranch, CreateFromGit);
        string? file = await dialog.ShowDialog<string?>(this);
        if (file != null)
        {
            Report($"已导出 {file}");
        }
    }
}
