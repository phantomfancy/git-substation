using System.Globalization;
using GitSubstation.Cli;
using GitSubstation.Core;

CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
Environment.SetEnvironmentVariable("LANGUAGE", "en");
Environment.SetEnvironmentVariable("LC_ALL", OperatingSystem.IsMacOS() ? "en_US.UTF-8" : "C.UTF-8");

const string Help = """
gssn tools [--git-path FILE] [--svn-path FILE] [--git-svn-path FILE] [--format ps1|bat|sh]
gssn list-svn PROJECT_URL [--show-revision] [--json]
gssn list-git URL [--json]
gssn show DIR [--json]
gssn new DIR [--from-git] [options] --branch LOCAL SVN_BRANCH SVN_REF GIT_BRANCH ...
gssn edit DIR [options] --branch LOCAL SVN_BRANCH SVN_REF GIT_BRANCH ...
gssn edit DIR --svn URL --from-history
gssn rebuild DIR --to NEW_DIR [--only LOCAL ...] [--default LOCAL] --export FILE [--portable]

--svn URL  --svn-name NAME    SVN remote (default name: svn)
--git URL  --git-name NAME    Git remote (default name: origin)
--default LOCAL               Default branch (first row or current branch)
--export FILE                 Write a .ps1, .bat or .sh script without running it
--portable                    Look up tools on PATH in the exported script
--json                        Write one JSON value to stdout (queries only)
""";

int argumentIndex = 1;

try
{
    if (args.Length == 0 || args[0] is "help" or "--help" or "-h" || args is [_, "--help" or "-h"])
    {
        Console.WriteLine(Help);
        return 0;
    }

    Tools tools = Tools.Load();
    string action = args[0];
    var configurator = new GitSvnConfigurator(tools);
    switch (action)
    {
        case "tools":
            ConfigureTools(tools);
            break;
        case "list-svn":
        case "list-git":
        case "show":
            Query(configurator, action);
            break;
        case "new":
            ConfigureRepository(configurator, NextArgument("DIR"));
            break;
        case "edit":
            string directory = NextArgument("DIR");
            ConfigureRepository(configurator, directory, configurator.Open(directory));
            break;
        case "rebuild":
            Rebuild(configurator, configurator.Open(NextArgument("DIR")));
            break;
        default:
            throw new ArgumentException($"Unknown command: {action}. See gssn --help.");
    }

    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}

string NextArgument(string expected = "argument")
{
    if (argumentIndex >= args.Length)
    {
        throw new ArgumentException($"Missing {expected} for {args[0]}. See gssn {args[0]} --help.");
    }

    return args[argumentIndex++];
}

void ConfigureTools(Tools tools)
{
    while (argumentIndex < args.Length)
    {
        string option = NextArgument();
        string value = NextArgument($"value for {option}");
        tools = option switch
        {
            "--git-path" => tools with { Git = value },
            "--svn-path" => tools with { Svn = value },
            "--git-svn-path" => tools with { GitSvn = value == "-" ? "" : value },
            "--format" when value is "ps1" or "bat" or "sh" => tools with { ScriptFormat = value },
            "--format" => throw new ArgumentException("Invalid format. Choose ps1, bat or sh."),
            _ => throw new ArgumentException($"Unknown tools option: {option}. See gssn tools --help.")
        };
    }

    Console.WriteLine(tools.Versions());
    if (args.Length > 1)
    {
        tools.Save();
    }

    Console.WriteLine(Tools.FileName);
}

