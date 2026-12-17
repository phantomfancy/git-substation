using Eto.Forms;

namespace GitSubstation.EtoGui;

/// <summary>主窗口切换语言时重新取资源，只刷新标题和标签，保留输入与焦点。</summary>
internal sealed class UiLanguage
{
    public event Action? Changed;

    public void Refresh() => Changed?.Invoke();

    public T BindText<T>(T control, Func<string> text) where T : TextControl
    {
        Changed += () => control.Text = text();
        return control;
    }
}
