using System.Text;
using System.Text.RegularExpressions;

namespace GitSubstation.Core;

public sealed class Setup(string directory, bool isNew, Tools tools)
{
    private readonly List<string[]> _commands = [];

    internal void Git(params string[] args) => _commands.Add(args);

    // git-svn increments the lower bound when following a copy back to its parent.
    internal void FetchSvn(string remote, long? firstRevision)
    {
        if (firstRevision > 1)
        {
            Git("svn", "fetch", "-r", $"{firstRevision - 1}:HEAD", remote);
        }
        else
        {
            Git("svn", "fetch", remote);
        }
    }

    public void Execute(Action<string>? progress = null)
    {
        if (isNew && Directory.Exists(directory) && Directory.EnumerateFileSystemEntries(directory).Any())
        {
            throw new IOException(Errors.DirectoryNotEmpty);
        }

        foreach (string[] args in _commands)
        {
            string operation = args[0] == "svn" ? "git svn " + args[1] : "git " + args[0];
            progress?.Invoke(operation);
            Command command = tools.GitCommand(args);
            command.Run(args[0] == "init" ? null : directory);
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
        foreach (string[] args in _commands)
        {
            Command command = scriptTools.GitCommand(args);
            string file = Argument(command.File);
            if (format == "ps1" && file.StartsWith('\''))
            {
                file = "& " + file;
            }

            string line = file + " " + string.Join(" ", command.Args.Select(Argument));
            lines.Add(format == "bat" ? line + " || exit /b 1" : line);
            if (args[0] == "init")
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
            throw new ArgumentException(Errors.InvalidScriptArgument);
        }

        return format switch
        {
            "ps1" => "'" + value.Replace("'", "''") + "'",
            "sh" => "'" + value.Replace("'", "'\\''") + "'",
            "bat" when !value.Contains('"') => "\"" + value.Replace("%", "%%") + "\"",
            "bat" => throw new ArgumentException(Errors.InvalidBatchArgument),
            _ => throw new ArgumentException(Errors.UnknownFormat)
        };
    }

    public static void Save(string path, string script, string format) =>
        File.WriteAllText(path, script, new UTF8Encoding(format == "ps1"));
}
