namespace AttemptMemory.Core;

/// <summary>
/// Notes on a record's Files measured by git: "file gone" when a file that existed at the record's Commit is no longer
/// there, "file changed" when more than half of its lines changed since that Commit. Only a note: it never changes
/// VALID or CHANGED. Without git, without Commit, or when git does not know the Commit, there are no notes.
/// </summary>
public static class FileNotes
{
    public const double ChangedShare = 0.5;
    public const int MaxNotes = 120;
    public static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>" | file gone: a.cs | file changed: b.cs", or "" when there is nothing to say.</summary>
    public static string For(AttemptRecord record, string projectRoot, GitRunner? git = null)
    {
        if (string.IsNullOrWhiteSpace(record.Commit) || record.Files.Count == 0)
            return "";

        var paths = record.Files
            .Select(f => Relative(f, projectRoot))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (paths.Count == 0)
            return "";

        git ??= new GitRunner(projectRoot, GitTimeout);
        var args = new List<string> { "diff", "--numstat", "-z", "--no-renames", "--relative", record.Commit, "--" };
        args.AddRange(paths);
        GitResult result;
        try
        {
            result = git.Run(args);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return "";
        }
        if (!result.Ok)
            return "";

        var stats = ParseNumstat(result.Output);
        var notes = new List<string>();
        foreach (var path in paths)
        {
            if (!stats.TryGetValue(path, out var stat))
                continue;
            var full = Path.Combine(projectRoot, path);
            var name = Path.GetFileName(path);
            if (!File.Exists(full))
                notes.Add($"file gone: {name}");
            else if (stat is { Added: >= 0, Deleted: >= 0 } && ChangedTooMuch(full, stat.Added, stat.Deleted))
                notes.Add($"file changed: {name}");
        }

        var text = "";
        foreach (var note in notes)
        {
            var next = text + " | " + note;
            if (next.Length > MaxNotes)
                break;
            text = next;
        }
        return text;
    }

    /// <summary>More than half of the lines the file had at the Commit were added or removed since.</summary>
    public static bool ChangedTooMuch(string fullPath, int added, int deleted)
    {
        int current;
        try
        {
            current = CountLines(File.ReadAllText(fullPath));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        var before = current - added + deleted;
        return before > 0 && Math.Max(added, deleted) > before * ChangedShare;
    }

    public static int CountLines(string text)
    {
        if (text.Length == 0)
            return 0;
        var lines = text.Count(c => c == '\n');
        return text.EndsWith('\n') ? lines : lines + 1;
    }

    /// <summary>A path relative to the project with '/' separators, or null when it is outside it or hidden as ~.</summary>
    private static string? Relative(string file, string projectRoot)
    {
        var path = file.Trim();
        if (path.Length == 0 || path.StartsWith('~'))
            return null;
        if (Path.IsPathRooted(path))
        {
            path = Path.GetRelativePath(projectRoot, path);
            if (path.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(path))
                return null;
        }
        path = path.Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal))
            path = path[2..];
        return path.Length == 0 || path.StartsWith("../", StringComparison.Ordinal) ? null : path;
    }

    // -z output: "added\tdeleted\tpath\0"; binary files show "-" for both counts.
    private static Dictionary<string, (int Added, int Deleted)> ParseNumstat(string output)
    {
        var result = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in output.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Trim('\n').Split('\t', 3);
            if (parts.Length != 3)
                continue;
            var added = int.TryParse(parts[0], out var a) ? a : -1;
            var deleted = int.TryParse(parts[1], out var d) ? d : -1;
            result[parts[2]] = (added, deleted);
        }
        return result;
    }
}
