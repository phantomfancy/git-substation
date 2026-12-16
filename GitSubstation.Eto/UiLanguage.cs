using System.Globalization;
using Eto.Forms;

namespace GitSubstation.EtoGui;

internal sealed class UiLanguage
{
    public event Action? Changed;

    public static string Translate(string english, string chinese) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? chinese : english;

    public void Apply(string language)
    {
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo(language == "en" ? "en-US" : "zh-CN");
        Changed?.Invoke();
    }

    public T Caption<T>(T control, string english, string chinese) where T : TextControl
    {
        Changed += () => control.Text = Translate(english, chinese);
        return control;
    }
}
