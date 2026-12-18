using GitSubstation.Core;
using Xunit;

namespace GitSubstation.Tests;

public sealed class ConfigurationTests
{
    private readonly GitSvnConfigurator _core = new(new Tools());

    [Theory]
    [InlineData("trunk", "main", "svn/trunk")]
    [InlineData(".", "Orbit", "svn/Orbit")]
    [InlineData("../team/Orbit", "team", "svn/team")]
    [InlineData("branches/测试", "测试", "svn/测试")]
    public void SuggestBranchNamesFromSvnPath(string path, string local, string tracking)
    {
        var remote = new Remote("svn", "https://example.invalid/branch/Orbit");
        Assert.Equal((local, tracking), SvnBranch.SuggestNames(remote, path));

        SvnBranch branch = SvnBranch.FromPath(remote, path);
        Assert.Equal(tracking, branch.Tracking);
        Assert.Equal(path == "." ? "" : path, branch.Path);
        Assert.Equal("svn/custom", SvnBranch.FromPath(remote, path, "svn/custom").Tracking);
    }

    [Fact]
    public void MatchGitAndSvnBranchesWithoutAWindow()
    {
        var svn = new Remote("svn", "https://example.invalid/project");
        var git = new Remote("origin", "https://example.invalid/mirror.git");
        var mappings = new BranchMappings(svn, git);
        mappings.AddGitBranches(["main", "next"]);
        Branch[] branches = mappings.AddSvnBranches(["branches/next", "trunk"]);

        Assert.Equal(2, branches.Length);
        Assert.Equal("main", branches[0].Git?.Name);
        Assert.Equal("svn/trunk", branches[0].Svn?.Tracking);
        Assert.Equal("next", branches[1].Git?.Name);
        Assert.Equal("svn/next", branches[1].Svn?.Tracking);
    }

    [Fact]
    public void ReserveExistingAndExplicitTrackingNamesBeforeAutomaticOnes()
    {
        var svn = new Remote("svn", "https://example.invalid/project");
        var git = new Remote("origin", "https://example.invalid/mirror.git");
        var current = new SvnBranch(svn, "A/trunk", "svn/trunk");
        var other = new SvnBranch(svn, "archive", "svn/archive");
        var original = new Branch("main", current, null);
        var repository = new Repository("repo", "main", [original], [git], [svn], [current, other], [], []);
        var mappings = new BranchMappings(svn, git, repository);
        mappings.Entries.Add(new BranchInput("main", "A/trunk"));
        mappings.Entries.Add(new BranchInput("work", "B/trunk"));
        mappings.Entries.Add(new BranchInput("custom", "C/trunk", "svn/trunk-2"));

        // 第一条映射不与自身冲突，后来手写的名称优先于自动生成的名称。
        Branch[] branches = mappings.Resolve();
        Assert.Equal(current, branches[0].Svn);
        Assert.Equal("svn/trunk-3", branches[1].Svn?.Tracking);
        Assert.Equal("svn/trunk-2", branches[2].Svn?.Tracking);
        Assert.Equal(other, Assert.Single(repository.UnassignedSvnMappings));
    }

    [Fact]
    public void RebuildHonorsExplicitDefaultBeforeCurrentBranch()
    {
        var origin = new Remote("origin", "https://example.invalid/mirror.git");
        Branch[] branches =
        [
            new("dev", null, new GitBranch(origin, "dev")),
            new("main", null, new GitBranch(origin, "main"))
        ];

        // 用同一份映射区分首次创建、保留当前分支以及用户明确指定的默认分支。
        Assert.Contains("git init -b dev", _core.Configure("copy", branches).Script("sh"));
        Assert.Contains("git init -b main", _core.Rebuild("copy", branches, "main").Script("sh"));
        Assert.Contains("git init -b dev", _core.Rebuild("copy", branches, "main", "dev").Script("sh"));
        Assert.Contains("git init -b dev", _core.Rebuild("copy", branches, "removed").Script("sh"));
        Assert.Throws<ArgumentException>(() => _core.Rebuild("copy", branches, "main", "missing"));
        Assert.Throws<ArgumentException>(() => _core.Rebuild("copy", [], "main"));
    }
}