void Query(GitSvnConfigurator configurator, string action)
{
    // 只在查询命令中解析输出选项，不改变 --branch 的位置参数或导出脚本的内容。
    string? target = null;
    bool json = false;
    bool showRevision = false;
    while (argumentIndex < args.Length)
    {
        string arg = NextArgument();
        if (arg == "--json")
        {
            json = true;
        }
        else if (arg == "--show-revision" && action == "list-svn")
        {
            showRevision = true;
        }
        else if (arg.StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"Unknown {action} option: {arg}. See gssn {action} --help.");
        }
        else if (target == null)
        {
            target = arg;
        }
        else
        {
            throw new ArgumentException($"Unexpected argument for {action}. See gssn {action} --help.");
        }
    }

    if (string.IsNullOrWhiteSpace(target))
    {
        string required = action == "show" ? "repository directory" : "URL";
        throw new ArgumentException($"Missing {required} for {action}. See gssn {action} --help.");
    }

    // 先完成查询再写 stdout，失败时不留下半截 JSON。
    if (action == "list-svn")
    {
        SvnBranchInfo[] branches = configurator.ListSvnBranches(target);
        if (json)
        {
            JsonOutput.WriteSvnBranches(branches);
            return;
        }

        foreach (SvnBranchInfo branch in branches)
        {
            string revision = branch.Revision is long number ? $"r{number}" : "-";
            Console.WriteLine(showRevision ? $"{revision}\t{branch.Path}" : branch.Path);
        }
    }
    else if (action == "list-git")
    {
        string[] names = configurator.ListGit(target);
        if (json)
        {
            JsonOutput.WriteGitBranches(names);
            return;
        }

        foreach (string name in names)
        {
            Console.WriteLine(name);
        }
    }
    else
    {
        Repository repository = configurator.Open(target);
        if (json)
        {
            JsonOutput.WriteRepository(repository);
            return;
        }

        ShowRepository(repository);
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

void ConfigureRepository(GitSvnConfigurator configurator, string target, Repository? repository = null)
{
    string? svnUrl = null;
    string? gitUrl = null;
    string? svnName = null;
    string? gitName = null;
    string? exportPath = null;
    string? primary = null;
    bool fromGit = false;
    bool fromHistory = false;
    bool portable = false;
    var branchArguments = new List<(string Local, string Path, string Tracking, string Git)>();

    while (argumentIndex < args.Length)
    {
        string option = NextArgument();
        switch (option)
        {
            case "--svn":
                svnUrl = GitSvnConfigurator.SvnUrl(NextArgument("--svn URL"));
                break;
            case "--git":
                gitUrl = NextArgument("--git URL");
                break;
            case "--svn-name":
                svnName = NextArgument("--svn-name NAME");
                break;
            case "--git-name":
                gitName = NextArgument("--git-name NAME");
                break;
            case "--from-git":
                fromGit = true;
                break;
            case "--from-history":
                fromHistory = true;
                break;
            case "--default":
                primary = NextArgument("--default LOCAL");
                break;
            case "--branch":
                string localName = NextArgument("LOCAL in --branch");
                string svnPath = NextArgument("SVN_BRANCH in --branch");
                string svnRef = NextArgument("SVN_REF in --branch");
                string gitBranchName = NextArgument("GIT_BRANCH in --branch");
                branchArguments.Add((localName, svnPath, svnRef, gitBranchName));
                break;
            case "--export":
                exportPath = NextArgument("--export FILE");
                break;
            case "--portable":
                portable = true;
                break;
            default:
                throw new ArgumentException($"Unknown option: {option}");
        }
    }

    var branches = new List<Branch>();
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
            // “=” 明确要求以本地分支命名，不能按 SVN 路径推导。
            string trackingRef = tracking == "=" ? SvnBranch.TrackingFor(local) : tracking;
            svnBranch = SvnBranch.FromPath(svn, path, trackingRef);
        }

        GitBranch? gitBranch = null;
        if (upstream != "-")
        {
            string branchName = upstream == "=" ? local : upstream;
            gitBranch = new GitBranch(git, branchName);
        }

        branches.Add(new Branch(local, svnBranch, gitBranch));
    }

    Setup setup = configurator.Configure(target, branches, primary, fromGit, repository);
    if (exportPath != null)
    {
        Export(setup, exportPath, portable);
        return;
    }

    setup.Execute(Console.WriteLine);
    Console.WriteLine("Configuration complete.");
}

void Rebuild(GitSvnConfigurator configurator, Repository repository)
{
    string? destination = null;
    string? exportPath = null;
    string? primary = null;
    bool portable = false;
    var selected = new HashSet<string>();

    while (argumentIndex < args.Length)
    {
        string option = NextArgument();
        switch (option)
        {
            case "--to":
                destination = NextArgument("--to NEW_DIR");
                break;
            case "--only":
                selected.Add(NextArgument("--only LOCAL"));
                break;
            case "--default":
                primary = NextArgument("--default LOCAL");
                break;
            case "--export":
                exportPath = NextArgument("--export FILE");
                break;
            case "--portable":
                portable = true;
                break;
            default:
                throw new ArgumentException($"Unknown option: {option}");
        }
    }

    if (destination == null || exportPath == null)
    {
        throw new ArgumentException("rebuild requires --to and --export.");
    }

    List<Branch> branches = repository.Branches;
    if (selected.Count > 0)
    {
        branches = branches.FindAll(branch => selected.Contains(branch.Local));
        if (branches.Count != selected.Count)
        {
            throw new ArgumentException("A selected branch does not exist.");
        }
    }

    // --only 是对原仓库的筛选条件，--default 是用户明确指定的目标分支。
    Setup setup = configurator.Rebuild(destination, branches, repository.Current, primary);
    Export(setup, exportPath, portable);
}

static void Export(Setup setup, string path, bool portable)
{
    string format = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    string script = setup.Script(format, portable ? new Tools() : null);
    Console.Write(script);
    Setup.Save(path, script, format);
}
