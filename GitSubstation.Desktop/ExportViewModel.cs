using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

public sealed partial class ExportBranch(Branch branch) : ObservableObject
{
    public Branch Branch { get; } = branch;
    [ObservableProperty] public partial bool Selected { get; set; } = branch.Svn != null || branch.Git != null;
}

/// <summary>导出时固定主窗口的输入。切换到换机重建不会修改原仓库的分支映射。</summary>
public sealed partial class ExportViewModel : ObservableObject
{
    private readonly GitSvnConfigurator _core;
    private readonly Repository? _repository;
    private readonly string _directory;
    private readonly Branch[] _branches;
    private readonly string _primary;
    private readonly bool _fromGit;

    public bool CanRebuild => _repository != null;
    public ExportBranch[] Choices { get; }

    [ObservableProperty] public partial string Format { get; set; }
    [ObservableProperty] public partial bool Portable { get; set; }
    [ObservableProperty] public partial bool Rebuild { get; set; }
    [ObservableProperty] public partial string Destination { get; set; }
    [ObservableProperty] public partial bool IsBusy { get; private set; }
    [ObservableProperty] public partial string Status { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string Script { get; private set; } = "";
    public bool CanSave => Script.Length > 0;

    public ExportViewModel(Tools tools, Repository? repository, string directory, Branch[] branches,
        string primary, bool fromGit)
    {
        _core = new GitSvnConfigurator(tools);
        _repository = repository;
        _directory = directory;
        _branches = branches;
        _primary = primary;
        _fromGit = fromGit;
        Format = tools.ScriptFormat;
        Destination = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
        Choices = branches.Select(branch => new ExportBranch(branch)).ToArray();

        // 预览与保存对应同一份原文，修改任一输入后必须重新生成。
        foreach (ExportBranch choice in Choices)
        {
            choice.PropertyChanged += (_, _) => ClearPreview();
        }
    }

    partial void OnFormatChanged(string value) => ClearPreview();
    partial void OnPortableChanged(bool value) => ClearPreview();
    partial void OnRebuildChanged(bool value) => ClearPreview();
    partial void OnDestinationChanged(string value) => ClearPreview();

    private void ClearPreview()
    {
        Script = "";
        Status = "";
    }

    [RelayCommand]
    public async Task GeneratePreviewAsync()
    {
        IsBusy = true;
        Script = "";
        Status = Strings.Generating;
        try
        {
            Setup setup;
            if (Rebuild && CanRebuild)
            {
                // 预览按当前表格重建，保留尚未写入原仓库的编辑。
                string path = Destination.Trim();
                Branch[] selected = Choices.Where(item => item.Selected).Select(item => item.Branch).ToArray();
                setup = await Task.Run(() => _core.Rebuild(path, selected, _primary));
            }
            else
            {
                setup = await Task.Run(() => _core.Configure(_directory, _branches, _primary, _fromGit, _repository));
            }

            Script = setup.Script(Format, Portable ? new Tools() : null);
            Status = "";
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>保存脚本原文，避免文本框自动转换换行符。失败时保留预览供用户重试。</summary>
    public bool Save(string path)
    {
        if (!CanSave)
        {
            return false;
        }

        try
        {
            Setup.Save(path, Script, Format);
            return true;
        }
        catch (Exception ex)
        {
            Status = ex.Message;
            return false;
        }
    }
}
