using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public sealed partial class GitSvnConfigurator
{
    /// <summary>
    /// 生成配置命令。省略默认分支时，新仓库使用第一条映射，已有仓库保留当前分支。
    /// 编辑可以只传入需要修改的分支，不影响其他映射。
    /// </summary>
    public Setup Configure(string directory, IEnumerable<Branch> rows, string? primary = null,
        bool fromGit = false, Repository? existing = null)
    {
        // 首次 SVN fetch 会填充当前分支。默认分支排在首位，其余映射保持输入顺序。
        primary ??= existing?.Current;
        List<Branch> branches = rows.OrderByDescending(branch => branch.Local == primary).ToList();
        primary ??= branches.FirstOrDefault()?.Local ?? "";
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

    /// <summary>
    /// 在新目录重建选中的分支，优先沿用 Git 历史。原默认分支未选中时使用第一条映射。
    /// 显式指定的 primary 必须在所选分支中，拼写错误时不能静默回退。
    /// </summary>
    public Setup Rebuild(string destination, IReadOnlyList<Branch> selected, string current, string? primary = null)
    {
        if (primary == null && selected.Any(branch => branch.Local == current))
        {
            primary = current;
        }

        return Configure(destination, selected, primary, fromGit: true);
    }

    private static void ValidateSelection(string directory, List<Branch> branches, string primary, Repository? existing)
    {
        if (string.IsNullOrWhiteSpace(directory) || branches.Count == 0)
        {
            throw new ArgumentException(Errors.MissingDestination);
        }

        if (branches.DistinctBy(branch => branch.Local).Count() != branches.Count)
        {
            throw new ArgumentException(Errors.DuplicateBranch);
        }

        bool primarySelected = branches.Any(branch => branch.Local == primary);
        bool primaryExists = existing != null && (existing.Current == primary ||
            existing.Branches.Any(branch => branch.Local == primary));
        if (!primarySelected && !primaryExists)
        {
            throw new ArgumentException(Errors.MissingPrimary);
        }
    }

    private void ConfigureBranches(Setup setup, List<Branch> branches, string primary, bool fromGit, Repository? existing)
    {
        List<SvnBranch> mappings = existing?.Mappings.ToList() ?? [];
        var repositoryIds = new Dictionary<Remote, string>();
        var pendingFetches = new List<SvnBranch>();
        var pendingBranches = new List<(string Local, string StartRef)>();

        // Configure the primary branch first. The first SVN fetch sets the unborn HEAD.
        foreach (Branch branch in branches)
        {
            string local = branch.Local;
            SvnBranch? svn = branch.Svn;
            GitBranch? git = branch.Git;
            Branch? previous = existing?.Branches.Find(candidate => candidate.Local == local);
            if (existing != null && previous == branch && (svn == null || existing.Refs.Contains(svn.Ref)))
            {
                continue;
            }

            ValidateRef(local);
            if (git != null)
            {
                ValidateRef(git.Name);
            }

            // An existing local branch keeps its own history. A new branch can start
            // from a Git mirror, or import its history directly from SVN.
            string? historyRef = null;
            if (existing != null && previous != null)
            {
                string? previousUrl = previous.Svn?.Url ?? existing.Candidates.GetValueOrDefault(local);
                if (svn != null && previousUrl != svn.Url)
                {
                    throw new ArgumentException(string.Format(Errors.HistoryMismatch, local));
                }

                if (previous.Svn != null && previous.Svn != svn)
                {
                    RemoveMapping(setup, existing, local, previous.Svn);
                    mappings.Remove(previous.Svn);
                }

                historyRef = $"refs/heads/{local}";
            }
            else if (git != null && (fromGit || svn == null))
            {
                historyRef = git.Ref;
            }

            if (svn != null)
            {
                bool newMapping = !mappings.Contains(svn);
                if (newMapping)
                {
                    AddMapping(setup, svn, historyRef, existing, repositoryIds, mappings);
                }

                if (existing == null && local == primary && historyRef == null)
                {
                    // Fetch before adding any other mappings on this remote.
                    setup.FetchSvn(svn.Remote.Name, fromGit ? null : FirstRevision(svn.Url));
                    setup.Git("rev-parse", "--verify", svn.Ref);
                    continue;
                }

                if (newMapping || (existing != null && !existing.Refs.Contains(svn.Ref)))
                {
                    pendingFetches.Add(svn);
                }
            }

            if (previous != null)
            {
                continue;
            }

            string? startRef = historyRef ?? svn?.Ref;
            if (startRef == null)
            {
                throw new ArgumentException(string.Format(Errors.MissingSource, local));
            }

            if (existing == null && local == primary)
            {
                setup.Git("switch", "--no-track", "-c", local, startRef);
            }
            else
            {
                pendingBranches.Add((local, startRef));
            }
        }

        // A single fetch per remote supplies all remaining local branches.
        foreach (var remote in pendingFetches.GroupBy(branch => branch.Remote.Name))
        {
            long? firstRevision = null;
            if (existing == null && !fromGit)
            {
                firstRevision = remote.Min(branch => FirstRevision(branch.Url));
            }

            setup.FetchSvn(remote.Key, firstRevision);
        }

        foreach (var (local, startRef) in pendingBranches)
        {
            setup.Git("branch", "--no-track", local, startRef);
        }
    }

    private static void RemoveMapping(Setup setup, Repository existing, string local, SvnBranch mapping)
    {
        if (existing.Branches.Any(branch => branch.Local != local && branch.Svn == mapping))
        {
            throw new ArgumentException(string.Format(Errors.MappingInUse, mapping.Tracking));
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
        Remote[] remotes = rows.Select(branch => branch.Svn).OfType<SvnBranch>()
            .Where(svn => svn.Path.StartsWith("../", StringComparison.Ordinal))
            .Select(svn => svn.Remote)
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
        Remote[] remotes = rows.Select(branch => branch.Svn).OfType<SvnBranch>()
            .Where(svn => svn.Path.Length > 0)
            .Select(svn => svn.Remote)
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
                throw new ArgumentException(string.Format(Errors.InvalidRemote, remote.Name));
            }

            if (Regex.IsMatch(remote.Url, @"^https?://[^/]*@", RegexOptions.IgnoreCase))
            {
                throw new ArgumentException(Errors.UrlCredentials);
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
                throw new ArgumentException(string.Format(Errors.RemoteUrlMismatch, remote.Name));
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
                throw new ArgumentException(string.Format(Errors.GitRefConflict, svn.Tracking));
            }
        }
    }

    private void AddMapping(Setup setup, SvnBranch svn, string? historyRef, Repository? existing,
        Dictionary<Remote, string> repositoryIds, List<SvnBranch> mappings)
    {
        if (mappings.Any(mapping => mapping.Tracking == svn.Tracking || mapping.Url == svn.Url))
        {
            throw new ArgumentException(string.Format(Errors.DuplicateMapping, svn.Tracking));
        }

        ValidateRef(svn.Tracking);
        if (svn.Path.Contains(':') || svn.Path.StartsWith('/') || svn.Path.Split('/').Contains(".."))
        {
            throw new ArgumentException(Errors.RelativePathRequired);
        }

        if (existing?.Refs.Contains(svn.Ref) == true)
        {
            // Unlinking keeps the ref and its revision map, so it can be reused.
            if (HistoryUrl(existing.Directory, svn.Ref) != svn.Url)
            {
                throw new ArgumentException(string.Format(Errors.RefExists, svn.Tracking));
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
            throw new ArgumentException(string.Format(Errors.InvalidName, name));
        }

        new Command(tools.Git, ["check-ref-format", "refs/heads/" + name]).Run();
    }
}
