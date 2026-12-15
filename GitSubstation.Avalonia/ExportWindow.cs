using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;

namespace GitSubstation.Avalonia;

public partial class ExportWindow : Window
{
    private readonly Tools _tools;
    private readonly Repository? _repository;
    private readonly string _directory;
    private readonly Branch[] _branches;
    private readonly string _primaryBranch;
    private readonly bool _fromGit;

    private string FormatName => Format.SelectedItem as string ?? "ps1";

    public ExportWindow(Tools tools, Repository? repo, string path, Branch[] rows, string primary, bool fromGit)
    {
        InitializeComponent();
        _tools = tools;
        _repository = repo;
        _directory = path;
        _branches = rows;
        _primaryBranch = primary;
        _fromGit = fromGit;
        Existing.IsVisible = repo != null;
        Destination.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        Format.ItemsSource = new[] { "ps1", "bat", "sh" };
        Format.SelectedItem = tools.ScriptFormat;

        foreach (Branch row in rows)
        {
            var check = new CheckBox
            {
                Content = row.Local,
                Tag = row,
                IsChecked = row.Git != null || row.Svn != null,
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
        Script.Text = "";
        Status.Text = "";
    }

    private async void Preview(object? sender, RoutedEventArgs e)
    {
        bool rebuild = _repository != null && Rebuild.IsChecked == true;
        Branch[] selected = _branches;
        string target = _directory;
        string primary = _primaryBranch;

        if (rebuild)
        {
            target = MainWindow.Value(Destination);
            selected = Branches.Children.Cast<CheckBox>()
                .Where(check => check.IsChecked == true)
                .Select(check => (Branch)check.Tag!)
                .ToArray();

            if (!selected.Any(branch => branch.Local == primary))
            {
                primary = selected.FirstOrDefault()?.Local ?? "";
            }
        }

        IsEnabled = false;
        SaveButton.IsEnabled = false;
        Status.Text = "正在生成…";
        try
        {
            var configurator = new GitSvnConfigurator(_tools);
            Repository? existing = rebuild ? null : _repository;
            Setup setup = await Task.Run(() => configurator.Configure(target, selected, primary, _fromGit || rebuild, existing));
            Script.Text = setup.Script(FormatName, Portable.IsChecked == true ? new Tools() : null);
            SaveButton.IsEnabled = true;
            Status.Text = "";
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
        finally
        {
            IsEnabled = true;
        }
    }

    private async void Save(object? sender, RoutedEventArgs e)
    {
        IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions()
        {
            SuggestedFileName = $"setup.{FormatName}",
            DefaultExtension = FormatName,
            FileTypeChoices = [new(FormatName) { Patterns = ["*." + FormatName] }]
        });
        string? target = file?.TryGetLocalPath();
        if (target == null)
        {
            return;
        }

        try
        {
            Setup.Save(target, Script.Text!, FormatName);
            Close(target);
        }
        catch (Exception ex)
        {
            Status.Text = ex.Message;
        }
    }
}
