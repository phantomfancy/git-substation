using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using GitSubstation.Desktop;

namespace GitSubstation.Avalonia;

internal partial class BranchPicker : Window
{
    private readonly BranchPickerViewModel _model;

    public BranchPicker(BranchPickerViewModel model)
    {
        InitializeComponent();
        DataContext = _model = model;
        Confirm.IsEnabled = false;

        // 用户可以在查询完成前关窗，关闭后不再创建选项控件。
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
            var check = new CheckBox { Content = branch.Label };
            if (branch.IsCurrent)
            {
                check.FontWeight = FontWeight.Bold;
            }
            check.Click += (_, _) =>
            {
                if (!_model.Multiple)
                {
                    Close(new[] { branch.Path });
                    return;
                }

                _model.SetSelected(branch.Path, check.IsChecked == true);
                Confirm.IsEnabled = _model.Selected.Count > 0;
            };
            Entries.Children.Add(check);
        }
    }

    private void Accept(object? sender, RoutedEventArgs e) => Close(_model.Selected.ToArray());
}
