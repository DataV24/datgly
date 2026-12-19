using System.Text.RegularExpressions;

namespace Datgly.Core.Install;

/// <summary>Where a folder sits in git, and the lines of .git/info/exclude that keep install's files out of it.</summary>
public sealed record GitContext(string Root, string Prefix, string Exclude)
{
    /// <summary>Null if the folder is not in a git work tree, or git is missing.</summary>
    public static GitContext? Read(string directory)
    {
        var r = new GitRunner(directory, TimeSpan.FromSeconds(20)).Run("rev-parse", "--show-toplevel", "--show-prefix", "--git-path", "info/exclude");
        if (!r.Ok) return null;
        var lines = r.Output.Split('\n').Select(l => l.Trim()).ToArray();
        if (lines.Length < 3) return null;
        var exclude = lines[2];
        if (!Path.IsPathRooted(exclude)) exclude = Path.Combine(directory, exclude);
        return new GitContext(Installer.NormalizePath(lines[0]), lines[1], Path.GetFullPath(exclude));
    }

    /// <summary>The lines to exclude, relative to the repository root when the folder is inside it.</summary>
    public List<string> Lines(bool mcpJson)
    {
        string Line(string name) => Prefix.Length > 0 ? "/" + Prefix + name : name;
        var lines = new List<string> { ".attempts/", Line(".claude/settings.local.json"), Line(RuleText.LocalFile) };
        if (mcpJson) lines.Add(Line(".mcp.json"));
        return lines;
    }

    /// <summary>True if git tracks the file, so excluding it would not keep changes out of git.</summary>
    public static bool IsTracked(string directory, string name) =>
        new GitRunner(directory, TimeSpan.FromSeconds(20)).Run("ls-files", "--error-unmatch", "--", name).Ok;
}

public static class ExcludeLines
{
    public static List<string> Missing(byte[]? bytes, IEnumerable<string> lines)
    {
        var have = (bytes is null ? "" : TrackedFiles.Utf8.GetString(bytes)).Split('\n').Select(l => l.Trim()).ToHashSet(StringComparer.Ordinal);
        return lines.Where(l => !have.Contains(l)).ToList();
    }

    public static byte[] WithLines(byte[]? bytes, IEnumerable<string> lines)
    {
        var encoding = TrackedFiles.Latin1;
        var text = bytes is null ? "" : encoding.GetString(bytes);
        var list = lines.ToList();
        if (list.Count > 0)
        {
            if (text.Length > 0 && !text.EndsWith('\n')) text += "\n";
            foreach (var line in list) text += encoding.GetString(TrackedFiles.Utf8.GetBytes(line)) + "\n";
        }
        return encoding.GetBytes(text);
    }

    public static void Remove(string path, IEnumerable<string> lines)
    {
        var bytes = TrackedFiles.ReadBytes(path);
        var list = lines.ToList();
        if (bytes is null || list.Count == 0) return;
        var encoding = TrackedFiles.Latin1;
        var text = encoding.GetString(bytes);
        foreach (var line in list)
        {
            var raw = encoding.GetString(TrackedFiles.Utf8.GetBytes(line));
            text = Regex.Replace(text, "(?m)^" + Regex.Escape(raw) + @"\r?(\n|\z)", "");
        }
        File.WriteAllBytes(path, encoding.GetBytes(text));
    }
}
