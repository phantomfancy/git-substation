using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Desktop;

namespace GitSubstation.Avalonia;

internal partial class ExportWindow : Window
{
    private readonly ExportViewModel _model;

    public ExportWindow(ExportViewModel model)
    {
        InitializeComponent();
        Format.ItemsSource = new[] { "ps1", "bat", "sh" };
        DataContext = _model = model;
    }

    private async void Save(object? sender, RoutedEventArgs e)
    {
        // 文件选择由宿主负责，写入时使用预览对应的格式和原始脚本。
        string format = _model.Format;
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = $"setup.{format}",
            DefaultExtension = format,
            FileTypeChoices = [new(format) { Patterns = ["*." + format] }]
        });
        string? path = file?.TryGetLocalPath();
        if (path != null && _model.Save(path))
        {
            Close(path);
        }
    }
}
