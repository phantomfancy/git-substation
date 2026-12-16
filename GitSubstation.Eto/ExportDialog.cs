using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using static GitSubstation.EtoGui.UiLanguage;

namespace GitSubstation.EtoGui;

internal sealed class ExportDialog : Dialog<string?>
{
    private readonly DropDown _format = new();
    private readonly CheckBox _portable = new() { Text = Translate("Use PATH", "从 PATH 查找工具") };
    private readonly CheckBox _rebuild = new() { Text = Translate("Rebuild on another PC", "换机重建") };
    private readonly TextBox _destination = new()
    {
        PlaceholderText = Translate("New repository path", "新仓库路径"),
        Visible = false
    };
    private readonly TextArea _preview = new() { ReadOnly = true, Wrap = false, Font = Fonts.Monospace(11) };
    private readonly Label _status = new();
    private readonly Button _save = new() { Text = Translate("Save…", "保存…"), Enabled = false };
    private readonly List<CheckBox> _branches = [];
    // Eto normalizes line endings in TextArea. Save the original script.
    private string _script = "";
    private string Format => _format.SelectedValue as string ?? "ps1";

    public ExportDialog(Tools tools, Repository? repository, string path, Branch[] branches, string primary, bool fromGit)
    {
        Title = Translate("Export Script", "导出脚本");
        Resizable = true;
        AutoSize = false;
        Size = new Size(780, 460);
        MinimumSize = new Size(540, 350);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _format.DataStore = new[] { "ps1", "bat", "sh" };
        _format.SelectedValue = tools.ScriptFormat;
        _destination.Text = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));

        var generate = new Button { Text = Translate("Preview", "生成预览") };
        var layout = new StackLayout { Spacing = gap, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _rebuild.Visible = repository != null;
        layout.Items.Add(TableLayout.Horizontal(gap * 2, _format, _portable, _rebuild, null, generate));
        if (repository != null)
        {
            var choices = new StackLayout { Spacing = gap, Padding = new Padding(gap) };
            foreach (Branch branch in branches)
            {
                var check = new CheckBox { Text = branch.Local, Checked = branch.Svn != null || branch.Git != null };
                check.CheckedChanged += Changed;
                _branches.Add(check);
                choices.Items.Add(check);
            }

            var scroll = new Scrollable { Content = choices, Height = 90, Visible = false };
            _rebuild.CheckedChanged += (_, _) =>
            {
                scroll.Visible = _destination.Visible = _rebuild.Checked == true;
            };
            layout.Items.Add(_destination);
            layout.Items.Add(scroll);
        }

        layout.Items.Add(new StackLayoutItem(_preview, true));
        layout.Items.Add(TableLayout.Horizontal(gap, new TableCell(_status, true), _save));
        Content = layout;

        _rebuild.CheckedChanged += Changed;
        _destination.TextChanged += Changed;
        _format.SelectedIndexChanged += Changed;
        _portable.CheckedChanged += Changed;
        _save.Click += Save;
        generate.Click += async (_, _) =>
        {
            bool rebuild = _rebuild.Checked == true;
            string target = rebuild ? _destination.Text.Trim() : path;
            Branch[] selected = rebuild ? branches.Where((_, i) => _branches[i].Checked == true).ToArray() : branches;
            string first = rebuild && !selected.Any(branch => branch.Local == primary)
                ? selected.FirstOrDefault()?.Local ?? "" : primary;
            Content.Enabled = false;
            _status.Text = Translate("Generating…", "正在生成…");
            _save.Enabled = false;
            try
            {
                var core = new GitSvnConfigurator(tools);
                Setup setup = await Task.Run(() => core.Configure(target, selected, first,
                    fromGit || rebuild, rebuild ? null : repository));
                if (IsDisposed)
                {
                    return;
                }
                _script = setup.Script(Format, _portable.Checked == true ? new Tools() : null);
                _preview.Text = _script;
                _save.Enabled = true;
                _status.Text = "";
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _status.Text = ex.Message;
                }
            }
            finally
            {
                if (!IsDisposed)
                {
                    Content.Enabled = true;
                }
            }
        };
    }

    private void Changed(object? sender, EventArgs e)
    {
        _save.Enabled = false;
        _preview.Text = _script = "";
        _status.Text = "";
    }

    private void Save(object? sender, EventArgs e)
    {
        using var dialog = new SaveFileDialog { FileName = $"setup.{Format}" };
        dialog.Filters.Add(new FileFilter(Format, "." + Format));
        if (dialog.ShowDialog(this) != DialogResult.Ok)
        {
            return;
        }

        try
        {
            Setup.Save(dialog.FileName, _script, Format);
            Close(dialog.FileName);
        }
        catch (Exception ex)
        {
            _status.Text = ex.Message;
        }
    }
}
