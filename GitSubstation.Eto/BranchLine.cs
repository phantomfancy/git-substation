using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Core;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class BranchLine : IBranchRow
{
    private const int PrimaryWidth = 46;
    private const int ButtonWidth = 36;

    public Branch? Original { get; }
    public RadioButton Primary { get; }

    // Let the table shrink the text columns when the scrollbar appears.
    public TextBox Local { get; } = new() { Width = 0 };
    public TextBox SvnBranch { get; } = new() { Width = 0 };
    private readonly TextBox _tracking = new() { Width = 0 };
    private readonly TextBox _upstream = new() { Width = 0 };

    public Button PickSvn { get; } = new() { Text = "…", Width = ButtonWidth };
    public Button PickGit { get; } = new() { Text = "…", Width = ButtonWidth };
    public Button Remove { get; } = new() { Text = "×", Width = ButtonWidth };
    public TableLayout View { get; }

    public string LocalName { get => Local.Text.Trim(); set => Local.Text = value; }
    public string SvnPath { get => SvnBranch.Text.Trim(); set => SvnBranch.Text = value; }
    public string TrackingRef { get => _tracking.Text.Trim(); set => _tracking.Text = value; }
    public string GitName { get => _upstream.Text.Trim(); set => _upstream.Text = value; }

    public BranchLine(RadioButton? group, Branch? original, int gap)
    {
        Primary = new RadioButton(group) { Width = PrimaryWidth };
        Original = original;
        if (original != null)
        {
            LocalName = original.Local;
            Local.ReadOnly = true;
            SvnPath = original.Svn?.Path == "" ? "." : original.Svn?.Path ?? "";
            TrackingRef = original.Svn?.Tracking ?? "";
            GitName = original.Git?.Name ?? "";
            Remove.Enabled = false;
        }

        View = Row(gap, Primary, Local, SvnBranch, PickSvn, _tracking, _upstream, PickGit, Remove);
    }

    public static TableLayout Header(int gap, UiLanguage language) => Row(gap,
        language.Caption(new Label { Width = PrimaryWidth }, "Default", "默认"),
        language.Caption(new Label(), "Local branch", "本地分支"),
        language.Caption(new Label(), "SVN branch", "SVN 分支"), new Label { Width = ButtonWidth },
        language.Caption(new Label(), "SVN ref", "SVN 引用"),
        language.Caption(new Label(), "Git branch", "Git 分支"), new Label { Width = ButtonWidth },
        new Label { Width = ButtonWidth });

    private static TableLayout Row(int gap, Control primary, Control local, Control svn, Control pickSvn,
        Control tracking, Control git, Control pickGit, Control remove)
    {
        var row = TableLayout.Horizontal(gap, primary, new TableCell(local, true), new TableCell(svn, true),
            pickSvn, new TableCell(tracking, true), new TableCell(git, true), pickGit, remove);

        // The WinForms group box content otherwise uses a different font from the form.
        foreach (TextControl control in row.Controls.OfType<TextControl>())
        {
            control.Font = SystemFonts.Default();
        }

        return row;
    }
}
