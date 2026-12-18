using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using GitSubstation.Core;
using GitSubstation.Desktop;

namespace GitSubstation.Avalonia;

public partial class MainWindow : Window
{
    private readonly MainViewModel _model = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        RefreshLanguage();
        _model.Rows.CollectionChanged += RowsChanged;
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Status))
            {
                ShowStatus();
            }
            if (e.PropertyName == nameof(MainViewModel.Title))
            {
                Title = _model.IsNew ? "GitSubstation" : $"GitSubstation · {_model.Title}";
            }
            if (e.PropertyName == nameof(MainViewModel.Primary))
            {
                foreach (BranchLine line in Rows.Children)
                {
                    line.Primary.IsChecked = line.DataContext == _model.Primary;
                }
            }
        };

        foreach (BranchRowViewModel row in _model.Rows)
        {
            AddRow(row);
        }
        UpdateRemoveActions();
        ShowStatus();
    }

    private void ChangeLanguage(object? sender, RoutedEventArgs e)
    {
        _model.ChangeLanguage(sender == English ? "en" : "zh");
        RefreshLanguage();
    }

    private void RefreshLanguage()
    {
        // 主窗口使用动态资源，切换语言时不重建控件，也不丢失正在编辑的分支。
        var texts = Strings.ResourceManager.GetResourceSet(CultureInfo.CurrentUICulture, true, true)!;
        foreach (DictionaryEntry text in texts)
        {
            Resources["Text." + text.Key] = text.Value;
        }
        English.IsChecked = _model.Tools.Language == "en";
        Chinese.IsChecked = !English.IsChecked;

        foreach (BranchLine line in Rows.Children)
        {
            if (line.DataContext is BranchRowViewModel { HistoryUrl: string url })
            {
                line.SvnBranch.PlaceholderText = string.Format(Strings.HistoryHint, url);
            }
        }
    }

    private void ShowStatus()
    {
        // git-svn 可能先输出多行警告，状态栏优先显示具体错误，提示中保留全文。
        string message = _model.Status;
        string[] lines = message.Split('\n');
        string? error = lines.FirstOrDefault(line =>
            line.StartsWith("Error from SVN,") || line.StartsWith("svn: E") ||
            line.StartsWith("fatal:") || line.StartsWith("error:"));
        Status.Text = error ?? lines[0];
        ToolTip.SetTip(Status, message);
    }

    // 行内编辑由编译绑定同步，增删时只操作对应的控件，避免丢失其他行的焦点。
    private void RowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Reset:
                Rows.Children.Clear();
                break;
            case NotifyCollectionChangedAction.Add:
                AddRow(_model.Rows[e.NewStartingIndex]);
                break;
            case NotifyCollectionChangedAction.Remove:
                Rows.Children.RemoveAt(e.OldStartingIndex);
                break;
        }
        UpdateRemoveActions();
    }

    private void AddRow(BranchRowViewModel row)
    {
        var line = new BranchLine { DataContext = row };
        line.Primary.IsChecked = row == _model.Primary;
        line.Primary.IsCheckedChanged += (_, _) =>
        {
            if (line.Primary.IsChecked == true)
            {
                _model.Primary = row;
            }
        };
        line.PickGit.Click += async (_, _) => await _model.PickGitBranchesAsync(ShowPickerAsync, row);
        line.PickSvn.Click += async (_, _) => await _model.PickSvnBranchesAsync(ShowPickerAsync, row);
        line.Remove.Click += (_, _) => _model.RemoveBranch(row);
        line.Local.IsReadOnly = row.Original != null;
        line.Remove.IsEnabled = row.Original == null;
        if (row.HistoryUrl != null)
        {
            line.SvnBranch.PlaceholderText = string.Format(Strings.HistoryHint, row.HistoryUrl);
            ToolTip.SetTip(line.SvnBranch, row.HistoryUrl);
        }
        Rows.Children.Add(line);
    }

    private void Add(object? sender, RoutedEventArgs e)
    {
        _model.AddBranch();
        ((BranchLine)Rows.Children[^1]).Local.Focus();
        BranchScroll.ScrollToEnd();
    }

    private void UpdateRemoveActions()
    {
        bool canRemove = _model.Rows.Any(row => row.Original == null);
        RemoveMenu.IsEnabled = canRemove;
        RemoveTool.IsEnabled = canRemove;
    }

    private void ChooseRowToRemove(object? sender, RoutedEventArgs e)
    {
        // 只列出尚未写入仓库的新行，行号与表格保持一致。
        var menu = new ContextMenu { Placement = PlacementMode.Bottom };
        for (int i = 0; i < _model.Rows.Count; i++)
        {
            BranchRowViewModel row = _model.Rows[i];
            if (row.Original != null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(row.LocalName) ? row.SvnPath.Trim() : row.LocalName.Trim();
            var item = new MenuItem { Header = string.Format(Strings.RowName, i + 1, name) };
            item.Click += (_, _) => _model.RemoveBranch(row);
            menu.Items.Add(item);
        }
        menu.Open(RemoveTool);
    }

    private async void ShowAbout(object? sender, RoutedEventArgs e)
    {
        await new AboutWindow().ShowDialog(this);
    }

    private Task<string[]?> ShowPickerAsync(BranchPickerViewModel picker)
    {
        return new BranchPicker(picker).ShowDialog<string[]?>(this);
    }

    private async void AddSvn(object? sender, RoutedEventArgs e) =>
        await _model.PickSvnBranchesAsync(ShowPickerAsync);

    private async void AddGit(object? sender, RoutedEventArgs e) =>
        await _model.PickGitBranchesAsync(ShowPickerAsync);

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
            _model.Location = path;
        }
    }

    private async void Open(object? sender, RoutedEventArgs e)
    {
        string? path = await PickFolderAsync();
        if (path != null)
        {
            await _model.OpenAsync(path);
        }
    }

    private async void Settings(object? sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(new SettingsViewModel(_model.Tools));
        Tools? updated = await dialog.ShowDialog<Tools?>(this);
        if (updated != null)
        {
            _model.Tools = updated;
        }
    }

    private async void Export(object? sender, RoutedEventArgs e)
    {
        var dialog = new ExportWindow(_model.CreateExport());
        string? file = await dialog.ShowDialog<string?>(this);
        if (file != null)
        {
            _model.ScriptSaved(file);
        }
    }
}
