using System.Collections.Specialized;
using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed partial class MainForm : Form
{
    private readonly MainViewModel _model = new();
    private readonly UiLanguage _language = new();
    private IEnumerable<BranchLine> Lines => _rows.Items.Select(item => (BranchLine)item.Control);

    public MainForm()
    {
        InitializeComponent();

        _svnName.TextBinding.Bind(_model, vm => vm.SvnName);
        _svnUrl.TextBinding.Bind(_model, vm => vm.SvnUrl);
        _gitName.TextBinding.Bind(_model, vm => vm.GitName);
        _gitUrl.TextBinding.Bind(_model, vm => vm.GitUrl);
        _location.TextBinding.Bind(_model, vm => vm.Location);

        _model.Rows.CollectionChanged += RowsChanged;
        _model.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.Status):
                    ShowStatus();
                    break;
                case nameof(MainViewModel.Title):
                    RefreshRepositoryText();
                    break;
                case nameof(MainViewModel.FromGit):
                    _fromSvn.Checked = !_model.FromGit;
                    break;
                case nameof(MainViewModel.Primary):
                    foreach (BranchLine line in Lines)
                    {
                        line.Primary.Checked = line.Row == _model.Primary;
                    }
                    break;
                case nameof(MainViewModel.IsNew):
                case nameof(MainViewModel.HasHistory):
                case nameof(MainViewModel.IsBusy):
                    UpdateControls();
                    break;
            }
        };

        foreach (BranchRowViewModel row in _model.Rows)
        {
            AddRow(row);
        }
        _language.Changed += RefreshRepositoryText;
        _language.Refresh();
        ShowStatus();
        UpdateControls();
    }

    private void BrowseLocalFolder(object? sender, EventArgs e)
    {
        string? path = PickFolder();
        if (path != null)
        {
            _model.Location = path;
        }
    }

    private string? PickFolder()
    {
        using var dialog = new SelectFolderDialog();
        return dialog.ShowDialog(this) == DialogResult.Ok ? dialog.Directory : null;
    }

    private async void OpenRepository(object? sender, EventArgs e)
    {
        string? path = PickFolder();
        if (path != null)
        {
            await _model.OpenAsync(path);
        }
    }

    // 只增删对应的控件，编辑现有行时不重建表格，以保留输入焦点。
    private void RowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Reset:
                _rows.Items.Clear();
                break;
            case NotifyCollectionChangedAction.Add:
                AddRow(_model.Rows[e.NewStartingIndex]);
                break;
            case NotifyCollectionChangedAction.Remove:
                _rows.Remove(_rows.Items[e.OldStartingIndex].Control);
                break;
        }
        _removeCommand.Enabled = !_model.IsBusy && _model.Rows.Any(row => row.Original == null);
    }

    private void AddRow(BranchRowViewModel row)
    {
        var line = new BranchLine(Lines.FirstOrDefault()?.Primary, row, _rows.Spacing);
        _rows.Items.Add(line);
        line.Primary.Checked = row == _model.Primary;
        line.Primary.CheckedChanged += (_, _) =>
        {
            if (line.Primary.Checked)
            {
                _model.Primary = row;
            }
        };
        line.PickSvn.Click += async (_, _) => await _model.PickSvnBranchesAsync(ShowPickerAsync, row);
        line.PickGit.Click += async (_, _) => await _model.PickGitBranchesAsync(ShowPickerAsync, row);
        line.RemoveButton.Click += (_, _) => _model.RemoveBranch(row);
    }

    private void AddBranch(object? sender, EventArgs e)
    {
        _model.AddBranch();
        Lines.Last().Local.Focus();
        _branchScroll.ScrollPosition = new Point(0, _branchScroll.ScrollSize.Height);
    }

    private void ChooseLineToRemove(object? sender, EventArgs e)
    {
        var menu = new ContextMenu();
        for (int i = 0; i < _model.Rows.Count; i++)
        {
            BranchRowViewModel row = _model.Rows[i];
            if (row.Original != null)
            {
                continue;
            }

            string name = string.IsNullOrWhiteSpace(row.LocalName) ? row.SvnPath.Trim() : row.LocalName.Trim();
            var item = new ButtonMenuItem { Text = string.Format(Strings.RowName, i + 1, name) };
            item.Click += (_, _) => _model.RemoveBranch(row);
            menu.Items.Add(item);
        }
        menu.Show(this);
    }

    private async Task<string[]?> ShowPickerAsync(BranchPickerViewModel picker)
    {
        using var dialog = new BranchPicker(picker);
        return await dialog.ShowModalAsync(this);
    }

    private void ExportScript(object? sender, EventArgs e)
    {
        using var dialog = new ExportDialog(_model.CreateExport());
        if (dialog.ShowModal(this) is string file)
        {
            _model.ScriptSaved(file);
        }
    }

    private void UpdateControls()
    {
        bool enabled = !_model.IsBusy;
        _source.Visible = _model.IsNew;
        _location.ReadOnly = !_model.IsNew;
        Content.Enabled = enabled;
        foreach (Command command in ToolBar.Items.Select(item => item.Command).OfType<Command>())
        {
            command.Enabled = enabled;
        }
        _browseCommand.Enabled = enabled && _model.IsNew;
        _historyCommand.Enabled = enabled && _model.HasHistory;
        _removeCommand.Enabled = enabled && _model.Rows.Any(row => row.Original == null);
    }

    private void ShowSettings(object? sender, EventArgs e)
    {
        using var dialog = new SettingsDialog(new SettingsViewModel(_model.Tools));
        _model.Tools = dialog.ShowModal(this) ?? _model.Tools;
    }

    private void ChangeLanguage(string language)
    {
        _model.ChangeLanguage(language);
        _language.Refresh();
    }

    private void RefreshRepositoryText()
    {
        Title = "GitSubstation · " + _model.Title;
        foreach (BranchLine line in Lines)
        {
            if (line.Row.HistoryUrl is string url)
            {
                line.SvnBranch.ToolTip = url;
                line.SvnBranch.PlaceholderText = string.Format(Strings.HistoryHint, url);
            }
        }
    }

    private void ShowStatus()
    {
        // 状态栏只显示关键错误，悬停可查看外部工具的完整输出。
        string message = _model.Status;
        _status.ToolTip = message;
        _status.Text = message.Split('\n').FirstOrDefault(line => line.StartsWith("Error from SVN,") ||
            line.StartsWith("svn: E") || line.StartsWith("fatal:") || line.StartsWith("error:")) ?? message;
    }

    private void ShowAbout(object? sender, EventArgs e)
    {
        using var dialog = new AboutDialog();
        dialog.ShowModal(this);
    }
}
