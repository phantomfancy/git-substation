using Eto;
using Eto.Forms;

namespace GitSubstation.EtoGui;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
#if WINDOWS
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
#endif
        string backend = OperatingSystem.IsWindows() ? Platforms.WinForms
            : OperatingSystem.IsMacOS() ? Platforms.Mac64 : Platforms.Gtk;
        using var app = new Application(backend);
        app.Run(new MainForm());
    }
}
