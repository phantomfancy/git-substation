using Eto.Drawing;
using Eto.Forms;
using GitSubstation.Desktop;

namespace GitSubstation.EtoGui;

internal sealed class AboutDialog : Dialog
{
    public AboutDialog()
    {
        int gap = (int)Math.Round(8 * LogicalPixelSize);
        string? version = typeof(AboutDialog).Assembly.GetName().Version?.ToString(3);
        string description = Strings.AboutDescription;
        var close = new Button { Text = Strings.Ok };
        Title = Strings.AboutTitle;
        Padding = new Padding(gap * 2);
        DefaultButton = close;
        AbortButton = close;
        Content = new StackLayout
        {
            Spacing = gap,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Items =
            {
                new Label { Text = $"GitSubstation  {version}", Font = SystemFonts.Bold() },
                new Label { Text = description, Wrap = WrapMode.None },
                new Label { Text = $"version v{version}" },
                new Label { Text = $"Copyright ©{DateTime.Now.Year}, phantomfancy" },
                new Label { Text = $"Licensed in GPL v2 license" },
                TableLayout.Horizontal(gap, null, close)
            }
        };
        close.Click += (_, _) => Close();
    }
}
