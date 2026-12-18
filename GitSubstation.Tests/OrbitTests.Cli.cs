using System.Reflection;
using GitSubstation.Core;
using GitSubstation.Desktop;
using Xunit;

namespace GitSubstation.Tests;

public sealed partial class OrbitTests
{
    private static readonly string s_cliPath = typeof(OrbitTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(a => a.Key == "CliPath").Value!;

    private string DepotUrl => new Uri(Path.Combine(_workspace.FullName, "depot")).AbsoluteUri;
    private string Cli(params string[] args) => Run(s_cliPath, args);
    private string Git(string repo, params string[] args) => Run("git", ["-C", repo, .. args]);

    private string CreateProject(params string[] paths)
    {
        Run("git", "config", "--global", "user.name", "Lab Tester");
        Run("git", "config", "--global", "user.email", "tester@example.invalid");
        Run("git", "config", "--global", "core.autocrlf", "false");
        Run("svnadmin", "create", "depot");
        string url = DepotUrl + "/catalog";
        foreach (string path in paths)
        {
            DirectoryInfo folder = _workspace.CreateSubdirectory("import/" + path);
            File.WriteAllText(Path.Combine(folder.FullName, "source.txt"), path + "\n");
        }

        if (Directory.Exists(Path.Combine(_workspace.FullName, "import/branches")))
        {
            File.WriteAllText(Path.Combine(_workspace.FullName, "import/branches/README.txt"), "Not a branch");
        }

        Run("svn", "import", "--non-interactive", "import", url, "-m", "Create the Orbit project");
        return url;
    }

    [Fact]
    public void ListProjectBranches()
    {
        string url = CreateProject(
            "trunk", "branches/pilot", "branches/edge", "tags/v1", "docs", "trunk/src", "branches/pilot/src");
        Assert.Equal("catalog/trunk\ncatalog/branches/edge\ncatalog/branches/pilot", Cli("list-svn", DepotUrl));
        Assert.Equal("trunk\nbranches/edge\nbranches/pilot", Cli("list-svn", url));
        Assert.Equal("edge\npilot", Cli("list-svn", $"{url}/branches"));
        Assert.Equal(".", Cli("list-svn", $"{url}/trunk"));
        Assert.Equal(".", Cli("list-svn", $"{url}/branches/pilot"));
        Assert.Equal(".", Cli("list-svn", $"{url}/docs"));
        Assert.Equal("", Cli("list-svn", $"{url}/tags/v1"));
        Assert.Equal("", Cli("list-svn", $"{url}/docs/source.txt"));
    }

    [Fact]
    public async Task CliAndDesktopAssignTheSameSvnRefs()
    {
        string url = CreateProject("A/trunk", "B/trunk");
        string script = Cli("new", "work", "--svn", url,
            "--branch", "main", "A/trunk", "=", "-",
            "--branch", "main-2", "B/trunk", "=", "-",
            "--portable", "--export", "setup.sh");

        // 两个 SVN 分支都叫 trunk，本地名与跟踪引用分别避重。
        var model = new MainViewModel { SvnUrl = url, Location = "work" };
        model.ApplySvnSelection(["A/trunk", "B/trunk"]);
        ExportViewModel export = model.CreateExport();
        export.Format = "sh";
        export.Portable = true;
        await export.GeneratePreviewAsync();

        Assert.True(export.CanSave, export.Status);
        Assert.Contains("A/trunk:refs/remotes/svn/trunk", script);
        Assert.Contains("B/trunk:refs/remotes/svn/trunk-2", script);
        Assert.Equal(script, export.Script.TrimEnd('\n'));
    }

    [Fact]
    public void AddMappingWithoutMovingExistingBranches()
    {
        string url = CreateProject("trunk", "branches/pilot", "branches/edge");
        const string station = "first station";
        Cli("new", station, "--svn", url,
            "--branch", "main", "trunk", "=", "-",
            "--branch", "pilot", "branches/pilot", "=", "-");
        string trunk = Git(station, "rev-parse", "main");
        string pilot = Git(station, "rev-parse", "pilot");
        Cli("edit", station, "--branch", "edge", "branches/edge", "=", "-");
        Assert.Equal(trunk, Git(station, "rev-parse", "main"));
        Assert.Equal(pilot, Git(station, "rev-parse", "pilot"));
        Assert.Equal(Git(station, "rev-parse", "svn/edge"), Git(station, "rev-parse", "edge"));
    }

    [Fact]
    public void RestoreFromGitAndCommitToSvn()
    {
        string url = CreateProject("trunk", "branches/pilot", "branches/edge");
        const string station = "first station";
        Cli("new", station, "--svn", url,
            "--branch", "main", "trunk", "=", "-",
            "--branch", "pilot", "branches/pilot", "=", "-",
            "--branch", "edge", "branches/edge", "=", "-");
        string trunk = Git(station, "rev-parse", "main");
        string pilot = Git(station, "rev-parse", "pilot");
        string edge = Git(station, "rev-parse", "edge");
        Git(station, "commit", "--allow-empty", "-m", "Keep Git-only change");
        string tip = Git(station, "rev-parse", "main");

        // Restore from a Git mirror whose main branch has one Git-only commit.
        string mirror = Path.Combine(_workspace.FullName, "mirror.git");
        Run("git", "clone", "--bare", station, mirror);
        Assert.Equal("edge\nmain\npilot", Cli("list-git", mirror));
        const string repo = "restored";
        Cli("new", repo, "--from-git", "--git", mirror, "--svn", url, "--svn-name", "work", "--git-name", "team",
            "--branch", "desk", "trunk", "svn/central", "main",
            "--branch", "test-ui", "branches/pilot", "svn/check", "pilot",
            "--branch", "dev", "branches/edge", "svn/stage", "edge");

        void AssertBranches(string path)
        {
            Assert.Equal("desk", Git(path, "branch", "--show-current"));
            Assert.Equal(tip, Git(path, "rev-parse", "desk"));
            Assert.Equal(trunk, Git(path, "rev-parse", "svn/central"));
            Assert.Equal(pilot, Git(path, "rev-parse", "test-ui"));
            Assert.Equal(edge, Git(path, "rev-parse", "dev"));
            Assert.Equal("refs/heads/edge", Git(path, "config", "branch.dev.merge"));
            Assert.Equal(3, Git(path, "config", "--get-all", "svn-remote.work.fetch").Split('\n').Length);
        }

        void Rebuild(string format, string interpreter, params string[] args)
        {
            string file = $"setup.{format}";
            string destination = $"copy {format}";
            string preview = Cli("rebuild", repo, "--to", destination, "--portable", "--export", file);
            string script = File.ReadAllText(Path.Combine(_workspace.FullName, file));
            Assert.Equal(preview, script.ReplaceLineEndings("\n").TrimEnd('\n'));
            try
            {
                Run(interpreter, [.. args, file]);
            }
            catch (System.ComponentModel.Win32Exception ex) when (format == "ps1" && ex.NativeErrorCode == 2)
            {
                TestContext.Current.AddWarning("PowerShell unavailable. Skipped execution of the exported .ps1.");
                return;
            }
            AssertBranches(destination);
        }

        AssertBranches(repo);
        Assert.Contains("svn/central", Cli("show", repo));
        string subset = Cli("rebuild", repo, "--only", "dev", "--to", "subset", "--export", "subset.sh");
        Assert.Contains("git init -b dev", subset);
        Assert.Contains("svn/stage", subset);
        Assert.DoesNotContain("svn/central", subset);
        Assert.DoesNotContain("svn/check", subset);
        Assert.False(Directory.Exists(Path.Combine(_workspace.FullName, "subset")));

        Rebuild("ps1", "pwsh", "-NoProfile", "-File");
        if (OperatingSystem.IsWindows())
        {
            Rebuild("bat", "cmd.exe", "/d", "/c");
        }

        string bash = OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetDirectoryName(Run("git", "var", "GIT_SHELL_PATH"))!, "bash.exe")
            : "bash";
        Rebuild("sh", bash);

        // Verify that dcommit reaches the intended SVN branch.
        Git(repo, "switch", "dev");
        Git(repo, "svn", "rebase");
        File.WriteAllText(Path.Combine(_workspace.FullName, repo, "round-trip.txt"), "Orbit\n");
        Git(repo, "add", "round-trip.txt");
        Git(repo, "commit", "-m", "Verify edge round trip");
        Git(repo, "svn", "dcommit");
        Assert.Equal("Orbit", Run("svn", "cat", $"{url}/branches/edge/round-trip.txt"));
        Assert.Equal("2", Run("svn", "info", "--show-item", "revision", url));
    }

