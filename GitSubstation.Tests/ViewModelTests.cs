using System.Globalization;
using GitSubstation.Core;
using GitSubstation.Desktop;
using Xunit;

namespace GitSubstation.Tests;

public sealed class ViewModelTests
{
    [Fact]
    public void ReservePrimaryForTrunkAndPreserveCustomRef()
    {
        var model = new MainViewModel { SvnUrl = "https://example.invalid/project" };
        BranchRowViewModel main = Assert.Single(model.Rows);
        main.LocalName = "work";

        // 按勾选顺序先处理功能分支，仍需为 trunk 保留默认行。
        model.ApplySvnSelection(["branches/dev", "trunk"]);
        Assert.Same(main, model.Primary);
        Assert.Equal(("work", "trunk", "svn/trunk"), (main.LocalName, main.SvnPath, main.TrackingRef));

        BranchRowViewModel dev = model.Rows[1];
        dev.TrackingRef = "svn/custom";
        model.ApplySvnSelection(["branches/next"], dev);
        model.ApplyGitSelection(["remote-next"], dev);
        Branch branch = model.ReadBranches()[1];
        Assert.Equal("dev", branch.Local);
        Assert.Equal("svn/custom", branch.Svn?.Tracking);
        Assert.Equal("remote-next", branch.Git?.Name);
    }

    [Fact]
    public void SourceOnlyChangesAnUntouchedDefaultRow()
    {
        var model = new MainViewModel();
        BranchRowViewModel row = Assert.Single(model.Rows);
        Assert.Equal("main", row.LocalName);
        model.FromGit = true;
        Assert.Empty(row.LocalName);
        model.ApplyGitSelection(["work", "next"]);
        model.FromGit = false;
        Assert.Equal("work", row.LocalName);
        model.RemoveBranch(row);
        Assert.Equal("next", model.Primary?.LocalName);
        model.NewRepository();
        Assert.Equal("main", Assert.Single(model.Rows).LocalName);
    }

    [Fact]
    public async Task MissingUrlDoesNotOpenPicker()
    {
        var model = new MainViewModel();
        await model.PickGitBranchesAsync(_ => throw new InvalidOperationException());
        Assert.Equal(Strings.MissingGitUrl, model.Status);
        await model.PickSvnBranchesAsync(_ => throw new InvalidOperationException());
        Assert.Equal(Strings.MissingSvnUrl, model.Status);
    }

    [Fact]
    public async Task RebuildSelectionDoesNotReplaceOriginalMapping()
    {
        var remote = new Remote("origin", "https://example.invalid/project.git");
        Branch[] branches =
        [
            new("main", null, new GitBranch(remote, "main")),
            new("dev", null, new GitBranch(remote, "dev"))
        ];
        var repository = new Repository("project", "main", [.. branches], [remote], [], [], [], []);
        var model = new ExportViewModel(new Tools(), repository, "project", branches, "main", false);
        model.Rebuild = true;
        model.Choices[0].Selected = false;
        await model.GeneratePreviewAsync();
        Assert.Contains("git init -b dev", model.Script);
        Assert.True(model.CanSave);

        model.Rebuild = false;
        Assert.False(model.CanSave);
        Assert.Empty(model.Script);
        await model.GeneratePreviewAsync();
        Assert.True(model.CanSave);
        Assert.DoesNotContain("git init", model.Script);
        model.Portable = true;
        Assert.False(model.CanSave);
    }

    [Theory]
    [InlineData("zh-CN", "查询分支", "请选择仓库目录和分支。")]
    [InlineData("en-US", "Find…", "Specify a repository path and at least one branch.")]
    public void GuiAndCoreUseTheSameCulture(string language, string button, string error)
    {
        // 只在本测试的执行上下文内切换语言，不写入用户的工具配置。
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            Assert.Equal(button, Strings.Find);
            var core = new GitSvnConfigurator(new Tools());
            var exception = Assert.Throws<ArgumentException>(() => core.Configure("", [], ""));
            Assert.Equal(error, exception.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
