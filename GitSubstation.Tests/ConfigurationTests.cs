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
