using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitSubstation.Core;
using GitSubstation.Gui;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GitSubstation.Tests;

[TestClass]
public sealed class OrbitTests
{
    [TestMethod]
    public void CliRoundTrip()
    {
        var cli = typeof(OrbitTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(a => a.Key == "CliPath").Value!;
        Run("pwsh", "-NoProfile", "-File", Path.Combine(AppContext.BaseDirectory, "Orbit.ps1"), "-Tool", cli);
    }

    [TestMethod]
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
        CollectionAssert.AreEquivalent(new[] { new SvnBranchInfo(".", 8), new SvnBranchInfo("../Preview", 10) },
            GitSvnConfigurator.ReadBranchHistory(log, "/branch", "Orbit").ToArray());
    }

    [TestMethod]
    public void SelectSvnBranches()
    {
        var lab = Directory.CreateTempSubdirectory("OrbitGui-");
        try
        {
            var url = new Uri(lab.FullName).AbsoluteUri;
            Run("svnadmin", "create", lab.FullName);
            Run("svn", "mkdir", "--parents", "-m", "Create branches",
                $"{url}/Orbit/trunk/src", $"{url}/Orbit/branches/edge", $"{url}/Orbit/branches/pilot", $"{url}/Orbit/tags/v1");

            AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
            var main = new MainWindow();
            Assert.AreEqual("GitSubstation", main.Title);
            main.Show();
            main.FindControl<TextBox>("SvnUrl")!.Text = url;
            Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "查询分支"));
            var picker = main.OwnedWindows.OfType<BranchPicker>().Single();
            var branches = Entries(picker);
            CollectionAssert.AreEqual(new[] { "r1   Orbit/trunk", "r1   Orbit/branches/edge", "r1   Orbit/branches/pilot" },
                branches.Select(b => b.Content).ToArray());
            foreach (var branch in branches)
            {
                branch.IsChecked = true;
                Click(branch);
            }
            var confirm = picker.FindControl<Button>("Confirm")!;
            Assert.IsTrue(confirm.IsEnabled);
            Click(confirm);

            var rows = main.FindControl<StackPanel>("Rows")!.Children;
            WaitFor(() => rows.Count == 3);
            var lines = rows.Cast<BranchLine>().ToArray();
            Assert.AreEqual(("main", "Orbit/trunk", "svn/main"), Mapping(lines[0]));
            Assert.AreEqual(("edge", "Orbit/branches/edge", "svn/edge"), Mapping(lines[1]));
            Assert.AreEqual(("pilot", "Orbit/branches/pilot", "svn/pilot"), Mapping(lines[2]));

            Click(lines[1].FindControl<Button>("PickSvn")!);
            var single = Entries(main.OwnedWindows.OfType<BranchPicker>().Single());
            Assert.AreEqual(FontWeight.Bold, single[1].FontWeight);
            Assert.AreNotEqual(FontWeight.Bold, single[2].FontWeight);
            Click(single[2]);
            WaitFor(() => Mapping(lines[1]) == ("edge", "Orbit/branches/pilot", "svn/edge"));

            Run("svn", "mkdir", "--parents", "-m", "Start project", $"{url}/branch/Orbit");
            Run("svn", "copy", "--parents", "-m", "Create branch", $"{url}/branch/Orbit", $"{url}/branch/team/Orbit");
            Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "新建"));
            main.FindControl<TextBox>("SvnUrl")!.Text = $"{url}/branch/Orbit";
            Click(main.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "查询分支"));
            picker = main.OwnedWindows.OfType<BranchPicker>().Single();
            var related = Entries(picker);
            Assert.AreEqual("r2   Orbit", related[0].Content);
            Assert.AreEqual(FontWeight.Bold, related[0].FontWeight);
            var team = related.Single(c => c.Content as string == "r3   ../team/Orbit");
            Assert.AreNotEqual(FontWeight.Bold, team.FontWeight);
            team.IsChecked = true;
            Click(team);
            Click(picker.FindControl<Button>("Confirm")!);
            WaitFor(() => Mapping((BranchLine)rows[0]) == ("team", "../team/Orbit", "svn/team"));
            main.Close();
        }
        finally
        {
            // svnadmin creates read-only repository files on Windows.
            if (OperatingSystem.IsWindows())
                foreach (var file in lab.EnumerateFiles("*", SearchOption.AllDirectories))
                    file.IsReadOnly = false;
            lab.Delete(true);
        }
    }

    private static (string?, string?, string?) Mapping(BranchLine line) =>
        (line.FindControl<TextBox>("Local")!.Text, line.FindControl<TextBox>("SvnBranch")!.Text,
            line.FindControl<TextBox>("Tracking")!.Text);

    private static CheckBox[] Entries(BranchPicker picker)
    {
        var entries = picker.FindControl<StackPanel>("Entries")!.Children;
        WaitFor(() => entries.Count > 0);
        return entries.Cast<CheckBox>().ToArray();
    }

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void WaitFor(Func<bool> ready)
    {
        var timer = Stopwatch.StartNew();
        while (!ready())
        {
            Dispatcher.UIThread.RunJobs();
            if (timer.Elapsed > TimeSpan.FromSeconds(10)) Assert.Fail("Timed out waiting for the UI.");
            Thread.Sleep(10);
        }
    }

    private static void Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.WaitForExit();
        Assert.AreEqual(0, process.ExitCode, file);
    }
}
