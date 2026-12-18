using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;
using GitSubstation.Desktop;

namespace GitSubstation.Avalonia;

internal partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _model;

    public SettingsWindow(SettingsViewModel model)
    {
        InitializeComponent();
        Format.ItemsSource = new[] { "ps1", "bat", "sh" };
        DataContext = _model = model;
        Opened += async (_, _) => await model.DetectAsync();
    }

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        var options = new FilePickerOpenOptions { AllowMultiple = false };
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(options);
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null)
        {
            return;
        }

        // 三个浏览按钮共用系统文件对话框，Tag 指定要更新的路径。
        string toolPath = Tools.PortablePath(path);
        switch ((sender as Button)?.Tag)
        {
            case "Git": _model.Git = toolPath; break;
            case "Svn": _model.Svn = toolPath; break;
            case "GitSvn": _model.GitSvn = toolPath; break;
        }
    }

    private void Save(object? sender, RoutedEventArgs e)
    {
        var tools = _model.Save();
        if (tools != null)
        {
            Close(tools);
        }
    }
}
