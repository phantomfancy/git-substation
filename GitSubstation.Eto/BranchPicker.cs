using System.ComponentModel;
using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class BranchPicker : Dialog<string[]?>
{
    private readonly BranchPickerViewModel _model;
    private readonly StackLayout _entries = new();
    private readonly Button? _confirm;

    public BranchPicker(BranchPickerViewModel model)
    {
        _model = model;
        Title = model.Title;
        Resizable = true;
        AutoSize = false;
        Size = new Size(520, 360);
        MinimumSize = new Size(360, 240);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _entries.Padding = new Padding(gap);
        _entries.Spacing = gap;

        var status = new Label();
        status.TextBinding.Bind(model, vm => vm.Status, DualBindingMode.OneWay);
        if (model.Multiple)
        {
            _confirm = new Button { Text = Strings.Ok, Enabled = false };
            _confirm.Click += (_, _) => Close(model.Selected.ToArray());
        }

        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new Label { Text = model.Url, ToolTip = model.Url, Wrap = WrapMode.None, Trimming = TextTrimming.CharacterEllipsis },
                new StackLayoutItem(new Scrollable { Content = _entries }, true),
                TableLayout.Horizontal(gap, new TableCell(status, true), _confirm)
            }
        };

        // 远端查询可能晚于对话框关闭，关窗时解除订阅。
        model.PropertyChanged += ShowBranches;
        Closed += (_, _) => model.PropertyChanged -= ShowBranches;
    }

    private void ShowBranches(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BranchPickerViewModel.Choices))
        {
            return;
        }

        foreach (BranchChoice branch in _model.Choices)
        {
            var check = new CheckBox { Text = branch.Label };
            if (branch.IsCurrent)
            {
                check.Font = SystemFonts.Bold();
            }

            check.CheckedChanged += (_, _) =>
            {
                if (_confirm == null)
                {
                    Close([branch.Path]);
                    return;
                }
                _model.SetSelected(branch.Path, check.Checked == true);
                _confirm.Enabled = _model.Selected.Count > 0;
            };
            _entries.Items.Add(check);
        }
    }
}
