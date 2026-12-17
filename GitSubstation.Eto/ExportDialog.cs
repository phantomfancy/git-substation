using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class ExportDialog : Dialog<string?>
{
    private readonly ExportViewModel _model;
    private readonly CheckBox _portable = new() { Text = Strings.UsePath };
    private readonly CheckBox _rebuild = new() { Text = Strings.Rebuild };
    private readonly TextBox _destination = new()
    {
        PlaceholderText = Strings.Destination,
        Visible = false
    };
    private readonly DropDown _format = new();
    private readonly TextArea _preview = new() { ReadOnly = true, Wrap = false, Font = Fonts.Monospace(11) };
    private readonly Label _status = new();
    private readonly Button _save = new() { Text = Strings.SaveAs, Enabled = false };

    public ExportDialog(ExportViewModel model)
    {
        _model = model;
        InitializeComponent();
    }

    private void SaveScript(object? sender, EventArgs e)
    {
        // 只把用户选择的文件路径交给 ViewModel，不能从文本框取回脚本。
        string format = _model.Format;
        using var dialog = new SaveFileDialog { FileName = $"setup.{format}" };
        dialog.Filters.Add(new FileFilter(format, "." + format));
        if (dialog.ShowDialog(this) == DialogResult.Ok && _model.Save(dialog.FileName))
        {
            Close(dialog.FileName);
        }
    }

    private void InitializeComponent()
    {
        Title = Strings.ExportTitle;
        Resizable = true;
        AutoSize = false;
        Size = new Size(780, 460);
        MinimumSize = new Size(540, 350);
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        Padding = new Padding(gap * 2, gap + gap / 2);
        _format.DataStore = new[] { "ps1", "bat", "sh" };
        _format.SelectedValue = _model.Format;
        _format.SelectedIndexChanged += (_, _) => _model.Format = (string)_format.SelectedValue;
        _destination.TextBinding.Bind(_model, vm => vm.Destination);
        _portable.CheckedChanged += (_, _) => _model.Portable = _portable.Checked == true;
        _preview.TextBinding.Bind(_model, vm => vm.Script, DualBindingMode.OneWay);
        _status.TextBinding.Bind(_model, vm => vm.Status, DualBindingMode.OneWay);
        _save.Bind(button => button.Enabled, _model, vm => vm.CanSave, DualBindingMode.OneWay);

        var generate = new Button { Command = _model.GeneratePreviewCommand, Text = Strings.Preview };
        var layout = new StackLayout { Spacing = gap, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        _rebuild.Visible = _model.CanRebuild;
        layout.Items.Add(TableLayout.Horizontal(gap * 2, _format, _portable, _rebuild, null, generate));

        if (_model.CanRebuild)
        {
            var options = new StackLayout { Spacing = gap, Padding = new Padding(gap) };
            foreach (ExportBranch choice in _model.Choices)
            {
                var option = new CheckBox
                {
                    Text = choice.Branch.Local,
                    Checked = choice.Selected
                };
                option.CheckedChanged += (_, _) => choice.Selected = option.Checked == true;
                options.Items.Add(option);
            }

            var choices = new Scrollable { Content = options, Height = 90, Visible = false };
            _rebuild.CheckedChanged += (_, _) =>
            {
                _model.Rebuild = _rebuild.Checked == true;
                choices.Visible = _model.Rebuild;
                _destination.Visible = choices.Visible;
            };
            layout.Items.Add(_destination);
            layout.Items.Add(choices);
        }

        layout.Items.Add(new StackLayoutItem(_preview, true));
        layout.Items.Add(TableLayout.Horizontal(gap, new TableCell(_status, true), _save));
        Content = layout;

        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ExportViewModel.IsBusy) && !IsDisposed)
            {
                Content.Enabled = !_model.IsBusy;
            }
        };
        _save.Click += SaveScript;
    }
}
