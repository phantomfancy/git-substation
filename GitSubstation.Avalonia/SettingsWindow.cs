using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;
using static GitSubstation.Avalonia.MainWindow;

namespace GitSubstation.Avalonia;

public partial class SettingsWindow : Window
{
    private readonly Tools _tools;

    public SettingsWindow(Tools tools)
    {
        InitializeComponent();
        _tools = tools;
        Git.Text = tools.Git;
        Svn.Text = tools.Svn;
        GitSvnPath.Text = tools.GitSvn;
        Format.ItemsSource = new[] { "ps1", "bat", "sh" };
        Format.SelectedItem = tools.ScriptFormat;
        Opened += (_, _) => Detect(this, new RoutedEventArgs());
    }

    private Tools ReadTools() => _tools with
    {
        Git = Value(Git) == "" ? "git" : Value(Git),
        Svn = Value(Svn) == "" ? "svn" : Value(Svn),
        GitSvn = Value(GitSvnPath),
        ScriptFormat = Format.SelectedItem as string ?? "ps1"
    };

    private async void Browse(object? sender, RoutedEventArgs e)
    {
        var options = new FilePickerOpenOptions { AllowMultiple = false };
        IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(options);
        string? path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null)
        {
            return;
        }

        TextBox pathBox = (sender as Button)?.Tag switch
        {
            "Git" => Git,
            "Svn" => Svn,
            _ => GitSvnPath
        };
        string relative = Path.GetRelativePath(AppContext.BaseDirectory, path);
        pathBox.Text = Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar)
            ? path : "." + Path.DirectorySeparatorChar + relative;
    }

    private async void Detect(object? sender, RoutedEventArgs e)
    {
        Tools tools = ReadTools();
        Versions.Text = "正在检测…";
        Versions.Text = await Task.Run(tools.Versions);
    }

    private void Save(object? sender, RoutedEventArgs e)
    {
        try
        {
            Tools tools = ReadTools();
            tools.Save();
            Close(tools);
        }
        catch (Exception ex)
        {
            Versions.Text = ex.Message;
        }
    }
}
