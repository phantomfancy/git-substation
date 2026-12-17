using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitSubstation.Core;

namespace GitSubstation.Desktop;

/// <summary>检测使用正在编辑的路径，只有保存时才更新程序目录下的 TOML。</summary>
public sealed partial class SettingsViewModel(Tools tools) : ObservableObject
{
    [ObservableProperty] public partial string Git { get; set; } = tools.Git;
    [ObservableProperty] public partial string Svn { get; set; } = tools.Svn;
    [ObservableProperty] public partial string GitSvn { get; set; } = tools.GitSvn;
    [ObservableProperty] public partial string Format { get; set; } = tools.ScriptFormat;
    [ObservableProperty] public partial string Versions { get; private set; } = "";

    private Tools ReadTools() => tools with
    {
        Git = string.IsNullOrWhiteSpace(Git) ? "git" : Git.Trim(),
        Svn = string.IsNullOrWhiteSpace(Svn) ? "svn" : Svn.Trim(),
        GitSvn = GitSvn.Trim(),
        ScriptFormat = Format
    };

    /// <summary>随程序携带的工具记录相对路径，程序目录外的工具保持绝对路径。</summary>
    public static string ToolPath(string file)
    {
        string relative = Path.GetRelativePath(AppContext.BaseDirectory, file);
        if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar))
        {
            return file;
        }
        return "." + Path.DirectorySeparatorChar + relative;
    }

    [RelayCommand]
    public async Task DetectAsync()
    {
        Tools current = ReadTools();
        Versions = Strings.CheckingTools;
        Versions = await Task.Run(current.Versions);
    }

    public Tools? Save()
    {
        try
        {
            Tools updated = ReadTools();
            updated.Save();
            return updated;
        }
        catch (Exception ex)
        {
            Versions = ex.Message;
            return null;
        }
    }
}
