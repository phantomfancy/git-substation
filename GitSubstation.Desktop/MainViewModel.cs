using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

/// <summary>维护一个窗口正在编辑的仓库。用户确认执行前，所有编辑只影响表格。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    public Tools Tools { get; set; } = new();
    public Repository? Repository { get; private set; }
    public bool IsNew => Repository == null;
    public bool HasHistory => Repository?.Candidates.Count > 0;
    public string Title => Repository == null ? Strings.NewRepository : Path.GetFileName(Repository.Directory);

    [ObservableProperty] public partial string Location { get; set; } = "";
    [ObservableProperty] public partial string SvnName { get; set; } = "svn";
    [ObservableProperty] public partial string SvnUrl { get; set; } = "";
    [ObservableProperty] public partial string GitName { get; set; } = "origin";
    [ObservableProperty] public partial string GitUrl { get; set; } = "";
    [ObservableProperty] public partial bool FromGit { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }

    private Remote Svn => new(SvnName.Trim(), GitSvnConfigurator.SvnUrl(SvnUrl.Trim()).TrimEnd('/'));
    private Remote Git => new(GitName.Trim(), GitUrl.Trim());

    // 只在显示时取资源，切换语言后可重绘当前状态，无需再次读取仓库。
    private Func<string> _status = () => "";
    public string Status => _status();

    public MainViewModel()
    {
        try
        {
            Tools = Tools.Load();
        }
        catch (Exception ex)
        {
            _status = () => ex.Message;
        }

        ApplyLanguage();
        AddBranch();
    }

    private void ApplyLanguage()
    {
        CultureInfo.DefaultThreadCurrentUICulture =
            CultureInfo.GetCultureInfo(Tools.Language == "en" ? "en-US" : "zh-CN");
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Status));
    }

    public void ChangeLanguage(string language)
    {
        if (language == Tools.Language)
        {
            return;
        }

        try
        {
            Tools updated = Tools.Load() with { Language = language };
            updated.Save();
            Tools = updated;
            ApplyLanguage();
        }
        catch (Exception ex)
        {
            SetStatus(() => ex.Message);
        }
    }

    private void SetStatus(Func<string> text)
    {
        _status = text;
        OnPropertyChanged(nameof(Status));
    }

    partial void OnFromGitChanged(bool value)
    {
        // 切换来源时只调整尚未编辑的第一行，保留用户填写的映射。
        if (!IsNew || Rows.Count != 1)
        {
            return;
        }

        BranchRowViewModel row = Rows[0];
        if (row.SvnPath.Trim() != "" || row.TrackingRef.Trim() != "" || row.GitName.Trim() != "")
        {
            return;
        }

        if (row.LocalName.Trim() is "" or "main")
        {
            row.LocalName = value ? "" : "main";
        }
    }

    [RelayCommand]
    public void NewRepository()
    {
        Repository = null;
        FromGit = false;
        SvnName = "svn";
        GitName = "origin";
        SvnUrl = "";
        GitUrl = "";
        ResetTarget();
        NotifyRepositoryChanged();
        SetStatus(() => "");
    }

    private void ResetTarget()
    {
        Location = "";
        Rows.Clear();
        AddBranch();
    }

    private void NotifyRepositoryChanged()
    {
        OnPropertyChanged(nameof(IsNew));
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>读取成功后才替换正在编辑的仓库，打开失败时保留当前输入。</summary>
    public async Task OpenAsync(string path)
    {
        IsBusy = true;
        SetStatus(() => Strings.ReadingRepository);
        try
        {
            var core = new GitSvnConfigurator(Tools);
            Repository repository = await Task.Run(() => core.Open(path));
            LoadRepository(repository);
            SetStatus(() => string.Format(Strings.RepositoryLoaded, repository.Branches.Count, repository.Mappings.Count));
        }
        catch (Exception ex)
        {
            SetStatus(() => ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void LoadRepository(Repository repository)
    {
        Repository = repository;
        Location = repository.Directory;
        Remote? svn = repository.SvnRemotes.FirstOrDefault();
        Remote? git = repository.GitRemotes.FirstOrDefault();
        SvnName = svn?.Name ?? "svn";
        SvnUrl = svn?.Url ?? "";
        GitName = git?.Name ?? "origin";
        GitUrl = git?.Url ?? "";

        // 历史中的 SVN 地址只作为提示，用户选择“从历史填入”后才建立映射。
        Rows.Clear();
        foreach (Branch branch in repository.Branches)
        {
            string? url = repository.Candidates.GetValueOrDefault(branch.Local);
            Rows.Add(new BranchRowViewModel(branch, url));
        }

        Primary = Rows.FirstOrDefault(row => row.LocalName == repository.Current);
        if (Rows.Count == 0)
        {
            AddBranch();
        }
        NotifyRepositoryChanged();
    }

    [RelayCommand]
    public void FillHistory()
    {
        if (Repository == null)
        {
            return;
        }

        int count = 0;
        foreach (Branch branch in Repository.FromHistory(Svn))
        {
            BranchRowViewModel row = Rows.First(row => row.Original?.Local == branch.Local);
            if (row.SvnPath.Trim() == "" && branch.Svn != null)
            {
                row.SetSvnMapping(branch.Svn);
                count++;
            }
        }
        SetStatus(() => count == 0 ? Strings.NoHistory : string.Format(Strings.HistoryFilled, count));
    }

    /// <summary>选择窗口由宿主打开，查询期间关闭窗口表示取消本次选择。</summary>
    public async Task PickGitBranchesAsync(Func<BranchPickerViewModel, Task<string[]?>> showPicker,
        BranchRowViewModel? target = null)
    {
        string url = Git.Url;
        if (url == "")
        {
            SetStatus(() => Strings.MissingGitUrl);
            return;
        }

        var picker = new BranchPickerViewModel(Strings.SelectGitTitle, url, target == null);
        Task<string[]?> selection = showPicker(picker);
        await picker.LoadGitAsync(Tools);
        string[]? selected = await selection;
        if (selected != null)
        {
            ApplyGitSelection(selected, target);
        }
    }

    /// <summary>行内选择以该行为当前分支，批量选择则以默认行为准。</summary>
    public async Task PickSvnBranchesAsync(Func<BranchPickerViewModel, Task<string[]?>> showPicker,
        BranchRowViewModel? target = null)
    {
        string url = Svn.Url;
        if (url == "")
        {
            SetStatus(() => Strings.MissingSvnUrl);
            return;
        }

        var picker = new BranchPickerViewModel(Strings.SelectSvnTitle, url, target == null);
        Task<string[]?> selection = showPicker(picker);
        await picker.LoadSvnAsync(Tools, (target ?? Primary)?.SvnPath.Trim());
        string[]? selected = await selection;
        if (selected != null)
        {
            ApplySvnSelection(selected, target);
        }
    }

    /// <summary>导出窗口独立选择格式与重建分支，不会反向改写主窗口。</summary>
    public ExportViewModel CreateExport()
    {
        return new ExportViewModel(Tools, Repository, Location.Trim(), ReadBranches(),
            Primary?.LocalName.Trim() ?? "", IsNew && FromGit);
    }

    public void ScriptSaved(string path) => SetStatus(() => string.Format(Strings.Exported, path));

    [RelayCommand]
    public async Task ConfigureAsync()
    {
        IsBusy = true;
        SetStatus(() => Strings.ReadingRepository);
        try
        {
            // 先在界面线程取出本次操作的输入，后台只处理 Core 的数据。
            string path = Location.Trim();
            Branch[] branches = ReadBranches();
            string primary = Primary?.LocalName.Trim() ?? "";
            bool fromGit = IsNew && FromGit;
            Repository? existing = Repository;
            var core = new GitSvnConfigurator(Tools);
            IProgress<string> progress = new Progress<string>(name => SetStatus(() => string.Format(Strings.Running, name)));
            await Task.Run(() =>
            {
                Setup setup = core.Configure(path, branches, primary, fromGit, existing);
                setup.Execute(progress.Report);
            });

            // 连续新建时保留远端。编辑成功后重新读取仓库，反映真实的引用与上游。
            if (existing == null)
            {
                ResetTarget();
            }
            else
            {
                LoadRepository(await Task.Run(() => core.Open(path)));
            }
            SetStatus(() => Strings.Complete);
        }
        catch (Exception ex)
        {
            SetStatus(() => ex.Message);
        }
        finally
        {
            IsBusy = false;
        }
    }
}
