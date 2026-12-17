using Avalonia.Controls;

namespace GitSubstation.Avalonia;

// 行数据由父窗口传入，文本框直接绑定到 BranchRowViewModel。
public partial class BranchLine : UserControl
{
    public BranchLine() => InitializeComponent();
}
