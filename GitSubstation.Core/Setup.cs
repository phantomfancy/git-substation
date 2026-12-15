using System.Text;
using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public sealed class Setup(string directory, bool isNew, Tools tools)
{
    private readonly List<(bool GitSvn, string[] Args)> _commands = [];

    internal void Git(params string[] args) => _commands.Add((false, args));

    // git-svn increments the lower bound when following a copy back to its parent.
    internal void FetchSvn(string remote, long? firstRevision)
    {
        if (firstRevision > 1)
        {
            _commands.Add((true, ["fetch", "-r", $"{firstRevision - 1}:HEAD", remote]));
        }
        else
        {
            _commands.Add((true, ["fetch", remote]));
        }
    }

    public void Execute(Action<string>? progress = null)
    {
        if (isNew && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException(GitSvnConfigurator.Message(
                "The target directory is not empty. Choose an empty directory or open the existing repository.",
                "新仓库目录非空，请选择空目录或打开已有仓库。"));
        }

        foreach (var (gitSvn, args) in _commands)
        {
            Command command = tools.Command(gitSvn, args);
            progress?.Invoke((gitSvn ? "git svn " : "git ") + args[0]);
            bool initialize = !gitSvn && args[0] == "init";
            command.Run(initialize ? null : directory);
        }
    }

    public string Script(string format, Tools? paths = null)
    {
        string Argument(string value) =>
            Regex.IsMatch(value, @"\A[\w./:-][\w./:=@-]*\z") ? value : Quote(value, format);

        string path = Quote(directory, format);
        List<string> lines = ScriptHeader(format, path);
        string changeDirectory = format switch
        {
            "ps1" => $"Set-Location -LiteralPath {path} -ErrorAction Stop",
            "bat" => $"cd /d {path} || exit /b 1",
            _ => $"cd -- {path}"
        };

        if (!isNew)
        {
            lines.Add(changeDirectory);
        }

        Tools scriptTools = paths ?? tools;
        foreach (var (useGitSvn, args) in _commands)
        {
            Command command = scriptTools.Command(useGitSvn, args);
            string file = Argument(command.File);
            if (format == "ps1" && file.StartsWith('\''))
            {
                file = "& " + file;
            }

            string line = file + " " + string.Join(" ", command.Args.Select(Argument));
            lines.Add(format == "bat" ? line + " || exit /b 1" : line);
            if (!useGitSvn && args[0] == "init")
            {
                lines.Add(changeDirectory);
            }
        }

        return (string.Join("\n", lines) + "\n").ReplaceLineEndings(format == "sh" ? "\n" : "\r\n");
    }

    private List<string> ScriptHeader(string format, string path)
    {
        var lines = new List<string>();
        switch (format)
        {
            case "ps1":
                if (isNew)
                {
                    lines.Add($"if ((Test-Path -LiteralPath {path}) -and (Get-ChildItem -Force -LiteralPath {path})) " +
                        "{ throw 'Directory is not empty' }");
                }

                break;
            case "bat":
                lines.AddRange(["@echo off", "setlocal DisableDelayedExpansion", "chcp 65001 >nul"]);
                if (isNew)
                {
                    lines.Add($"if exist {path} for /f \"delims=\" %%i in ('dir /a /b {path} 2^>nul') do exit /b 1");
                }

                break;
            case "sh":
                lines.AddRange(["#!/usr/bin/env bash", "set -eu"]);
                if (isNew)
                {
                    lines.Add($"if [ -d {path} ] && [ -n \"$(ls -A -- {path})\" ]; then " +
                        "echo 'Directory is not empty' >&2; exit 1; fi");
                }

                break;
        }

        return lines;
    }

    private static string Quote(string value, string format)
    {
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
        {
            throw new ArgumentException(GitSvnConfigurator.Message(
                "Script arguments cannot contain newlines or null characters.",
                "脚本参数不能包含换行或空字符。"));
        }

        return format switch
        {
            "ps1" => "'" + value.Replace("'", "''") + "'",
            "sh" => "'" + value.Replace("'", "'\\''") + "'",
            "bat" when !value.Contains('"') => "\"" + value.Replace("%", "%%") + "\"",
            "bat" => throw new ArgumentException(GitSvnConfigurator.Message(
                "BAT arguments cannot contain double quotes.",
                "BAT 参数不能包含双引号。")),
            _ => throw new ArgumentException(GitSvnConfigurator.Message(
                "Choose a script format: ps1, bat or sh.",
                "脚本格式为 ps1、bat 或 sh。"))
        };
    }

    public static void Save(string path, string script, string format) =>
        File.WriteAllText(path, script, new UTF8Encoding(format == "ps1"));
}
