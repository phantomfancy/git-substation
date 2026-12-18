using System.Diagnostics;
using System.Text;
using Tomlyn;
using Tomlyn.Serialization;

namespace GitSubstation.Core;

[TomlSerializable(typeof(Tools))]
internal partial class SettingsContext : TomlSerializerContext
{
}

public sealed record Tools
{
    public string Git { get; init; } = "git";
    public string Svn { get; init; } = "svn";
    public string GitSvn { get; init; } = "";
    public string ScriptFormat { get; init; } = OperatingSystem.IsWindows() ? "ps1" : "sh";
    public string Language { get; init; } = "zh";

    public static string FileName => Path.Combine(AppContext.BaseDirectory, "settings.toml");

    public static Tools Load()
    {
        if (File.Exists(FileName))
        {
            return TomlSerializer.Deserialize(File.ReadAllText(FileName), SettingsContext.Default.Tools) ?? new();
        }

        var defaults = new Tools();
        defaults.Save();
        return defaults;
    }

    public void Save() => File.WriteAllText(FileName, TomlSerializer.Serialize(this, SettingsContext.Default.Tools));

    /// <summary>空路径使用系统命令，未指定 git-svn 时由 Git 调用 svn 子命令。</summary>
    public Tools WithPaths(string git, string svn, string gitSvn) => this with
    {
        Git = string.IsNullOrWhiteSpace(git) ? "git" : git.Trim(),
        Svn = string.IsNullOrWhiteSpace(svn) ? "svn" : svn.Trim(),
        GitSvn = gitSvn.Trim()
    };

    /// <summary>随程序携带的工具记录相对路径，程序目录外的工具保持绝对路径。</summary>
    public static string PortablePath(string file)
    {
        string relative = Path.GetRelativePath(AppContext.BaseDirectory, file);
        if (Path.IsPathRooted(relative) || relative.StartsWith(".." + Path.DirectorySeparatorChar))
        {
            return file;
        }
        return "." + Path.DirectorySeparatorChar + relative;
    }

    // Leave bare executable names on PATH. Relative paths travel with the application.
    internal static string ExecutablePath(string path) =>
        Path.GetFileName(path) == path ? path : Path.GetFullPath(path, AppContext.BaseDirectory);

    internal Command GitCommand(params string[] args)
    {
        if (args[0] != "svn" || GitSvn == "")
        {
            return new Command(Git, args);
        }

        // Git for Windows matches a forward-slash exec path to locate its Perl libraries.
        string path = ExecutablePath(GitSvn);
        if (Path.GetFileName(path) == "git-svn" && Path.IsPathFullyQualified(path))
        {
            string execPath = Path.GetDirectoryName(path)!.Replace(Path.DirectorySeparatorChar, '/');
            return new Command(Git, ["--exec-path=" + execPath, .. args]);
        }

        return new Command(GitSvn, args[1..]);
    }

    public string Versions()
    {
        static string Describe(Command command, string? path = null)
        {
            try
            {
                string version = command.Run().Split('\n')[0];
                return $"{path ?? Resolve(command.File)}   {version}";
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        Command gitSvn = GitCommand("svn", "--version");
        string path = ExecutablePath(GitSvn);
        if (path == "")
        {
            try
            {
                path = Path.Combine(new Command(Git, ["--exec-path"]).Run(), "git-svn");
            }
            catch
            {
                path = "git svn";
            }
        }

        string gitVersion = Describe(new Command(Git, ["--version"]));
        string svnVersion = Describe(new Command(Svn, ["--version", "--quiet"]));
        string gitSvnVersion = Describe(gitSvn, path);
        return $"{gitVersion}\n{svnVersion}\n{gitSvnVersion}";
    }

    private static string Resolve(string name)
    {
        if (Path.IsPathFullyQualified(name))
        {
            return name;
        }

        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            string path = Path.Combine(dir, name);
            if (File.Exists(path))
            {
                return path;
            }

            if (OperatingSystem.IsWindows() && File.Exists(path + ".exe"))
            {
                return path + ".exe";
            }
        }

        return name;
    }
}

internal record Command(string Program, string[] Args, Encoding? ErrorEncoding = null)
{
    public string File { get; } = Tools.ExecutablePath(Program);

    public string Run(string? directory = null, Action<TextReader>? readOutput = null)
    {
        var info = new ProcessStartInfo(File)
        {
            WorkingDirectory = directory ?? Environment.CurrentDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = ErrorEncoding ?? Encoding.UTF8
        };
        foreach (string arg in Args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = new Process { StartInfo = info };
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(string.Format(Errors.ProcessStartFailed, File, info.WorkingDirectory, ex.NativeErrorCode), ex);
        }

        // Drain stderr while svn log streams its XML to the reader.
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        if (readOutput != null && process.StandardOutput.Peek() >= 0)
        {
            readOutput(process.StandardOutput);
        }

        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        string message = standardError.GetAwaiter().GetResult().Trim();
        if (process.ExitCode != 0)
        {
            string failure = $"{Path.GetFileName(File)} {Args[0]} ({process.ExitCode})\n{message}\n{output}";
            throw new InvalidOperationException(failure.Trim());
        }

        return output.TrimEnd('\r', '\n');
    }
}
