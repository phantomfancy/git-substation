using System.Globalization;
using GitSubstation.Core;

CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
Environment.SetEnvironmentVariable("LANGUAGE", "en");
Environment.SetEnvironmentVariable("LC_ALL", OperatingSystem.IsMacOS() ? "en_US.UTF-8" : "C.UTF-8");

const string Help = """
gssn tools [--git-path FILE] [--svn-path FILE] [--git-svn-path FILE] [--format ps1|bat|sh]
gssn list-svn PROJECT_URL [--show-revision]
gssn list-git URL
gssn show DIR
gssn new DIR [--from-git] [options] --branch LOCAL SVN_BRANCH SVN_REF GIT_BRANCH ...
gssn edit DIR [options] --branch LOCAL SVN_BRANCH SVN_REF GIT_BRANCH ...
gssn edit DIR --svn URL --from-history
gssn rebuild DIR --to NEW_DIR [--only LOCAL ...] --export FILE

--svn URL  --svn-name NAME    SVN remote (default name: svn)
--git URL  --git-name NAME    Git remote (default name: origin)
--default LOCAL               Default branch (first row or current branch)
--export FILE                 Write a .ps1, .bat or .sh script without running it
--portable                    Look up tools on PATH in the exported script

list-svn returns relative branch paths in order of creation.
--show-revision prefixes each path with its creation revision and a tab.
Pass sibling paths such as ../team/Project to --branch with the same --svn URL.
Repeat --branch for multiple mappings. Use . for the SVN URL itself.
Use = for svn/LOCAL as the SVN ref or LOCAL as the Git branch.
Use - for an unlinked branch. In edit, - removes the corresponding link.
""";

int argumentIndex = 1;

