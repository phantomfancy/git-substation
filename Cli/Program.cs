using GitSubstation.Core;

const string help = """
gssn tools [--git-path FILE] [--svn-path FILE] [--git-svn-path FILE] [--format ps1|bat|sh]
gssn list-svn URL
gssn list-git URL
gssn show DIR
gssn new DIR [--from-git] [选项] --branch LOCAL SVN目录 SVN引用 Git分支 ...
gssn edit DIR [选项] --branch LOCAL SVN目录 SVN引用 Git分支 ...
gssn edit DIR --svn URL --from-history
gssn rebuild DIR --to 新目录 [--only LOCAL ...] --export FILE

--svn URL  --svn-name svn      SVN 远端
--git URL  --git-name origin   Git 远端
--default LOCAL                默认分支，默认使用首行或当前分支
--export FILE                  只导出 .ps1、.bat 或 .sh，--portable 使用 PATH
--branch 可重复。SVN 目录 . 表示根，引用填 = 自动生成 svn/LOCAL。
Git 分支填 = 沿用本地名称。用 - 表示不关联，edit 中用 - 解除关联。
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
    string Next() => i < args.Length ? args[i++] : throw new ArgumentException("缺少参数，请查看 --help。");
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
    if (action is "list-svn" or "list-git")
    {
        foreach (var name in action == "list-svn" ? core.ListSvn(target) : core.ListGit(target))
            Console.WriteLine(name);
        return 0;
    }
    if (action is not ("show" or "new" or "edit" or "rebuild")) throw new ArgumentException(help);
    var repo = action == "new" ? null : core.Open(target);
    if (action == "show")
    {
        Console.WriteLine("Local\tSVN\tSVN 引用\tGit\t候选 SVN 地址");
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
            default: throw new ArgumentException($"未知选项 {args[i - 1]}");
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
        if (to == null || export == null) throw new ArgumentException("重建需指定 --to 和 --export。");
        target = to;
        rows.AddRange(repo!.Branches.Where(b => selected.Count == 0 || selected.Contains(b.Local)));
        if (selected.Except(rows.Select(b => b.Local)).Any()) throw new ArgumentException("所选分支不存在。");
        fromGit = true;
    }
    else
    {
        var svn = Remote(repo?.SvnRemotes, svnName, svnUrl, "svn");
        var git = Remote(repo?.GitRemotes, gitName, gitUrl, "origin");
        if (history)
        {
            if (repo == null || input.Count > 0) throw new ArgumentException("请单独使用 edit DIR --svn URL --from-history。");
            rows.AddRange(repo.FromHistory(svn));
            if (rows.Count == 0) throw new ArgumentException("未找到匹配此地址的 SVN 历史。");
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
        Console.WriteLine("配置完成。");
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
