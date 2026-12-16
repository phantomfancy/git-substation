using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using static GitSubstation.EtoGui.UiLanguage;

namespace GitSubstation.EtoGui;

internal sealed class SettingsDialog : Dialog<Tools?>
{
    private readonly Tools _tools;
    private readonly TextBox _git = new() { PlaceholderText = "git" };
    private readonly TextBox _svn = new() { PlaceholderText = "svn" };
    private readonly TextBox _gitSvn = new() { PlaceholderText = Translate("Use git svn", "自动使用 git svn") };
    private readonly DropDown _format = new();
    private readonly Label _versions = new();

    public SettingsDialog(Tools tools)
    {
        _tools = tools;
        Title = Translate("Tool Settings", "工具配置");
        Resizable = true;
        AutoSize = false;
        Size = new Size(640, 300);
        MinimumSize = new Size(460, 280);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _git.Text = tools.Git;
        _svn.Text = tools.Svn;
        _gitSvn.Text = tools.GitSvn;
        _format.DataStore = new[] { "ps1", "bat", "sh" };
        _format.SelectedValue = tools.ScriptFormat;
        var detect = new Button { Text = Translate("Check Tools", "检测工具") };
        var save = new Button { Text = Translate("Save", "保存") };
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
                TableLayout.Horizontal(gap, LabelFor(Translate("Script format", "脚本格式")), _format, null),
                new StackLayoutItem(_versions, true),
                TableLayout.Horizontal(gap, detect, null, save)
            }
        };
        detect.Click += async (_, _) => await DetectAsync();
        Shown += async (_, _) => await DetectAsync();
        save.Click += (_, _) =>
        {
            try
            {
                Tools updated = ReadTools();
                updated.Save();
                Close(updated);
            }
            catch (Exception ex)
            {
                _versions.Text = ex.Message;
            }
        };
    }

    private static Label LabelFor(string text) =>
        new() { Text = text, Width = 84, VerticalAlignment = VerticalAlignment.Center };

    private TableRow PathRow(string name, TextBox path)
    {
        var browse = new Button { Text = Translate("Browse…", "浏览…") };
        browse.Click += (_, _) =>
        {
            using var dialog = new OpenFileDialog();
            if (dialog.ShowDialog(this) == DialogResult.Ok)
            {
                string relative = Path.GetRelativePath(AppContext.BaseDirectory, dialog.FileName);
                path.Text = Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar)
                    ? dialog.FileName : "." + Path.DirectorySeparatorChar + relative;
            }
        };
        return new TableRow(LabelFor(name), new TableCell(path, true), browse);
    }

    private Tools ReadTools() => _tools with
    {
        Git = string.IsNullOrWhiteSpace(_git.Text) ? "git" : _git.Text.Trim(),
        Svn = string.IsNullOrWhiteSpace(_svn.Text) ? "svn" : _svn.Text.Trim(),
        GitSvn = _gitSvn.Text.Trim(),
        ScriptFormat = _format.SelectedValue as string ?? new Tools().ScriptFormat
    };

    private async Task DetectAsync()
    {
        Tools tools = ReadTools();
        _versions.Text = Translate("Checking tools…", "正在检测…");
        string result = await Task.Run(tools.Versions);
        if (!IsDisposed)
        {
            _versions.Text = result;
        }
    }
}