try
{
    if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
    {
        Console.WriteLine(Help);
        return 0;
    }

    Tools tools = Tools.Load();
    string action = args[0];
    if (action == "tools")
    {
        ConfigureTools(tools);
        return 0;
    }

    var configurator = new GitSvnConfigurator(tools);
    string target = NextArgument();
    switch (action)
    {
        case "list-svn":
            ListSvnBranches(configurator, target);
            break;
        case "list-git":
            foreach (string name in configurator.ListGit(target))
            {
                Console.WriteLine(name);
            }
            break;
        case "show":
            ShowRepository(configurator.Open(target));
            break;
        case "new":
        case "edit":
        case "rebuild":
            ConfigureRepository(configurator, action, target);
            break;
        default:
            throw new ArgumentException(Help);
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

string NextArgument()
{
    if (argumentIndex >= args.Length)
    {
        throw new ArgumentException("Missing argument. See --help.");
    }

    return args[argumentIndex++];
}

void ConfigureTools(Tools tools)
{
    while (argumentIndex < args.Length)
    {
        string option = NextArgument();
        string value = NextArgument();
        tools = option switch
        {
            "--git-path" => tools with { Git = value },
            "--svn-path" => tools with { Svn = value },
            "--git-svn-path" => tools with { GitSvn = value == "-" ? "" : value },
            "--format" when value is "ps1" or "bat" or "sh" => tools with { ScriptFormat = value },
            _ => throw new ArgumentException(Help)
        };
    }

    Console.WriteLine(tools.Versions());
    if (args.Length > 1)
    {
        tools.Save();
    }

    Console.WriteLine(Tools.FileName);
}

void ListSvnBranches(GitSvnConfigurator configurator, string url)
{
    bool showRevision = args is [_, _, "--show-revision"];
    if (args.Length != 2 && !showRevision)
    {
        throw new ArgumentException(Help);
    }

    foreach (SvnBranchInfo branch in configurator.ListSvnBranches(url))
    {
        string revision = branch.Revision is long number ? $"r{number}" : "-";
        Console.WriteLine(showRevision ? $"{revision}\t{branch.Path}" : branch.Path);
    }
}

static void ShowRepository(Repository repository)
{
    Console.WriteLine("Local\tSVN\tSVN ref\tGit\tSVN candidate URL");
    foreach (Branch branch in repository.Branches)
    {
        string marker = repository.Current == branch.Local ? "*" : "";
        string upstream = branch.Git == null ? "-" : $"{branch.Git.Remote.Name}/{branch.Git.Name}";
        string? candidate = repository.Candidates.GetValueOrDefault(branch.Local);
        Console.WriteLine($"{marker}{branch.Local}\t{branch.Svn?.Url}\t{branch.Svn?.Tracking}\t{upstream}\t{candidate}");
    }

    foreach (SvnBranch mapping in repository.Mappings)
    {
        if (!repository.Branches.Any(branch => branch.Svn == mapping))
        {
            Console.WriteLine($"-\t{mapping.Url}\t{mapping.Tracking}");
        }
    }
}

static Remote ResolveRemote(List<Remote>? remotes, string? name, string? url, string defaultName)
{
    Remote? existing = name == null ? remotes?.FirstOrDefault() : remotes?.Find(remote => remote.Name == name);
    return new Remote(name ?? existing?.Name ?? defaultName, url ?? existing?.Url ?? "");
}

void ConfigureRepository(GitSvnConfigurator configurator, string action, string target)
{
    Repository? repository = action == "new" ? null : configurator.Open(target);
    string? svnUrl = null;
    string? gitUrl = null;
    string? svnName = null;
    string? gitName = null;
    string? exportPath = null;
    string? primary = null;
    string? destination = null;
    bool fromGit = false;
    bool fromHistory = false;
    bool portable = false;
    var selectedNames = new List<string>();
    var branchArguments = new List<(string Local, string Path, string Tracking, string Git)>();

    while (argumentIndex < args.Length)
    {
        string option = NextArgument();
        switch (option)
        {
            case "--svn":
                svnUrl = GitSvnConfigurator.SvnUrl(NextArgument());
                break;
            case "--git":
                gitUrl = NextArgument();
                break;
            case "--svn-name":
                svnName = NextArgument();
                break;
            case "--git-name":
                gitName = NextArgument();
                break;
            case "--from-git":
                fromGit = true;
                break;
            case "--from-history":
                fromHistory = true;
                break;
            case "--default":
                primary = NextArgument();
                break;
            case "--branch":
                branchArguments.Add((NextArgument(), NextArgument(), NextArgument(), NextArgument()));
                break;
            case "--export":
                exportPath = NextArgument();
                break;
            case "--portable":
                portable = true;
                break;
            case "--to":
                destination = NextArgument();
                break;
            case "--only":
                selectedNames.Add(NextArgument());
                break;
            default:
                throw new ArgumentException($"Unknown option: {option}");
        }
    }

    var branches = new List<Branch>();
    if (action == "rebuild")
    {
        if (destination == null || exportPath == null)
        {
            throw new ArgumentException("rebuild requires --to and --export.");
        }

        target = destination;
        branches.AddRange(repository!.Branches.Where(branch => selectedNames.Count == 0 || selectedNames.Contains(branch.Local)));
        if (selectedNames.Except(branches.Select(branch => branch.Local)).Any())
        {
            throw new ArgumentException("A selected branch does not exist.");
        }

        fromGit = true;
    }
    else
    {
        Remote svn = ResolveRemote(repository?.SvnRemotes, svnName, svnUrl, "svn");
        Remote git = ResolveRemote(repository?.GitRemotes, gitName, gitUrl, "origin");
        if (fromHistory)
        {
            if (repository == null || branchArguments.Count > 0)
            {
                throw new ArgumentException("Use edit DIR --svn URL --from-history without --branch.");
            }

            branches.AddRange(repository.FromHistory(svn));
            if (branches.Count == 0)
            {
                throw new ArgumentException("No SVN history matches this URL.");
            }
        }

        foreach (var (local, path, tracking, upstream) in branchArguments)
        {
            SvnBranch? svnBranch = null;
            if (path != "-")
            {
                string svnPath = path == "." ? "" : path;
                string trackingRef = tracking == "=" ? "svn/" + local : tracking;
                svnBranch = new SvnBranch(svn, svnPath, trackingRef);
            }

            GitBranch? gitBranch = null;
            if (upstream != "-")
            {
                string branchName = upstream == "=" ? local : upstream;
                gitBranch = new GitBranch(git, branchName);
            }

            branches.Add(new Branch(local, svnBranch, gitBranch));
        }
    }

    if (primary == null)
    {
        bool keepCurrent = repository != null &&
            (action == "edit" || branches.Any(branch => branch.Local == repository.Current));
        primary = keepCurrent ? repository!.Current : branches.FirstOrDefault()?.Local ?? "";
    }

    Repository? existing = action == "edit" ? repository : null;
    Setup setup = configurator.Configure(target, branches, primary, fromGit, existing);
    if (exportPath != null)
    {
        string format = Path.GetExtension(exportPath).TrimStart('.').ToLowerInvariant();
        string script = setup.Script(format, portable ? new Tools() : null);
        Console.Write(script);
        Setup.Save(exportPath, script, format);
    }
    else
    {
        setup.Execute(Console.WriteLine);
        Console.WriteLine("Configuration complete.");
    }
}
