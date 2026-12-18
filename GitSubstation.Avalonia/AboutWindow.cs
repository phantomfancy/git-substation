using Avalonia.Controls;
using Avalonia.Interactivity;

namespace GitSubstation.Avalonia;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        // 版本取自当前发布的 Avalonia 程序，与 Eto 的显示精度一致。
        VersionText.Text = $"v{typeof(AboutWindow).Assembly.GetName().Version?.ToString(3)}";
        CopyrightText.Text = $"Copyright ©{DateTime.Now.Year}, phantomfancy";
    }

    private void CloseDialog(object? sender, RoutedEventArgs e) => Close();
}
