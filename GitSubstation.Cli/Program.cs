using System.Globalization;
using GitSubstation.Core;

CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
Environment.SetEnvironmentVariable("LANGUAGE", "en");
Environment.SetEnvironmentVariable("LC_ALL", "C.UTF-8");

const string help = """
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

try
{
    if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
    {
        Console.WriteLine(help);
        return 0;
    }
    var tools = Tools.Load();
    var core = new GitSvnConfigurator(tools);
    var action = args[0];
    int i = 1;
    string Next() => i < args.Length ? args[i++] : throw new ArgumentException("Missing argument. See --help.");
    if (action == "tools")
    {
        while (i < args.Length)
        {
            var option = Next();
            var value = Next();
            tools = option switch
            {
                "--git-path" => tools with { Git = value },
                "--svn-path" => tools with { Svn = value },
                "--git-svn-path" => tools with { GitSvn = value == "-" ? "" : value },
                "--format" when value is "ps1" or "bat" or "sh" => tools with { ScriptFormat = value },
                _ => throw new ArgumentException(help)
            };
        }
        Console.WriteLine(tools.Versions());
        if (args.Length > 1) tools.Save();
        Console.WriteLine(Tools.FileName);
        return 0;
    }
    var target = Next();
    if (action == "list-svn")
    {
        var showRevision = args is [_, _, "--show-revision"];
        if (args.Length != 2 && !showRevision) throw new ArgumentException(help);
        foreach (var branch in core.ListSvnBranches(target))
        {
            var revision = branch.Revision is long rev ? $"r{rev}" : "-";
            Console.WriteLine(showRevision ? $"{revision}\t{branch.Path}" : branch.Path);
        }
        return 0;
    }
    if (action == "list-git")
    {
        foreach (var name in core.ListGit(target)) Console.WriteLine(name);
        return 0;
    }
    if (action is not ("show" or "new" or "edit" or "rebuild")) throw new ArgumentException(help);
    var repo = action == "new" ? null : core.Open(target);
    if (action == "show")
    {
        Console.WriteLine("Local\tSVN\tSVN ref\tGit\tSVN candidate URL");
        foreach (var b in repo!.Branches)
        {
            var upstream = b.Git == null ? "-" : $"{b.Git.Remote.Name}/{b.Git.Name}";
            Console.WriteLine($"{(repo.Current == b.Local ? "*" : "")}{b.Local}\t{b.Svn?.Url}\t{b.Svn?.Tracking}\t{upstream}\t{repo.Candidates.GetValueOrDefault(b.Local)}");
        }
        foreach (var m in repo.Mappings.Where(m => !repo.Branches.Any(b => b.Svn == m)))
            Console.WriteLine($"-\t{m.Url}\t{m.Tracking}");
        return 0;
    }

    string? svnUrl = null, gitUrl = null, svnName = null, gitName = null, export = null, primary = null, to = null;
    var fromGit = false;
    var history = false;
    var portable = false;
    var selected = new List<string>();
    var input = new List<(string Local, string Path, string Tracking, string Git)>();
    while (i < args.Length)
    {
        switch (Next())
        {
            case "--svn": svnUrl = GitSvnConfigurator.SvnUrl(Next()); break;
            case "--git": gitUrl = Next(); break;
            case "--svn-name": svnName = Next(); break;
            case "--git-name": gitName = Next(); break;
            case "--from-git": fromGit = true; break;
            case "--from-history": history = true; break;
            case "--default": primary = Next(); break;
            case "--branch": input.Add((Next(), Next(), Next(), Next())); break;
            case "--export": export = Next(); break;
            case "--portable": portable = true; break;
            case "--to": to = Next(); break;
            case "--only": selected.Add(Next()); break;
            default: throw new ArgumentException($"Unknown option: {args[i - 1]}");
        }
    }

    Remote Remote(List<Remote>? known, string? name, string? url, string fallback)
    {
        var prior = name == null ? known?.FirstOrDefault() : known?.Find(r => r.Name == name);
        return new(name ?? prior?.Name ?? fallback, url ?? prior?.Url ?? "");
    }
    var rows = new List<Branch>();
    if (action == "rebuild")
    {
        if (to == null || export == null) throw new ArgumentException("rebuild requires --to and --export.");
        target = to;
        rows.AddRange(repo!.Branches.Where(b => selected.Count == 0 || selected.Contains(b.Local)));
        if (selected.Except(rows.Select(b => b.Local)).Any()) throw new ArgumentException("A selected branch does not exist.");
        fromGit = true;
    }
    else
    {
        var svn = Remote(repo?.SvnRemotes, svnName, svnUrl, "svn");
        var git = Remote(repo?.GitRemotes, gitName, gitUrl, "origin");
        if (history)
        {
            if (repo == null || input.Count > 0) throw new ArgumentException("Use edit DIR --svn URL --from-history without --branch.");
            rows.AddRange(repo.FromHistory(svn));
            if (rows.Count == 0) throw new ArgumentException("No SVN history matches this URL.");
        }
        foreach (var (local, path, tracking, upstream) in input)
        {
            var link = path == "-" ? null : new SvnBranch(svn, path == "." ? "" : path,
                tracking == "=" ? "svn/" + local : tracking);
            rows.Add(new(local, link, upstream == "-" ? null : new(git, upstream == "=" ? local : upstream)));
        }
    }
    primary ??= action == "edit" || rows.Any(b => b.Local == repo?.Current)
        ? repo!.Current : rows.FirstOrDefault()?.Local ?? "";
    var setup = core.Configure(target, rows, primary, fromGit, action == "edit" ? repo : null);
    if (export != null)
    {
        var format = Path.GetExtension(export).TrimStart('.').ToLowerInvariant();
        var script = setup.Script(format, portable ? new Tools() : null);
        Console.Write(script);
        Setup.Save(export, script, format);
    }
    else
    {
        setup.Execute(Console.WriteLine);
        Console.WriteLine("Configuration complete.");
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
