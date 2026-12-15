using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;

namespace GitSubstation.Avalonia;

public partial class ExportWindow : Window
{
    private readonly Tools tools;
    private readonly Repository? repo;
    private readonly string path;
    private readonly Branch[] rows;
    private readonly string primary;
    private readonly bool fromGit;
    private string FormatName => Format.SelectedItem as string ?? "ps1";

    public ExportWindow(Tools tools, Repository? repo, string path, Branch[] rows, string primary, bool fromGit)
    {
        InitializeComponent();
        this.tools = tools;
        this.repo = repo;
        this.path = path;
        this.rows = rows;
        this.primary = primary;
        this.fromGit = fromGit;
        Existing.IsVisible = repo != null;
        Destination.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        Format.ItemsSource = new[] { "ps1", "bat", "sh" };
        Format.SelectedItem = tools.ScriptFormat;
        foreach (var row in rows)
        {
            var check = new CheckBox
            {
                Content = row.Local, Tag = row, IsChecked = row.Git != null || row.Svn != null,
                Margin = new Thickness(0, 0, 14, 0)
            };
            check.Click += Changed;
            Branches.Children.Add(check);
        }
        Rebuild.Click += Changed;
        Portable.Click += Changed;
        Format.SelectionChanged += Changed;
        Destination.TextChanged += Changed;
    }

    private void Changed(object? sender, EventArgs e)
    {
        SaveButton.IsEnabled = false;
        Script.Text = Status.Text = "";
    }

    private async void Preview(object? sender, RoutedEventArgs e)
    {
        var rebuild = repo != null && Rebuild.IsChecked == true;
        var selected = rebuild ? Branches.Children.Cast<CheckBox>().Where(c => c.IsChecked == true)
            .Select(c => (Branch)c.Tag!).ToArray() : rows;
        var target = rebuild ? MainWindow.Value(Destination) : path;
        var first = rebuild && selected.All(b => b.Local != primary) ? selected.FirstOrDefault()?.Local ?? "" : primary;
        IsEnabled = false;
        SaveButton.IsEnabled = false;
        Status.Text = "正在生成…";
        try
        {
            var setup = await Task.Run(() => new GitSvnConfigurator(tools).Configure(target, selected,
                first, fromGit || rebuild, rebuild ? null : repo));
            Script.Text = setup.Script(FormatName, Portable.IsChecked == true ? new Tools() : null);
            SaveButton.IsEnabled = true;
            Status.Text = "";
        }
        catch (Exception ex) { Status.Text = ex.Message; }
        finally { IsEnabled = true; }
    }

    private async void Save(object? sender, RoutedEventArgs e)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new()
        {
            SuggestedFileName = $"setup.{FormatName}", DefaultExtension = FormatName,
            FileTypeChoices = [new(FormatName) { Patterns = ["*." + FormatName] }]
        });
        if (file?.TryGetLocalPath() is not { } target) return;
        try
        {
            Setup.Save(target, Script.Text!, FormatName);
            Close(target);
        }
        catch (Exception ex) { Status.Text = ex.Message; }
    }
}
