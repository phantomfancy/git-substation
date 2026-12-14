using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public sealed partial class GitSvnConfigurator
{
    // On an existing repository only the supplied rows are edited.
    public Setup Configure(string directory, IEnumerable<Branch> rows, string primary,
        bool fromGit = false, Repository? existing = null)
    {
        var branches = rows.OrderByDescending(b => b.Local == primary).ToList();
        if (string.IsNullOrWhiteSpace(directory) || branches.Count == 0)
            throw new ArgumentException("请选择仓库目录和分支。");
        if (branches.DistinctBy(b => b.Local).Count() != branches.Count)
            throw new ArgumentException("本地分支名重复。");
        if (!branches.Any(b => b.Local == primary) && existing?.Current != primary &&
            existing?.Branches.Any(b => b.Local == primary) != true)
            throw new ArgumentException("请选择默认分支。");

        var setup = new Setup(existing?.Directory ?? directory, existing == null, tools);
        if (existing == null) setup.Git("init", "-b", primary, "--", directory);
        ConfigureRemotes(setup, branches, existing);

        var mappings = existing?.Mappings.ToList() ?? [];
        var uuids = new Dictionary<Remote, string>();
        var fetch = new HashSet<string>();
        var create = new List<(string Local, string Start)>();
        foreach (var row in branches)
        {
            var (local, svn, git) = row;
            var old = existing?.Branches.Find(b => b.Local == local);
            if (old == row && (svn == null || existing!.Refs.Contains(svn.Ref))) continue;
            ValidateRef(local);
            if (git != null) ValidateRef(git.Name);
            if (old == null && svn == null && git == null)
                throw new ArgumentException($"{local} 缺少分支来源。");

            if (old?.Svn is { } prior && prior != svn)
            {
                if (existing!.Branches.Any(b => b.Local != local && b.Svn == prior))
                    throw new ArgumentException($"{prior.Tracking} 还被其他本地分支使用。");
                setup.Git("config", "--fixed-value", "--unset-all", $"svn-remote.{prior.Remote.Name}.fetch", prior.Fetch);
                mappings.Remove(prior);
            }

            var useGit = old == null && git != null && (fromGit || svn == null);
            var source = useGit ? git!.Ref : old != null ? $"refs/heads/{local}" : null;
            var previous = old?.Svn?.Url ?? existing?.Candidates.GetValueOrDefault(local);
            if (old != null && svn != null && previous != svn.Url)
                throw new ArgumentException($"{local} 的历史与目标 SVN 目录不匹配，请从 SVN 新建分支。");
            if (svn != null && !mappings.Contains(svn))
            {
                if (mappings.Any(m => m.Tracking == svn.Tracking || m.Url == svn.Url))
                    throw new ArgumentException($"SVN 目录或引用已关联其他映射 {svn.Tracking}");
                AddMapping(setup, svn, source, existing, uuids);
                mappings.Add(svn);
                fetch.Add(svn.Remote.Name);
            }
            else if (svn != null && existing != null && !existing.Refs.Contains(svn.Ref))
                fetch.Add(svn.Remote.Name);

            if (old != null) continue;
            if (existing != null || local != primary)
                create.Add((local, useGit ? git!.Ref : svn!.Ref));
            else if (useGit)
                setup.Git("switch", "--no-track", "-c", local, git!.Ref);
            else
            {
                // The first fetch populates the unborn branch. Import only its mapping.
                setup.FetchSvn(svn!.Remote.Name);
                setup.Git("rev-parse", "--verify", svn.Ref);
                fetch.Remove(svn.Remote.Name);
            }
        }

        foreach (var name in fetch) setup.FetchSvn(name);
        foreach (var (local, start) in create) setup.Git("branch", "--no-track", local, start);
        foreach (var row in branches)
        {
            var old = existing?.Branches.Find(b => b.Local == row.Local);
            if (row.Git == old?.Git) continue;
            if (row.Git == null) setup.Git("branch", "--unset-upstream", row.Local);
            else setup.Git("branch", "--set-upstream-to=" + row.Git.Ref, row.Local);
        }
        if (existing != null && primary != "" && primary != existing.Current)
            setup.Git("switch", "--no-guess", primary);
        return setup;
    }

    private static void ConfigureRemotes(Setup setup, List<Branch> rows, Repository? existing)
    {
        var git = rows.Select(b => b.Git?.Remote).OfType<Remote>().Distinct().ToList();
        var svn = rows.Select(b => b.Svn?.Remote).OfType<Remote>().Distinct().ToList();
        foreach (var remote in git.Concat(svn))
        {
            if (!Regex.IsMatch(remote.Name, @"^[\w][\w.-]*$") || string.IsNullOrWhiteSpace(remote.Url))
                throw new ArgumentException($"请填写有效的远端名和地址 {remote.Name}");
            if (Regex.IsMatch(remote.Url, @"^https?://[^/]*@", RegexOptions.IgnoreCase))
                throw new ArgumentException("请移除 URL 中的登录信息，使用本机凭据管理器。");
        }
        foreach (var remote in git)
        {
            var old = existing?.GitRemotes.Find(r => r.Name == remote.Name);
            if (old == null) setup.Git("remote", "add", remote.Name, remote.Url);
            else if (old != remote) setup.Git("remote", "set-url", remote.Name, remote.Url);
            if (old != remote || rows.Any(b => b.Git?.Remote == remote && !existing!.Refs.Contains(b.Git.Ref)))
                setup.Git("fetch", remote.Name);
        }
        foreach (var remote in svn)
        {
            var old = existing?.SvnRemotes.Find(r => r.Name == remote.Name);
            if (old == null) setup.Git("config", $"svn-remote.{remote.Name}.url", remote.Url);
            else if (old != remote)
                throw new ArgumentException($"SVN 远端 {remote.Name} 已有其他地址，请使用新的远端名。");
        }
        foreach (var row in rows)
        {
            if (row.Svn == null || existing?.Mappings.Contains(row.Svn) == true) continue;
            if (git.Concat(existing?.GitRemotes ?? []).Any(r => row.Svn.Tracking.StartsWith(r.Name + "/")))
                throw new ArgumentException($"SVN 引用 {row.Svn.Tracking} 与 Git 远端重名。");
        }
    }

    private void AddMapping(Setup setup, SvnBranch svn, string? source, Repository? existing,
        Dictionary<Remote, string> uuids)
    {
        ValidateRef(svn.Tracking);
        if (svn.Path.Contains(':') || svn.Path.StartsWith('/') || svn.Path.Split('/').Contains(".."))
            throw new ArgumentException("SVN 目录请填写相对路径。");
        if (existing?.Refs.Contains(svn.Ref) == true)
        {
            // Unlinking keeps the ref and its revision map, so it can be reused.
            if (HistoryUrl(existing.Directory, svn.Ref) != svn.Url)
                throw new ArgumentException($"{svn.Tracking} 引用已存在，请选择新名称。");
        }
        else if (source != null)
        {
            // Anchor the tracking ref at the SVN commit, leaving later Git commits on the local branch.
            if (!uuids.TryGetValue(svn.Remote, out var uuid))
                uuids[svn.Remote] = uuid = Svn(svn.Remote.Url, "info", "--show-item", "repos-uuid");
            var url = Regex.Replace(svn.Url, @"[\\.^$|?*+(){}\[\]]", @"\$0");
            setup.Git("update-ref", svn.Ref, source + "^{/git-svn-id: " + url + "@[0-9]+ " + uuid + "}");
        }
        setup.Git("config", "--add", $"svn-remote.{svn.Remote.Name}.fetch", svn.Fetch);
    }

    private void ValidateRef(string name)
    {
        if (name.StartsWith('-') || name == "HEAD") throw new ArgumentException($"无效名称 {name}");
        new Command(tools.Git, ["check-ref-format", "refs/heads/" + name]).Run();
    }
}
