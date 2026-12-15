using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public sealed partial class GitSvnConfigurator
{
    internal static string Message(string english, string chinese) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? chinese : english;

    // On an existing repository only the supplied rows are edited.
    public Setup Configure(string directory, IEnumerable<Branch> rows, string primary,
        bool fromGit = false, Repository? existing = null)
    {
        List<Branch> branches = rows.OrderByDescending(branch => branch.Local == primary).ToList();
        ValidateSelection(directory, branches, primary, existing);

        var setup = new Setup(existing?.Directory ?? directory, existing == null, tools);
        if (existing == null)
        {
            setup.Git("init", "-b", primary, "--", directory);
        }

        ResolveSiblingBranches(branches, existing);
        ResolveUnicodeRoots(branches, existing);
        ConfigureRemotes(setup, branches, existing);
        ConfigureBranches(setup, branches, primary, fromGit, existing);
        ConfigureUpstreams(setup, branches, existing);

        if (existing != null && primary != "" && primary != existing.Current)
        {
            setup.Git("switch", "--no-guess", primary);
        }

        return setup;
    }

    private static void ValidateSelection(string directory, List<Branch> branches, string primary, Repository? existing)
    {
        if (string.IsNullOrWhiteSpace(directory) || branches.Count == 0)
        {
            throw new ArgumentException(Message("Specify a repository path and at least one branch.",
                "请选择仓库目录和分支。"));
        }

        if (branches.DistinctBy(branch => branch.Local).Count() != branches.Count)
        {
            throw new ArgumentException(Message("Duplicate local branch name.", "本地分支名重复。"));
        }

        bool primarySelected = branches.Any(branch => branch.Local == primary);
        bool primaryExists = existing != null && (existing.Current == primary ||
            existing.Branches.Any(branch => branch.Local == primary));
        if (!primarySelected && !primaryExists)
        {
            throw new ArgumentException(Message("Select a default branch.", "请选择默认分支。"));
        }
    }

    private void ConfigureBranches(Setup setup, List<Branch> branches, string primary, bool fromGit, Repository? existing)
    {
        List<SvnBranch> mappings = existing?.Mappings.ToList() ?? [];
        var repositoryIds = new Dictionary<Remote, string>();
        var pendingFetches = new List<SvnBranch>();
        var pendingBranches = new List<(string Local, string StartRef)>();

        long? FetchStart(SvnBranch branch) => existing == null && !fromGit ? FirstRevision(branch.Url) : null;

        foreach (Branch branch in branches)
        {
            string local = branch.Local;
            SvnBranch? svn = branch.Svn;
            GitBranch? git = branch.Git;
            Branch? existingBranch = existing?.Branches.Find(candidate => candidate.Local == local);
            if (existingBranch == branch && (svn == null || existing!.Refs.Contains(svn.Ref)))
            {
                continue;
            }

            ValidateRef(local);
            if (git != null)
            {
                ValidateRef(git.Name);
            }

            if (existingBranch == null && svn == null && git == null)
            {
                throw new ArgumentException(Message($"Specify a source branch for {local}.",
                    $"{local} 缺少分支来源。"));
            }

            if (existingBranch?.Svn is SvnBranch previousMapping && previousMapping != svn)
            {
                RemoveMapping(setup, existing!, local, previousMapping);
                mappings.Remove(previousMapping);
            }

            string? historyRef = ResolveHistoryRef(branch, existingBranch, existing, fromGit);
            if (svn != null)
            {
                if (!mappings.Contains(svn))
                {
                    AddMapping(setup, svn, historyRef, existing, repositoryIds, mappings);
                    pendingFetches.Add(svn);
                }
                else if (existing != null && !existing.Refs.Contains(svn.Ref))
                {
                    pendingFetches.Add(svn);
                }
            }

            if (existingBranch != null)
            {
                continue;
            }

            if (existing != null || local != primary)
            {
                pendingBranches.Add((local, historyRef ?? svn!.Ref));
            }
            else if (historyRef != null)
            {
                setup.Git("switch", "--no-track", "-c", local, historyRef);
            }
            else
            {
                // The first fetch populates the unborn branch. Import only its mapping.
                setup.FetchSvn(svn!.Remote.Name, FetchStart(svn));
                setup.Git("rev-parse", "--verify", svn.Ref);
                pendingFetches.Remove(svn);
            }
        }

        foreach (var remote in pendingFetches.GroupBy(branch => branch.Remote.Name))
        {
            setup.FetchSvn(remote.Key, remote.Min(FetchStart));
        }

        foreach (var (local, startRef) in pendingBranches)
        {
            setup.Git("branch", "--no-track", local, startRef);
        }
    }

    private static string? ResolveHistoryRef(Branch branch, Branch? existingBranch, Repository? existing, bool fromGit)
    {
        if (existingBranch != null)
        {
            string? previousUrl = existingBranch.Svn?.Url ?? existing?.Candidates.GetValueOrDefault(branch.Local);
            if (branch.Svn != null && previousUrl != branch.Svn.Url)
            {
                throw new ArgumentException(Message(
                    $"The history of {branch.Local} does not match the SVN branch. Create a new local branch from SVN.",
                    $"{branch.Local} 的历史与目标 SVN 分支不匹配，请从 SVN 新建分支。"));
            }

            return $"refs/heads/{branch.Local}";
        }

        if (branch.Git != null && (fromGit || branch.Svn == null))
        {
            return branch.Git.Ref;
        }

        // Import directly from SVN when there is no Git history to anchor the tracking ref.
        return null;
    }

    private static void RemoveMapping(Setup setup, Repository existing, string local, SvnBranch mapping)
    {
        if (existing.Branches.Any(branch => branch.Local != local && branch.Svn == mapping))
        {
            throw new ArgumentException(Message($"Another local branch still uses {mapping.Tracking}.",
                $"{mapping.Tracking} 还被其他本地分支使用。"));
        }

        setup.Git("config", "--fixed-value", "--unset-all", $"svn-remote.{mapping.Remote.Name}.fetch", mapping.Fetch);
    }

    private static void ConfigureUpstreams(Setup setup, List<Branch> branches, Repository? existing)
    {
        foreach (Branch branch in branches)
        {
            Branch? existingBranch = existing?.Branches.Find(candidate => candidate.Local == branch.Local);
            if (branch.Git == existingBranch?.Git)
            {
                continue;
            }

            if (branch.Git == null)
            {
                setup.Git("branch", "--unset-upstream", branch.Local);
            }
            else
            {
                setup.Git("branch", "--set-upstream-to=" + branch.Git.Ref, branch.Local);
            }
        }
    }

    // git-svn fetch paths must be below their remote URL. Keep existing remotes intact.
    private static void ResolveSiblingBranches(List<Branch> rows, Repository? existing)
    {
        Remote[] remotes = rows.Where(branch => branch.Svn?.Path.StartsWith("../", StringComparison.Ordinal) == true)
            .Select(branch => branch.Svn!.Remote)
            .Distinct()
            .ToArray();

        foreach (Remote remote in remotes)
        {
            var (root, project) = BranchScope(remote.Url.TrimEnd('/'));
            if (project == "")
            {
                continue;
            }

            string parentPrefix = string.Concat(Enumerable.Repeat("../", project.Split('/').Length));
            bool keepOriginalRemote = existing?.SvnRemotes.Contains(remote) == true;
            Remote parent = existing?.SvnRemotes.Find(candidate => candidate.Url == root)
                ?? new Remote(keepOriginalRemote ? remote.Name + "-branches" : remote.Name, root);
            for (int i = 0; i < rows.Count; i++)
            {
                Branch row = rows[i];
                if (row.Svn is not SvnBranch svn || svn.Remote != remote)
                {
                    continue;
                }

                bool isSibling = svn.Path.StartsWith(parentPrefix, StringComparison.Ordinal);
                if (!isSibling && keepOriginalRemote)
                {
                    continue;
                }

                string path = isSibling
                    ? svn.Path[parentPrefix.Length..]
                    : (project + "/" + svn.Path).TrimEnd('/');
                rows[i] = row with
                {
                    Svn = new SvnBranch(parent, path, svn.Tracking)
                };
            }
        }
    }

    // git-svn strips the remote URL prefix from unescaped SVN log paths.
    // A percent-encoded prefix prevents subdirectory fetches from matching any revision.
    private void ResolveUnicodeRoots(List<Branch> rows, Repository? existing)
    {
        Remote[] remotes = rows.Where(branch => branch.Svn is { Path.Length: > 0 })
            .Select(branch => branch.Svn!.Remote)
            .Distinct()
            .ToArray();

        foreach (Remote remote in remotes)
        {
            string url = SvnUrl(remote.Url).TrimEnd('/');
            if (url.All(char.IsAscii) || existing?.SvnRemotes.Contains(remote) == true)
            {
                continue;
            }

            string repositoryUrl = Svn(url, "info", "--show-item", "repos-root-url").Run();
            string root = SvnUrl(repositoryUrl).TrimEnd('/');
            if (!url.StartsWith(root + "/", StringComparison.Ordinal))
            {
                continue;
            }

            string prefix = url[(root.Length + 1)..];
            Remote parent = remote with
            {
                Url = root
            };
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Svn is not SvnBranch svn || svn.Remote != remote)
                {
                    continue;
                }

                string path = (prefix + "/" + svn.Path).TrimEnd('/');
                rows[i] = rows[i] with
                {
                    Svn = new SvnBranch(parent, path, svn.Tracking)
                };
            }
        }
    }

    private static void ConfigureRemotes(Setup setup, List<Branch> rows, Repository? existing)
    {
        List<Remote> gitRemotes = rows.Select(branch => branch.Git?.Remote).OfType<Remote>().Distinct().ToList();
        List<Remote> svnRemotes = rows.Select(branch => branch.Svn?.Remote).OfType<Remote>().Distinct().ToList();

        foreach (Remote remote in gitRemotes.Concat(svnRemotes))
        {
            if (!Regex.IsMatch(remote.Name, @"^[\w][\w.-]*$") || string.IsNullOrWhiteSpace(remote.Url))
            {
                throw new ArgumentException(Message($"Specify a valid remote name and URL for '{remote.Name}'.",
                    $"请填写有效的远端名和地址 {remote.Name}"));
            }

            if (Regex.IsMatch(remote.Url, @"^https?://[^/]*@", RegexOptions.IgnoreCase))
            {
                throw new ArgumentException(Message("Remove credentials from the URL and use a credential manager.",
                    "请移除 URL 中的登录信息，使用本机凭据管理器。"));
            }
        }

        foreach (Remote remote in gitRemotes)
        {
            Remote? existingRemote = existing?.GitRemotes.Find(candidate => candidate.Name == remote.Name);
            if (existingRemote == null)
            {
                setup.Git("remote", "add", remote.Name, remote.Url);
            }
            else if (existingRemote != remote)
            {
                setup.Git("remote", "set-url", remote.Name, remote.Url);
            }

            bool missingRef = existing != null && rows.Any(branch =>
                branch.Git?.Remote == remote && !existing.Refs.Contains(branch.Git.Ref));
            if (existingRemote != remote || missingRef)
            {
                setup.Git("fetch", remote.Name);
            }
        }

        foreach (Remote remote in svnRemotes)
        {
            Remote? existingRemote = existing?.SvnRemotes.Find(candidate => candidate.Name == remote.Name);
            if (existingRemote == null)
            {
                setup.Git("config", $"svn-remote.{remote.Name}.url", EncodedUrl(remote.Url));
            }
            else if (existingRemote != remote)
            {
                throw new ArgumentException(Message(
                    $"SVN remote {remote.Name} already has a different URL. Use another name.",
                    $"SVN 远端 {remote.Name} 已有其他地址，请使用新的远端名。"));
            }
        }

        IEnumerable<Remote> allGitRemotes = gitRemotes.Concat(existing?.GitRemotes ?? []);
        foreach (Branch branch in rows)
        {
            SvnBranch? svn = branch.Svn;
            if (svn == null || existing?.Mappings.Contains(svn) == true)
            {
                continue;
            }

            if (allGitRemotes.Any(remote => svn.Tracking.StartsWith(remote.Name + "/")))
            {
                throw new ArgumentException(Message($"SVN ref {svn.Tracking} conflicts with a Git remote.",
                    $"SVN 引用 {svn.Tracking} 与 Git 远端重名。"));
            }
        }
    }

    private void AddMapping(Setup setup, SvnBranch svn, string? historyRef, Repository? existing,
        Dictionary<Remote, string> repositoryIds, List<SvnBranch> mappings)
    {
        if (mappings.Any(mapping => mapping.Tracking == svn.Tracking || mapping.Url == svn.Url))
        {
            throw new ArgumentException(Message(
                $"The SVN branch or tracking ref is already mapped: {svn.Tracking}.",
                $"SVN 分支或引用已关联其他映射 {svn.Tracking}"));
        }

        ValidateRef(svn.Tracking);
        if (svn.Path.Contains(':') || svn.Path.StartsWith('/') || svn.Path.Split('/').Contains(".."))
        {
            throw new ArgumentException(Message("Use a relative SVN branch path.",
                "SVN 分支请填写相对路径。"));
        }

        if (existing?.Refs.Contains(svn.Ref) == true)
        {
            // Unlinking keeps the ref and its revision map, so it can be reused.
            if (HistoryUrl(existing.Directory, svn.Ref) != svn.Url)
            {
                throw new ArgumentException(Message($"Ref {svn.Tracking} already exists. Choose another name.",
                    $"{svn.Tracking} 引用已存在，请选择新名称。"));
            }
        }
        else if (historyRef != null)
        {
            // Anchor the tracking ref at the SVN commit, leaving later Git commits on the local branch.
            if (!repositoryIds.TryGetValue(svn.Remote, out string? uuid))
            {
                uuid = Svn(svn.Remote.Url, "info", "--show-item", "repos-uuid").Run();
                repositoryIds[svn.Remote] = uuid;
            }

            string escapedUrl = Regex.Replace(svn.Url, @"[\\.^$|?*+(){}\[\]]", @"\$0");
            string svnCommit = historyRef + "^{/git-svn-id: " + escapedUrl + "@[0-9]+ " + uuid + "}";
            setup.Git("update-ref", svn.Ref, svnCommit);
        }

        setup.Git("config", "--add", $"svn-remote.{svn.Remote.Name}.fetch", svn.Fetch);
        mappings.Add(svn);
    }

    private void ValidateRef(string name)
    {
        if (name.StartsWith('-') || name == "HEAD")
        {
            throw new ArgumentException(Message($"Invalid name: {name}.",
                $"无效名称 {name}"));
        }

        new Command(tools.Git, ["check-ref-format", "refs/heads/" + name]).Run();
    }
}
