using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using static GitSubstation.EtoGui.UiLanguage;

namespace GitSubstation.EtoGui;

internal sealed class BranchPicker : Dialog<string[]?>
{
    private readonly StackLayout _entries = new();
    private readonly Label _status = new() { Text = Translate("Loading branches…", "正在查询分支…") };
    private readonly Button _confirm = new() { Text = Translate("OK", "确定"), Enabled = false };
    private readonly List<string> _selected = [];

    public BranchPicker(GitSvnConfigurator core, string url, bool svn, bool multiple, string current)
    {
        Title = svn
            ? Translate("Select SVN Branches", "选择 SVN 分支")
            : Translate("Select Git Branches", "选择 Git 分支");
        Resizable = true;
        AutoSize = false;
        Size = new Size(520, 360);
        MinimumSize = new Size(360, 240);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _entries.Padding = new Padding(gap);
        _entries.Spacing = gap;
        _confirm.Visible = multiple;
        _confirm.Click += (_, _) => Close(_selected.ToArray());
        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new Label { Text = url, ToolTip = url, Wrap = WrapMode.None, Trimming = TextTrimming.CharacterEllipsis },
                new StackLayoutItem(new Scrollable { Content = _entries }, true),
                TableLayout.Horizontal(gap, new TableCell(_status, true), _confirm)
            }
        };
        Shown += async (_, _) =>
        {
            try
            {
                if (svn)
                {
                    SvnBranchInfo[] branches = await Task.Run(() => core.ListSvnBranches(url));
                    if (IsDisposed)
                    {
                        return;
                    }
                    foreach (SvnBranchInfo branch in branches)
                    {
                        string name = branch.Path == "." ? url.TrimEnd('/').Split('/').Last() : branch.Path;
                        string label = branch.Revision is long revision ? $"r{revision}   {name}" : name;
                        AddBranch(branch.Path, label, multiple, branch.Path == current);
                    }
                }
                else
                {
                    string[] branches = await Task.Run(() => core.ListGit(url));
                    if (IsDisposed)
                    {
                        return;
                    }
                    foreach (string branch in branches)
                    {
                        AddBranch(branch, branch, multiple, false);
                    }
                }

                int count = _entries.Items.Count;
                _status.Text = count == 0
                    ? Translate("No branches found", "未找到分支")
                    : Translate($"Branches: {count}", $"共 {count} 个分支");
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    _status.Text = ex.Message;
                }
            }
        };
    }

    private void AddBranch(string path, string label, bool multiple, bool current)
    {
        var check = new CheckBox { Text = label };
        if (current)
        {
            check.Font = SystemFonts.Bold();
        }

        check.CheckedChanged += (_, _) =>
        {
            if (!multiple)
            {
                Close([path]);
                return;
            }

            if (check.Checked == true)
            {
                _selected.Add(path);
            }
            else
            {
                _selected.Remove(path);
            }
            _confirm.Enabled = _selected.Count > 0;
            _status.Text = Translate($"Selected: {_selected.Count}", $"已选 {_selected.Count} 个分支");
        };
        _entries.Items.Add(check);
    }
}