    [Fact]
    public async Task CliAndDesktopRebuildTheSameSelection()
    {
        // 给同一份本地 Git 仓库设置上游。只生成脚本，不访问远端。
        CreateGitRemote();
        Git("remote", "remote", "add", "origin", "https://example.invalid/mirror.git");
        foreach (string name in new[] { "main", "next" })
        {
            Git("remote", "config", $"branch.{name}.remote", "origin");
            Git("remote", "config", $"branch.{name}.merge", $"refs/heads/{name}");
        }

        string script = Cli("rebuild", "remote", "--only", "next", "--to", "copy", "--portable", "--export", "copy.sh");
        var model = new MainViewModel();
        await model.OpenAsync(Path.Combine(_workspace.FullName, "remote"));
        ExportViewModel export = model.CreateExport();
        export.Format = "sh";
        export.Destination = "copy";
        export.Rebuild = true;
        export.Portable = true;
        export.Choices.Single(choice => choice.Branch.Local == "main").Selected = false;
        await export.GeneratePreviewAsync();

        Assert.True(export.CanSave, export.Status);
        Assert.Contains("git init -b next", script);
        Assert.Equal(script, export.Script.TrimEnd('\n'));
    }

    [Fact]
    public void RestoreUnlinkAndReattachSvnHistory()
    {
        string url = CreateProject("trunk");
        Cli("new", "source", "--svn", url, "--branch", "main", "trunk", "=", "-");
        string trunk = Git("source", "rev-parse", "main");
        Git("source", "commit", "--allow-empty", "-m", "Keep Git-only change");
        string tip = Git("source", "rev-parse", "main");

        Run("git", "clone", "source", "plain");
        Cli("edit", "plain", "--svn", url, "--from-history");
        Assert.Equal(trunk, Git("plain", "rev-parse", "svn/main"));
        Assert.Equal(tip, Git("plain", "rev-parse", "main"));
        Cli("edit", "plain", "--branch", "main", "-", "-", "-");
        Assert.Equal(tip, Git("plain", "rev-parse", "main"));
        string config = Git("plain", "config", "--local", "--list");
        Assert.DoesNotContain("svn-remote.svn.fetch=", config);
        Assert.DoesNotContain("branch.main.remote=", config);
        for (int i = 0; i < 2; i++)
        {
            Cli("edit", "plain", "--branch", "main", "trunk", "svn/main", "main");
            Assert.Equal(trunk, Git("plain", "rev-parse", "svn/main"));
            Assert.Equal(tip, Git("plain", "rev-parse", "main"));
            Assert.Equal("trunk:refs/remotes/svn/main", Git("plain", "config", "--get-all", "svn-remote.svn.fetch"));
        }
    }

