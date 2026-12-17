namespace GitSubstation.Core;

public record GitBranch(Remote Remote, string Name)
{
    public string Ref => $"refs/remotes/{Remote.Name}/{Name}";
}

public record SvnBranch(Remote Remote, string Path, string Tracking)
{
    /// <summary>从输入路径建立映射。“.”表示远端根目录，未指定引用名时按 SVN 路径推导。</summary>
    public static SvnBranch FromPath(Remote remote, string path, string? tracking = null)
    {
        tracking ??= SuggestNames(remote, path).Tracking;
        return new SvnBranch(remote, path == "." ? "" : path, tracking);
    }

    /// <summary>根据明确指定的分支名生成引用。历史恢复与 CLI 的等号简写都采用本地名。</summary>
    public static string TrackingFor(string branchName) => "svn/" + branchName;

    /// <summary>为 SVN 路径建议一对名称。trunk 默认映射到本地 main，跟踪引用仍是 svn/trunk。</summary>
    public static (string Local, string Tracking) SuggestNames(Remote remote, string path)
    {
        string url = remote.Url.TrimEnd('/');
        string name = (path is "." or "" ? url : path).TrimEnd('/').Split('/').Last();
        if (path.StartsWith("../", StringComparison.Ordinal) && url.EndsWith("/" + name, StringComparison.Ordinal))
        {
            // 同名项目用上级目录区分，例如 ../team/Orbit 取 team。
            name = path.Split('/').First(part => part != "..");
        }

        string local = name.Equals("trunk", StringComparison.OrdinalIgnoreCase) ? "main" : name;
        return (local, TrackingFor(name));
    }

    /// <summary>批量导入时优先选中当前路径，其次是 trunk、main，同级按输入顺序。</summary>
    public static string? PreferredPath(IEnumerable<string> paths) => paths.MinBy(DefaultBranchPriority);

    private static int DefaultBranchPriority(string path)
    {
        if (path == ".")
        {
            return 0;
        }

        return path.Split('/').Last().ToLowerInvariant() switch
        {
            "trunk" => 1,
            "main" => 2,
            _ => 3
        };
    }

    // git-svn-id 使用转义后的 URL，fetch 配置中仍然保留原始路径。
    public string Url
    {
        get
        {
            string url = Remote.Url.TrimEnd('/') + "/" + Path.Trim('/');
            return GitSvnConfigurator.EncodedUrl(url.TrimEnd('/'));
        }
    }

    public string Ref => $"refs/remotes/{Tracking}";
    internal string Fetch => $"{Path.Trim('/')}:{Ref}";
}

public record Branch(string Local, SvnBranch? Svn, GitBranch? Git)
{
    /// <summary>自动命名冲突时从 -2 开始追加序号，不更改显式指定的名称。</summary>
    public static string GetAvailableName(string name, IEnumerable<string> usedNames)
    {
        string candidate = name;
        int suffix = 2;
        while (usedNames.Contains(candidate))
        {
            candidate = $"{name}-{suffix++}";
        }

        return candidate;
    }
}
