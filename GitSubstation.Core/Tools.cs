using System.Diagnostics;
using System.Text;
using Tomlyn;
using Tomlyn.Serialization;

namespace GitSubstation.Core;

[TomlSerializable(typeof(Tools))]
internal partial class SettingsContext : TomlSerializerContext { }

public sealed record Tools
{
    public string Git { get; init; } = "git";
    public string Svn { get; init; } = "svn";
    public string GitSvn { get; init; } = "";
    public string ScriptFormat { get; init; } = OperatingSystem.IsWindows() ? "ps1" : "sh";

    public static string FileName => Path.Combine(AppContext.BaseDirectory, "settings.toml");

    public static Tools Load()
    {
        if (File.Exists(FileName))
            return TomlSerializer.Deserialize(File.ReadAllText(FileName), SettingsContext.Default.Tools) ?? new();

        var defaults = new Tools();
        defaults.Save();
        return defaults;
    }

    public void Save() => File.WriteAllText(FileName, TomlSerializer.Serialize(this, SettingsContext.Default.Tools));

    // Leave bare executable names on PATH. Relative paths travel with the application.
    internal static string ExecutablePath(string path) =>
        Path.GetFileName(path) == path ? path : Path.GetFullPath(path, AppContext.BaseDirectory);

    internal Command Command(bool gitSvn, params string[] args)
    {
        if (!gitSvn) return new(Git, args);
        if (GitSvn == "") return new(Git, ["svn", ..args]);
        // Git for Windows matches a forward-slash exec path to locate its Perl libraries.
        var path = ExecutablePath(GitSvn);
        if (Path.GetFileName(path) == "git-svn" && Path.IsPathFullyQualified(path))
        {
            var execPath = Path.GetDirectoryName(path)!.Replace(Path.DirectorySeparatorChar, '/');
            return new(Git, ["--exec-path=" + execPath, "svn", ..args]);
        }
        return new(GitSvn, args);
    }

    public string Versions()
    {
        string Describe(Command command, string? path = null)
        {
            try
            {
                var version = command.Run().Split('\n')[0];
                return $"{path ?? Resolve(command.File)}   {version}";
            }
            catch (Exception ex) { return ex.Message; }
        }
        var svn = Command(true, "--version");
        var path = ExecutablePath(GitSvn);
        if (path == "")
        {
            try { path = Path.Combine(new Command(Git, ["--exec-path"]).Run(), "git-svn"); }
            catch { path = "git svn"; }
        }
        return $"{Describe(new(Git, ["--version"]))}\n{Describe(new(Svn, ["--version", "--quiet"]))}\n{Describe(svn, path)}";
    }

    private static string Resolve(string name)
    {
        if (Path.IsPathFullyQualified(name)) return name;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            var path = Path.Combine(dir, name);
            if (File.Exists(path)) return path;
            if (OperatingSystem.IsWindows() && File.Exists(path + ".exe")) return path + ".exe";
        }
        return name;
    }
}

internal record Command(string Program, string[] Args)
{
    public string File { get; } = Tools.ExecutablePath(Program);

    public string Run(string? directory = null, Action<TextReader>? readOutput = null)
    {
        var info = new ProcessStartInfo(File)
        {
            WorkingDirectory = directory ?? Environment.CurrentDirectory,
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var arg in Args) info.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new InvalidOperationException(GitSvnConfigurator.Message(
                $"Cannot start '{File}' in '{info.WorkingDirectory}' (OS error {ex.NativeErrorCode}).",
                $"无法在“{info.WorkingDirectory}”中启动“{File}”（系统错误 {ex.NativeErrorCode}）。"), ex);
        }
        var error = process.StandardError.ReadToEndAsync();
        if (readOutput != null && process.StandardOutput.Peek() >= 0)
            readOutput(process.StandardOutput);
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        var message = error.GetAwaiter().GetResult().Trim();
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(File)} {Args[0]} ({process.ExitCode})\n{message}\n{output}".Trim());
        return output.TrimEnd('\r', '\n');
    }
}
