using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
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
    private readonly DirectoryInfo _workspace = Directory.CreateTempSubdirectory("Orbit-");

    public void Dispose()
    {
        // Git and svnadmin create read-only repository files on Windows.
        if (OperatingSystem.IsWindows())
        {
            foreach (FileInfo file in _workspace.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                file.IsReadOnly = false;
            }
        }

        _workspace.Delete(true);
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

    [Fact]
    public void SvnDiagnosticsPreserveChinesePaths()
    {
        // The Windows Eto host enables the system code page for svn diagnostics.
        if (OperatingSystem.IsWindows())
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        string root = CreateProject("主线");
        var core = new GitSvnConfigurator(new Tools());
        Assert.Equal(".", Assert.Single(core.ListSvnBranches(root + "/主线")).Path);

        const string missing = "未知分支";
        var error = Assert.Throws<InvalidOperationException>(() => core.ListSvnBranches(root + "/" + missing));
        Assert.DoesNotContain('\uFFFD', error.Message);
        Encoding encoding = Encoding.GetEncoding(0);
        if (encoding.GetString(encoding.GetBytes(missing)) == missing)
        {
            Assert.Contains(missing, error.Message);
        }
    }

    private void CreateGitRemote()
    {
        Run("git", "init", "-b", "main", "remote");
        Git("remote", "-c", "user.name=Tester", "-c", "user.email=tester@example.invalid",
            "commit", "--allow-empty", "-m", "Initial commit");
        Git("remote", "branch", "next");
    }

    [AvaloniaFact]
    public async Task CreateTwoRepositoriesInOneWindow()
    {
        CreateGitRemote();

        var main = new MainWindow();
        main.Show();
        RadioButton source = main.FindControl<RadioButton>("FromGit")!;
        TextBox remote = main.FindControl<TextBox>("GitUrl")!;
        TextBox location = main.FindControl<TextBox>("Location")!;
        Controls rows = main.FindControl<StackPanel>("Rows")!.Children;
        Button run = FindButton(main, "直接执行");
        source.IsChecked = true;
        remote.Text = Path.Combine(_workspace.FullName, "remote");

        foreach (string name in new[] { "main", "next" })
        {
            BranchLine row = Assert.IsType<BranchLine>(Assert.Single(rows));
            Assert.False(location.IsReadOnly);
            Assert.True(string.IsNullOrEmpty(location.Text));
            Assert.True(row.FindControl<RadioButton>("Primary")!.IsChecked);
            Assert.True(row.FindControl<Button>("Remove")!.IsVisible);
            Assert.True(source.IsChecked);
            Assert.Equal(Path.Combine(_workspace.FullName, "remote"), remote.Text);
            row.FindControl<TextBox>("Local")!.Text = name;
            row.FindControl<TextBox>("Upstream")!.Text = name;
            if (name == "main")
            {
                location.Text = _workspace.FullName;
                Click(run);
                await WaitForAsync(() => main.IsEnabled);
                Assert.Equal(_workspace.FullName, location.Text);
                Assert.Same(row, Assert.Single(rows));
            }

            location.Text = Path.Combine(_workspace.FullName, name);
            Click(run);
            await WaitForAsync(() => main.IsEnabled);
            Assert.Equal("配置完成。", main.FindControl<TextBlock>("Status")!.Text);
            Assert.Equal(name, Git(name, "branch", "--show-current"));
            Assert.True(string.IsNullOrEmpty(location.Text));
            BranchLine empty = Assert.IsType<BranchLine>(Assert.Single(rows));
            Assert.All(empty.GetVisualDescendants().OfType<TextBox>(), box => Assert.True(string.IsNullOrEmpty(box.Text)));
        }

        main.Close();
    }

    [AvaloniaFact]
    public async Task SelectGitBranchesWithoutSvn()
    {
        CreateGitRemote();

        var main = new MainWindow();
        main.Show();
        main.FindControl<TextBox>("GitUrl")!.Text = Path.Combine(_workspace.FullName, "remote");
        Controls rows = main.FindControl<StackPanel>("Rows")!.Children;
        Click(FindButton(main, "选择分支"));
        BranchPicker picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        foreach (CheckBox branch in await GetBranchChoicesAsync(picker))
        {
            Click(branch);
        }

        Click(picker.FindControl<Button>("Confirm")!);
        await WaitForAsync(() => rows.Count == 2);
        BranchLine first = (BranchLine)rows[0];
        BranchLine next = (BranchLine)rows[1];
        Assert.Equal("main", first.FindControl<TextBox>("Upstream")!.Text);
        Assert.Equal("next", next.FindControl<TextBox>("Local")!.Text);

        Click(next.FindControl<Button>("PickGit")!);
        picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        CheckBox[] choices = await GetBranchChoicesAsync(picker);
        Click(choices.Single(box => (string?)box.Content == "main"));
        await WaitForAsync(() => next.FindControl<TextBox>("Upstream")!.Text == "main");
        Assert.Equal("next", next.FindControl<TextBox>("Local")!.Text);
        Assert.True(string.IsNullOrEmpty(next.FindControl<TextBox>("SvnBranch")!.Text));
        main.Close();
    }

    [AvaloniaFact]
    public async Task SelectSingleSvnBranch()
    {
        string url = CreateProject("src");
        var main = new MainWindow();
        main.Show();
        Controls rows = main.FindControl<StackPanel>("Rows")!.Children;
        foreach (string local in new[] { "main", "work" })
        {
            BranchLine row = Assert.IsType<BranchLine>(Assert.Single(rows));
            Assert.Equal("main", row.FindControl<TextBox>("Local")!.Text);
            if (local != "main")
            {
                row.FindControl<TextBox>("Local")!.Text = local;
            }

            main.FindControl<TextBox>("SvnUrl")!.Text = url;
            Click(FindButton(main, "查询分支"));
            BranchPicker picker = main.OwnedWindows.OfType<BranchPicker>().Single();
            CheckBox branch = Assert.Single(await GetBranchChoicesAsync(picker));
            Assert.Equal("r1   catalog", branch.Content);
            Assert.Equal(FontWeight.Bold, branch.FontWeight);

            Click(branch);
            Click(picker.FindControl<Button>("Confirm")!);
            await WaitForAsync(() => Mapping(row).SvnPath == ".");
            Assert.Equal((local, ".", "svn/catalog"), Mapping(row));
            Assert.Single(rows);
            Click(FindButton(main, "新建"));
        }

        main.Close();
    }

    [AvaloniaFact]
    public async Task ExportSvnBranchWithEmptyTrackingRef()
    {
        string url = CreateProject("branches/pilot");
        var main = new MainWindow();
        main.Show();
        main.FindControl<TextBox>("SvnUrl")!.Text = url;
        main.FindControl<TextBox>("Location")!.Text = Path.Combine(_workspace.FullName, "checkout");
        BranchLine row = main.GetVisualDescendants().OfType<BranchLine>().Single();
        row.FindControl<TextBox>("SvnBranch")!.Text = "branches/pilot";

        Click(FindButton(main, "导出脚本…"));
        ExportWindow export = main.OwnedWindows.OfType<ExportWindow>().Single();
        Click(FindButton(export, "生成预览"));
        await WaitForAsync(() => export.IsEnabled);

        string? script = export.FindControl<TextBox>("Script")!.Text;
        Assert.Contains("git init -b main", script);
        Assert.Contains("branches/pilot:refs/remotes/svn/pilot", script);
        export.Close();
        main.Close();
    }

    [AvaloniaFact]
    public async Task SelectSvnBranches()
    {
        string url = new Uri(_workspace.FullName).AbsoluteUri;
        Run("svnadmin", "create", _workspace.FullName);
        Run("svn", "mkdir", "--parents", "-m", "Create branches",
            $"{url}/Orbit/trunk/src", $"{url}/Orbit/branches/edge", $"{url}/Orbit/branches/pilot",
            $"{url}/Orbit/tags/v1", $"{url}/Other/trunk");

        var main = new MainWindow();
        Assert.Equal("GitSubstation", main.Title);
        main.Show();
        main.FindControl<TextBox>("SvnUrl")!.Text = url;
        Click(FindButton(main, "查询分支"));
        BranchPicker picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        CheckBox[] branches = await GetBranchChoicesAsync(picker);
        string[] expected = ["r1   Orbit/trunk", "r1   Other/trunk", "r1   Orbit/branches/edge", "r1   Orbit/branches/pilot"];
        Assert.Equal(expected, branches.Select(branch => branch.Content).ToArray());

        // Select edge before trunk to verify that the default branch is independent of click order.
        CheckBox orbitTrunk = branches[0];
        CheckBox otherTrunk = branches[1];
        CheckBox edge = branches[2];
        CheckBox pilot = branches[3];
        foreach (CheckBox branch in new[] { edge, orbitTrunk, pilot, otherTrunk })
        {
            Click(branch);
        }
        Button confirm = picker.FindControl<Button>("Confirm")!;
        Assert.True(confirm.IsEnabled);
        Click(confirm);

        Controls rows = main.FindControl<StackPanel>("Rows")!.Children;
        await WaitForAsync(() => rows.Count == 4);
        BranchLine[] lines = rows.Cast<BranchLine>().ToArray();
        Assert.Equal(("main", "Orbit/trunk", "svn/trunk"), Mapping(lines[0]));
        Assert.Equal(("edge", "Orbit/branches/edge", "svn/edge"), Mapping(lines[1]));
        Assert.Equal(("pilot", "Orbit/branches/pilot", "svn/pilot"), Mapping(lines[2]));
        Assert.Equal(("main-2", "Other/trunk", "svn/trunk-2"), Mapping(lines[3]));

        // Changing the SVN path must preserve a manually entered tracking ref.
        lines[1].FindControl<TextBox>("Tracking")!.Text = "svn/custom";
        Click(lines[1].FindControl<Button>("PickSvn")!);
        CheckBox[] single = await GetBranchChoicesAsync(main.OwnedWindows.OfType<BranchPicker>().Single());
        Assert.Equal(FontWeight.Bold, single[2].FontWeight);
        Assert.NotEqual(FontWeight.Bold, single[3].FontWeight);
        Click(single[3]);
        await WaitForAsync(() => Mapping(lines[1]) == ("edge", "Orbit/branches/pilot", "svn/custom"));

        // An automatically assigned ref follows a newly selected sibling branch.
        Run("svn", "mkdir", "--parents", "-m", "Start project", $"{url}/branch/Orbit");
        Run("svn", "copy", "--parents", "-m", "Create branch", $"{url}/branch/Orbit", $"{url}/branch/team/Orbit");
        Click(FindButton(main, "新建"));
        main.FindControl<TextBox>("SvnUrl")!.Text = $"{url}/branch/Orbit";
        Click(FindButton(main, "查询分支"));
        picker = main.OwnedWindows.OfType<BranchPicker>().Single();
        CheckBox[] related = await GetBranchChoicesAsync(picker);
        Assert.Equal("r2   Orbit", related[0].Content);
        Assert.Equal(FontWeight.Bold, related[0].FontWeight);
        CheckBox team = related.Single(c => c.Content as string == "r3   ../team/Orbit");
        Assert.NotEqual(FontWeight.Bold, team.FontWeight);

        Click(team);
        Click(related[0]);
        Click(picker.FindControl<Button>("Confirm")!);
        await WaitForAsync(() => rows.Count == 2);
        Assert.Equal(("main", ".", "svn/Orbit"), Mapping((BranchLine)rows[0]));
        Assert.Equal(("team", "../team/Orbit", "svn/team"), Mapping((BranchLine)rows[1]));
        Click(((BranchLine)rows[1]).FindControl<Button>("Remove")!);
        var primary = (BranchLine)rows[0];
        Click(primary.FindControl<Button>("PickSvn")!);
        CheckBox[] choices = await GetBranchChoicesAsync(main.OwnedWindows.OfType<BranchPicker>().Single());
        Click(choices[1]);
        await WaitForAsync(() => Mapping(primary).SvnPath == "../team/Orbit");
        Assert.Equal(("main", "../team/Orbit", "svn/team"), Mapping(primary));
        main.Close();
    }

    private static (string? Local, string? SvnPath, string? Tracking) Mapping(BranchLine line) =>
        (line.FindControl<TextBox>("Local")!.Text, line.FindControl<TextBox>("SvnBranch")!.Text,
            line.FindControl<TextBox>("Tracking")!.Text);

    private static async Task<CheckBox[]> GetBranchChoicesAsync(BranchPicker picker)
    {
        Controls entries = picker.FindControl<StackPanel>("Entries")!.Children;
        await WaitForAsync(() => entries.Count > 0);
        return entries.Cast<CheckBox>().ToArray();
    }

    private static Button FindButton(Window window, string label) =>
        window.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == label);

    // 触发真实的按钮逻辑，同时覆盖命令绑定和复选框切换。
    private static void Click(Button button) => new ButtonAutomationPeer(button).Invoke();

    private static async Task WaitForAsync(Func<bool> ready)
    {
        Stopwatch timer = Stopwatch.StartNew();
        while (!ready())
        {
            if (timer.Elapsed > TimeSpan.FromSeconds(10))
            {
                Assert.Fail("Timed out waiting for the UI.");
            }

            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    private string Run(string file, params string[] args)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = _workspace.FullName,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["HOME"] = _workspace.FullName;
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(_workspace.FullName, "lab.gitconfig");
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (string arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        using Process process = Process.Start(start)!;
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string message = error.GetAwaiter().GetResult();
        Assert.True(process.ExitCode == 0, $"{file} {string.Join(' ', args)} ({process.ExitCode})\n{message}\n{output}");
        return output.ReplaceLineEndings("\n").TrimEnd('\n');
    }
}
