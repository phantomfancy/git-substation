using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class BranchLine : TableLayout
{
    private const int PrimaryWidth = 46;
    private const int ButtonWidth = 36;

    public BranchRowViewModel Row { get; }
    public RadioButton Primary { get; }

    // 允许文本列随垂直滚动条的出现而收窄。
    public TextBox Local { get; } = new() { Width = 0 };
    public TextBox SvnBranch { get; } = new() { Width = 0 };
    private readonly TextBox _tracking = new() { Width = 0 };
    private readonly TextBox _upstream = new() { Width = 0 };

    public Button PickSvn { get; } = new() { Text = "…", Width = ButtonWidth };
    public Button PickGit { get; } = new() { Text = "…", Width = ButtonWidth };
    public Button RemoveButton { get; } = new() { Text = "×", Width = ButtonWidth };

    public BranchLine(RadioButton? group, BranchRowViewModel row, int gap)
    {
        Row = row;
        Primary = new RadioButton(group) { Width = PrimaryWidth };
        Local.ReadOnly = row.Original != null;
        RemoveButton.Enabled = row.Original == null;

        // 表格只负责编辑，两个 GUI 共用同一套命名、回填和冲突处理规则。
        Local.TextBinding.Bind(row, item => item.LocalName);
        SvnBranch.TextBinding.Bind(row, item => item.SvnPath);
        _tracking.TextBinding.Bind(row, item => item.TrackingRef);
        _upstream.TextBinding.Bind(row, item => item.GitName);

        Spacing = new Size(gap, 0);
        Rows.Add(new TableRow(
            Primary,
            new TableCell(Local, true),
            new TableCell(SvnBranch, true),
            PickSvn,
            new TableCell(_tracking, true),
            new TableCell(_upstream, true),
            PickGit,
            RemoveButton));
        SetRowFont(this);
    }

    public static TableLayout Header(int gap, UiLanguage language)
    {
        var header = TableLayout.Horizontal(gap,
            language.BindText(new Label { Width = PrimaryWidth }, () => Strings.Default),
            new TableCell(language.BindText(new Label(), () => Strings.LocalBranch), true),
            new TableCell(language.BindText(new Label(), () => Strings.SvnBranch), true),
            new Label { Width = ButtonWidth },
            new TableCell(language.BindText(new Label(), () => Strings.SvnRef), true),
            new TableCell(language.BindText(new Label(), () => Strings.GitBranch), true),
            new Label { Width = ButtonWidth },
            new Label { Width = ButtonWidth });
        SetRowFont(header);
        return header;
    }

    private static void SetRowFont(TableLayout row)
    {
        // WinForms 分组框内的默认字体与窗体不同，统一后表头和各行才能对齐。
        foreach (TextControl control in row.Controls.OfType<TextControl>())
        {
            control.Font = SystemFonts.Default();
        }
    }
}
