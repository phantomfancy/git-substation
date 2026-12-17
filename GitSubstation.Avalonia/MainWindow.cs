using System.Collections.Specialized;
using Avalonia.Controls;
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
        _model.Rows.CollectionChanged += RowsChanged;
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Status))
            {
                ShowStatus();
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
        ShowStatus();
    }

    private void ShowStatus()
    {
        // git-svn 可能先输出多行警告，状态栏优先显示具体错误，提示中保留全文。
        string message = _model.Status;
        string[] lines = message.Split('\n');
        string? error = lines.Skip(1).FirstOrDefault(line =>
            line.StartsWith("Error from SVN,") || line.StartsWith("svn: E") ||
            line.StartsWith("fatal:") || line.StartsWith("error:"));
        Status.Text = error == null ? message : $"{lines[0]}\n{error}";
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
        line.Remove.IsVisible = row.Original == null;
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