    [Fact]
    public void FetchStartsAtFirstRevisionIncludingCopyHistory()
    {
        string url = CreateProject("unrelated");
        Run("svn", "import", "import/unrelated", $"{url}/early", "-m", "First project");
        Run("svn", "import", "import/unrelated", $"{url}/source", "-m", "Original branch");
        Run("svn", "copy", $"{url}/source", $"{url}/copy", "-m", "Copy branch");
        string[] args =
        [
            "new", "checkout", "--svn", url,
            "--branch", "main", "copy", "=", "-",
            "--branch", "other", "source", "=", "-",
            "--branch", "early", "early", "=", "-"
        ];

        string script = Cli([.. args, "--export", "setup.sh"]);
        Assert.Contains("git svn fetch -r 2:HEAD svn", script);
        Assert.Contains("git svn fetch -r 1:HEAD svn", script);
        Cli(args);
        Assert.Equal("Original branch", Git("checkout", "log", "-1", "--format=%s", "main^"));
        Assert.Equal("First project", Git("checkout", "log", "-1", "--format=%s", "early"));
    }

    [Fact]
    public void PowerShellScriptQuotesOnlySpecialArguments()
    {
        var git = new GitBranch(new Remote("origin", "git@example.org:team/orbit.git"), "main");
        var configurator = new GitSvnConfigurator(new Tools());
        Setup setup = configurator.Configure("Orbit's $copy", [new Branch("main", null, git)], "main");
        string script = setup.Script("ps1");

        Assert.Contains("git init -b main -- 'Orbit''s $copy'", script);
        Assert.Contains("git remote add origin git@example.org:team/orbit.git", script);
        Assert.Contains("git branch --set-upstream-to=refs/remotes/origin/main main", script);
        Assert.DoesNotContain("$LASTEXITCODE", script);
    }

