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

    private Tools ReadTools() => tools.WithPaths(Git, Svn, GitSvn) with { ScriptFormat = Format };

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
