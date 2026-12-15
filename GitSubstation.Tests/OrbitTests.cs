using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GitSubstation.Core;
using GitSubstation.Avalonia;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(GitSubstation.Tests.TestAppBuilder))]

namespace GitSubstation.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions());
}

public sealed partial class OrbitTests : IDisposable
{
    private readonly DirectoryInfo lab = Directory.CreateTempSubdirectory("Orbit-");

    public void Dispose()
    {
        // Git and svnadmin create read-only repository files on Windows.
        if (OperatingSystem.IsWindows())
            foreach (var file in lab.EnumerateFiles("*", SearchOption.AllDirectories))
                file.IsReadOnly = false;
        lab.Delete(true);
    }

    [Fact]
    public void FollowCopiesWithoutNodeKind()
    {
        using var log = new StringReader("""
            <log><logentry revision="8"><paths>
              <path action="A" kind="">/branch/Orbit</path>
            </paths></logentry><logentry revision="9"><paths>
              <path action="A" kind="" copyfrom-path="/branch/Orbit" copyfrom-rev="8">/branch/team/Orbit</path>
            </paths></logentry><logentry revision="10"><paths>
              <path action="A" copyfrom-path="/branch/team/Orbit" copyfrom-rev="9">/branch/Preview</path>
              <path action="A" kind="" copyfrom-path="/branch/Other">/branch/OtherCopy</path>
              <path action="D" kind="">/branch/team</path>
            </paths></logentry></log>
            """);
        Assert.Equal(new[] { new SvnBranchInfo(".", 8), new SvnBranchInfo("../Preview", 10) },
            GitSvnConfigurator.ReadBranchHistory(log, "/branch", "Orbit").ToArray());
    }

    [AvaloniaFact]
    public async Task SelectSingleSvnBranch()
    {
        var url = CreateProject("src");
        var main = new MainWindow();
        main.Show();
        main.FindControl<TextBox>("SvnUrl")!.Text = url;
        Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "查询分支"));
        var picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        var branch = Assert.Single(await Entries(picker));
        Assert.Equal("r1   catalog", branch.Content);
        Assert.Equal(FontWeight.Bold, branch.FontWeight);
        branch.IsChecked = true;
        Click(branch);
        Click(picker.FindControl<Button>("Confirm")!);

        var rows = main.FindControl<StackPanel>("Rows")!.Children;
        await WaitFor(() => Mapping((BranchLine)rows[0]) == ("catalog", ".", "svn/catalog"));
        main.Close();
    }

    [AvaloniaFact]
    public async Task SelectSvnBranches()
    {
        var url = new Uri(lab.FullName).AbsoluteUri;
        Run("svnadmin", "create", lab.FullName);
        Run("svn", "mkdir", "--parents", "-m", "Create branches",
            $"{url}/Orbit/trunk/src", $"{url}/Orbit/branches/edge", $"{url}/Orbit/branches/pilot", $"{url}/Orbit/tags/v1");

        var main = new MainWindow();
        Assert.Equal("GitSubstation", main.Title);
        main.Show();
        main.FindControl<TextBox>("SvnUrl")!.Text = url;
        Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "查询分支"));
        var picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        var branches = await Entries(picker);
        Assert.Equal(new[] { "r1   Orbit/trunk", "r1   Orbit/branches/edge", "r1   Orbit/branches/pilot" },
            branches.Select(b => b.Content).ToArray());
        foreach (var branch in branches)
        {
            branch.IsChecked = true;
            Click(branch);
        }
        var confirm = picker.FindControl<Button>("Confirm")!;
        Assert.True(confirm.IsEnabled);
        Click(confirm);

        var rows = main.FindControl<StackPanel>("Rows")!.Children;
        await WaitFor(() => rows.Count == 3);
        var lines = rows.Cast<BranchLine>().ToArray();
        Assert.Equal(("main", "Orbit/trunk", "svn/main"), Mapping(lines[0]));
        Assert.Equal(("edge", "Orbit/branches/edge", "svn/edge"), Mapping(lines[1]));
        Assert.Equal(("pilot", "Orbit/branches/pilot", "svn/pilot"), Mapping(lines[2]));

        Click(lines[1].FindControl<Button>("PickSvn")!);
        var single = await Entries(main.OwnedWindows.OfType<BranchPicker>().Single());
        Assert.Equal(FontWeight.Bold, single[1].FontWeight);
        Assert.NotEqual(FontWeight.Bold, single[2].FontWeight);
        Click(single[2]);
        await WaitFor(() => Mapping(lines[1]) == ("edge", "Orbit/branches/pilot", "svn/edge"));

        Run("svn", "mkdir", "--parents", "-m", "Start project", $"{url}/branch/Orbit");
        Run("svn", "copy", "--parents", "-m", "Create branch", $"{url}/branch/Orbit", $"{url}/branch/team/Orbit");
        Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "新建"));
        main.FindControl<TextBox>("SvnUrl")!.Text = $"{url}/branch/Orbit";
        Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "查询分支"));
        picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        var related = await Entries(picker);
        Assert.Equal("r2   Orbit", related[0].Content);
        Assert.Equal(FontWeight.Bold, related[0].FontWeight);
        var team = related.Single(c => c.Content as string == "r3   ../team/Orbit");
        Assert.NotEqual(FontWeight.Bold, team.FontWeight);
        team.IsChecked = true;
        Click(team);
        Click(picker.FindControl<Button>("Confirm")!);
        await WaitFor(() => Mapping((BranchLine)rows[0]) == ("team", "../team/Orbit", "svn/team"));
        main.Close();
    }

    private static (string?, string?, string?) Mapping(BranchLine line) =>
        (line.FindControl<TextBox>("Local")!.Text, line.FindControl<TextBox>("SvnBranch")!.Text,
            line.FindControl<TextBox>("Tracking")!.Text);

    private static async Task<CheckBox[]> Entries(BranchPicker picker)
    {
        var entries = picker.FindControl<StackPanel>("Entries")!.Children;
        await WaitFor(() => entries.Count > 0);
        return entries.Cast<CheckBox>().ToArray();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static async Task WaitFor(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail("Timed out waiting for the UI.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private string Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = lab.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["HOME"] = lab.FullName;
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(lab.FullName, "lab.gitconfig");
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var message = error.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, $"{file} {string.Join(' ', args)} ({process.ExitCode})\n{message}\n{output}");
        return output.ReplaceLineEndings("\n").TrimEnd('\n');
    }
}