    [Fact]
    public void ScriptsUseInlineToolPaths()
    {
        string url = GitSvnConfigurator.SvnUrl(CreateProject("trunk"));
        string bridge = Path.Combine(Run("git", "--exec-path"), "git-svn");
        string cli = Path.Combine(_workspace.FullName, Path.GetFileName(s_cliPath));
        File.Copy(s_cliPath, cli);
        Run(cli, "tools", "--git-svn-path", bridge);
        Run(cli, "new", "direct", "--svn", url, "--branch", "main", "trunk", "=", "-");
        var svn = new SvnBranch(new Remote("svn", url), "trunk", "svn/trunk");
        var tools = new Tools { GitSvn = bridge };

        void Check(string format, string interpreter, params string[] args)
        {
            string file = $"setup.{format}";
            string destination = $"script {format}";
            var configurator = new GitSvnConfigurator(tools);
            Setup setup = configurator.Configure(destination, [new Branch("main", svn, null)], "main");
            string script = setup.Script(format);
            Assert.Contains("git init -b main -- ", script);
            Assert.Contains("git svn fetch svn", setup.Script(format, new Tools()));
            Assert.Contains("custom-bridge fetch svn", setup.Script(format, new Tools { GitSvn = "custom-bridge" }));
            Assert.Contains(script.Split('\n'), line =>
                line.StartsWith("git ") && line.Contains("--exec-path=") && line.Contains(" svn fetch svn"));

            Setup.Save(Path.Combine(_workspace.FullName, file), script, format);
            Run(interpreter, [.. args, file]);
            Assert.Equal(Git("direct", "show-ref"), Git(destination, "show-ref"));
            Assert.Equal(Git("direct", "config", "svn-remote.svn.fetch"), Git(destination, "config", "svn-remote.svn.fetch"));
        }

        if (OperatingSystem.IsWindows())
        {
            Check("ps1", "powershell.exe", "-NoProfile", "-File");
            Check("bat", "cmd.exe", "/d", "/c");
        }
        Check("sh", OperatingSystem.IsWindows()
            ? Path.Combine(Path.GetDirectoryName(Run("git", "var", "GIT_SHELL_PATH"))!, "bash.exe")
            : "bash");
    }

    [Fact]
    public void ChineseSvnUrlAndTrackingRef()
    {
        string root = CreateProject("图纸/主线");
        string url = $"{root}/图纸/主线";
        string encoded = new Uri(url).AbsoluteUri;
        const string repo = "工作目录";
        const string tracking = "svn/主线";
        Assert.Equal("r1\t.", Cli("list-svn", url, "--show-revision"));
        Cli("new", repo, "--svn", url, "--branch", "本地", ".", tracking, "-");
        string tip = Git(repo, "rev-parse", "本地");
        Assert.Equal(tip, Git(repo, "rev-parse", tracking));
        Assert.Equal(new Uri(GitSvnConfigurator.SvnUrl(url)).AbsoluteUri, Git(repo, "config", "svn-remote.svn.url"));
        var core = new GitSvnConfigurator(new Tools());
        Branch branch = Assert.Single(core.Open(Path.Combine(_workspace.FullName, repo)).Branches);
        Assert.Equal(tracking, branch.Svn?.Tracking);
        Assert.Equal("", branch.Svn?.Path);

        // Older repositories stored the literal URL. Reopening must not rewrite it.
        string literal = GitSvnConfigurator.SvnUrl(url);
        Git(repo, "config", "svn-remote.svn.url", literal);
        string script = Cli("edit", repo, "--svn", encoded, "--branch", "本地", ".", tracking, "-", "--export", "edit.sh");
        Assert.DoesNotContain("svn-remote.", script);
        Assert.Equal(literal, Git(repo, "config", "svn-remote.svn.url"));

        Run("git", "clone", repo, "restored");
        Cli("edit", "restored", "--svn", url, "--from-history");
        Assert.Equal(":refs/remotes/svn/本地", Git("restored", "config", "svn-remote.svn.fetch"));
        Assert.Equal(tip, Git("restored", "rev-parse", "svn/本地"));

        Cli("new", "nested", "--svn", $"{root}/图纸", "--branch", "main", "主线", "svn/main", "-");
        Assert.Equal(tip, Git("nested", "rev-parse", "svn/main"));
        Assert.Equal("图纸/主线", Git("nested", "show", "main:source.txt"));
    }

