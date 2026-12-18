using System.Text.Json;
using GitSubstation.Core;

namespace GitSubstation.Cli;

/// <summary>只输出查询结果所需的字段，避免把仓库内部状态和 Git 远端地址一并暴露。</summary>
internal static class JsonOutput
{
    public static void WriteGitBranches(string[] names)
    {
        using var json = new Utf8JsonWriter(Console.OpenStandardOutput());
        json.WriteStartArray();
        foreach (string name in names)
        {
            json.WriteStringValue(name);
        }
        json.WriteEndArray();
    }

    public static void WriteSvnBranches(SvnBranchInfo[] branches)
    {
        using var json = new Utf8JsonWriter(Console.OpenStandardOutput());
        json.WriteStartArray();
        foreach (SvnBranchInfo branch in branches)
        {
            json.WriteStartObject();
            json.WriteString("path", branch.Path);
            if (branch.Revision is long revision)
            {
                json.WriteNumber("revision", revision);
            }
            else
            {
                json.WriteNull("revision");
            }
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    public static void WriteRepository(Repository repository)
    {
        using var json = new Utf8JsonWriter(Console.OpenStandardOutput());
        json.WriteStartObject();
        json.WriteString("current", repository.Current == "" ? null : repository.Current);

        json.WriteStartArray("branches");
        foreach (Branch branch in repository.Branches)
        {
            json.WriteStartObject();
            json.WriteString("local", branch.Local);
            WriteSvnMapping(json, branch.Svn);
            json.WriteString("gitRemote", branch.Git?.Remote.Name);
            json.WriteString("gitBranch", branch.Git?.Name);
            // 历史中的候选地址尚未写入配置，调用方不能把它当作已关联的 SVN 分支。
            json.WriteString("svnCandidateUrl", repository.Candidates.GetValueOrDefault(branch.Local));
            json.WriteEndObject();
        }
        json.WriteEndArray();

        json.WriteStartArray("unassignedSvnMappings");
        foreach (SvnBranch mapping in repository.Mappings)
        {
            if (repository.Branches.Any(branch => branch.Svn == mapping))
            {
                continue;
            }

            json.WriteStartObject();
            WriteSvnMapping(json, mapping);
            json.WriteEndObject();
        }
        json.WriteEndArray();
        json.WriteEndObject();
    }

    private static void WriteSvnMapping(Utf8JsonWriter json, SvnBranch? svn)
    {
        // 与 --branch 保持一致，点表示远端根目录，null 表示未关联。
        json.WriteString("svnRemote", svn?.Remote.Name);
        json.WriteString("svnPath", svn?.Path == "" ? "." : svn?.Path);
        json.WriteString("svnUrl", svn?.Url);
        json.WriteString("svnRef", svn?.Tracking);
    }
}
