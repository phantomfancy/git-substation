using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class SettingsDialog : Dialog<Tools?>
{
    private readonly SettingsViewModel _model;
    private readonly TextBox _git = new() { PlaceholderText = "git" };
    private readonly TextBox _svn = new() { PlaceholderText = "svn" };
    private readonly TextBox _gitSvn = new() { PlaceholderText = Strings.UseGitSvn };
    private readonly DropDown _format = new();
    private readonly Label _versions = new();

    public SettingsDialog(SettingsViewModel model)
    {
        _model = model;
        InitializeComponent();
    }

    private void BrowseTool(TextBox path)
    {
        using var dialog = new OpenFileDialog();
        if (dialog.ShowDialog(this) != DialogResult.Ok)
        {
            return;
        }

        // 文件选择属于平台交互，路径保存策略由两套界面共用。
        path.Text = SettingsViewModel.ToolPath(dialog.FileName);
    }

    private void SaveSettings(object? sender, EventArgs e)
    {
        Tools? tools = _model.Save();
        if (tools != null)
        {
            Close(tools);
        }
    }

    private void InitializeComponent()
    {
        Title = Strings.SettingsTitle;
        Resizable = true;
        AutoSize = false;
        Size = new Size(640, 300);
        MinimumSize = new Size(460, 280);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _git.TextBinding.Bind(_model, vm => vm.Git);
        _svn.TextBinding.Bind(_model, vm => vm.Svn);
        _gitSvn.TextBinding.Bind(_model, vm => vm.GitSvn);
        _versions.TextBinding.Bind(_model, vm => vm.Versions, DualBindingMode.OneWay);
        _format.DataStore = new[] { "ps1", "bat", "sh" };
        _format.SelectedValue = _model.Format;
        _format.SelectedIndexChanged += (_, _) => _model.Format = (string)_format.SelectedValue;
        var detect = new Button { Command = _model.DetectCommand, Text = Strings.DetectTools };
        var save = new Button { Text = Strings.Save };
        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new TableLayout
                {
                    Spacing = new Size(gap, gap),
                    Rows =
                    {
                        PathRow("Git", _git),
                        PathRow("SVN", _svn),
                        PathRow("git-svn", _gitSvn)
                    }
                },
                TableLayout.Horizontal(gap, LabelFor(Strings.ScriptFormat), _format, null),
                new StackLayoutItem(_versions, true),
                TableLayout.Horizontal(gap, detect, null, save)
            }
        };
        Shown += async (_, _) => await _model.DetectAsync();
        save.Click += SaveSettings;
    }

    private static Label LabelFor(string text) =>
        new() { Text = text, Width = 84, VerticalAlignment = VerticalAlignment.Center };

    private TableRow PathRow(string name, TextBox path)
    {
        var browse = new Button { Text = Strings.Browse };
        browse.Click += (_, _) => BrowseTool(path);
        return new TableRow(LabelFor(name), new TableCell(path, true), browse);
    }
}