    [Fact]
    public void ListSingleSvnBranch()
    {
        string url = CreateProject("src");
        Run("svn", "mkdir", $"{url}/Orbit", "-m", "Create a standalone project");
        Run("svn", "mkdir", $"{url}/Orbit/src", "-m", "Add sources");

        Assert.Equal("r1\t.", Cli("list-svn", DepotUrl, "--show-revision"));
        Assert.Equal("r2\t.", Cli("list-svn", $"{url}/Orbit/", "--show-revision"));
    }

    [Fact]
    public void DetectCopiedBranches()
    {
        string url = CreateProject("Orbit", "Orbit/src");
        Run("svn", "mkdir", $"{url}/docs", "-m", "Add unrelated documentation");
        Run("svn", "copy", $"{url}/Orbit", $"{url}/Orbit-dev", "-m", "Create a sibling branch");
        Run("svn", "copy", "--parents", $"{url}/Orbit-dev", $"{url}/labs/next", "-m", "Branch from dev");
        Run("svn", "copy", $"{url}/Orbit/src", $"{url}/Orbit/tools", "-m", "Copy a component");
        Run("svn", "copy", "--parents", $"{url}/Orbit", $"{url}/tags/v1", "-m", "Tag a release");
        Run("svn", "copy", $"{url}/Orbit", $"{url}/obsolete", "-m", "Create a temporary branch");
        Run("svn", "delete", $"{url}/obsolete", "-m", "Remove the temporary branch");
        Assert.Equal("Orbit\nOrbit-dev\nlabs/next", Cli("list-svn", url + "/"));
        Cli("new", "custom", "--svn", url, "--branch", "next", "labs/next", "=", "-");
        Assert.Equal("labs/next:refs/remotes/svn/next", Git("custom", "config", "svn-remote.svn.fetch"));
    }

    [Fact]
    public void MapSiblingBranches()
    {
        string group = CreateProject("branch/Orbit", "branch/Orbit/src") + "/branch";
        string project = $"{group}/Orbit";
        Run("svn", "copy", "--parents", project, $"{group}/team/Orbit", "-m", "Make a nested branch");
        Run("svn", "copy", $"{group}/team/Orbit", $"{group}/Preview", "-m", "Copy a branch");
        Run("svn", "copy", "--parents", project, $"{group}/old/Orbit", "-m", "Make a retired branch");
        Run("svn", "delete", $"{group}/old", "-m", "Remove the retired branch");
        Run("svn", "mkdir", $"{group}/Other", "-m", "Unrelated project");
        Run("svn", "copy", $"{group}/Other", $"{group}/OtherCopy", "-m", "Unrelated copy");
        Assert.Equal(".\n../team/Orbit\n../Preview", Cli("list-svn", project));
        Assert.Equal("r1\t../../Orbit\nr2\t.\nr3\t../../Preview", Cli("list-svn", $"{group}/team/Orbit", "--show-revision"));

        Cli("new", "related", "--svn", project,
            "--branch", "main", ".", "=", "-",
            "--branch", "team", "../team/Orbit", "=", "-");
        Assert.Equal("Orbit:refs/remotes/svn/Orbit\nteam/Orbit:refs/remotes/svn/team",
            Git("related", "config", "--get-all", "svn-remote.svn.fetch"));
        Assert.Equal("branch/Orbit", Git("related", "show", "team:source.txt"));

        Cli("new", "single", "--svn", project, "--branch", "main", ".", "=", "-");
        string original = Git("single", "config", "svn-remote.svn.url");
        Cli("edit", "single", "--branch", "team", "../team/Orbit", "=", "-");
        Assert.Equal(original, Git("single", "config", "svn-remote.svn.url"));
        Assert.Equal("team/Orbit:refs/remotes/svn/team", Git("single", "config", "svn-remote.svn-branches.fetch"));
        Assert.Equal("branch/Orbit", Git("single", "show", "team:source.txt"));
    }
}
