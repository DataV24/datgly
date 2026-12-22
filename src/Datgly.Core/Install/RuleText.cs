using System.Text.RegularExpressions;

namespace Datgly.Core.Install;

/// <summary>
/// The usage rule that install writes in CLAUDE.local.md, between markers. Installing is personal,
/// so the CLAUDE.md the project keeps in git stays as it is. Every byte outside the block stays.
/// </summary>
public static class RuleText
{
    public const string Start = "<!-- datgly:start -->";
    public const string End = "<!-- datgly:end -->";
    public const string LegacyStart = "<!-- attemptmemory:start -->";
    public const string LegacyEnd = "<!-- attemptmemory:end -->";
    public const string LocalFile = "CLAUDE.local.md";
    public const string AgentsImport = "@AGENTS.md";
    public const string DefaultLanguage = "en";

    /// <summary>The same rule as this repository's CLAUDE.md (a test checks that they match).</summary>
    public static readonly string[] Rule =
    [
        "Lines from Datgly about earlier attempts may appear in your context:",
        "use them. Call mcp__datgly__find_attempts only to search for something",
        "specific. If something took 2 or more tries, call",
        "mcp__datgly__log_attempt when done. If they are not in your tool",
        "list, load them with tool search by name. When you start a task that",
        "did not come in the user's message (from a task list or another",
        "agent), call mcp__datgly__find_attempts with that task first.",
    ];

    /// <summary>The rule up to 0.3.1: a project that has it written by hand still has a rule.</summary>
    private const string EarlierRule = "Lines from Datgly about earlier attempts may appear in your context: use them. "
        + "Call mcp__datgly__find_attempts only to search for something specific. If something took 2 or more tries, call "
        + "mcp__datgly__log_attempt when done. If they are not in your tool list, load them with tool search by name.";

    /// <summary>
    /// During the user test: hook lines reach Claude but not the screen, so testers could not tell whether a note
    /// helped. Remove after the test.
    /// </summary>
    public static readonly string[] TrialRule =
    [
        "When you use a line from Datgly, tell the user in one short sentence.",
    ];

    private static readonly Dictionary<string, string> LanguageNames = new()
    {
        ["de"] = "German", ["en"] = "English", ["es"] = "Spanish", ["fr"] = "French", ["it"] = "Italian", ["pt"] = "Portuguese",
    };

    public static bool IsLanguageCode(string code) => Regex.IsMatch(code, "^[a-z]{2,3}$");

    public static string[] LanguageRule(string language)
    {
        var name = LanguageNames.TryGetValue(language, out var n) ? n : $"the language with code '{language}'";
        return [$"For Datgly, write goal, attempt, cause and search text in {name}.", "Never translate error messages."];
    }

    private static Match FindBlock(string text, string start, string end) =>
        Regex.Match(text, Regex.Escape(start) + @"[\s\S]*?" + Regex.Escape(end));

    /// <summary>True if the text has the block, or the rule written by hand.</summary>
    public static bool HasRule(string text) =>
        // Rule starts with the earlier rule, so this finds both.
        text.Contains(Start) || Regex.Replace(text, @"\s+", " ").Contains(EarlierRule);

    /// <summary>True if an instruction file that Claude Code already reads has the rule written by hand.</summary>
    public static bool RuleElsewhere(string directory)
    {
        var files = new[] { "CLAUDE.md", Path.Combine(".claude", "CLAUDE.md") }
            .Select(f => Path.Combine(directory, f)).Where(File.Exists).ToList();
        // Claude Code reads AGENTS.md only where there is no CLAUDE.md.
        if (files.Count == 0) files.Add(Path.Combine(directory, "AGENTS.md"));
        foreach (var file in files)
        {
            var text = TrackedFiles.ReadText(file);
            var block = FindBlock(text, Start, End);
            if (block.Success) text = text.Remove(block.Index, block.Length);
            if (text.Length > 0 && HasRule(text)) return true;
        }
        return false;
    }

    /// <summary>
    /// Claude Code stops reading AGENTS.md as soon as a CLAUDE.local.md exists, unless a CLAUDE.md exists already.
    /// True if the folder has AGENTS.md and no CLAUDE.md, .claude/CLAUDE.md or CLAUDE.local.md in it or in a
    /// parent up to the repository root.
    /// </summary>
    public static bool NeedsAgentsImport(string directory, string? gitRoot)
    {
        if (!File.Exists(Path.Combine(directory, "AGENTS.md"))) return false;
        var folder = directory;
        while (true)
        {
            foreach (var name in new[] { "CLAUDE.md", Path.Combine(".claude", "CLAUDE.md"), LocalFile })
                if (File.Exists(Path.Combine(folder, name))) return false;
            if (gitRoot is null || PathComparison.Same(folder, gitRoot)) break;
            var parent = Path.GetDirectoryName(folder);
            if (string.IsNullOrEmpty(parent) || parent == folder) break;
            folder = parent.TrimEnd(Path.DirectorySeparatorChar);
        }
        return true;
    }

    /// <summary>The new bytes of CLAUDE.local.md (null: leave it absent). An old AttemptMemory block goes.</summary>
    public static byte[]? LocalBytesWithRule(string directory, string? gitRoot, string language)
    {
        var path = Path.Combine(directory, LocalFile);
        var bytes = TrackedFiles.ReadBytes(path);
        if (bytes is not null) bytes = WithoutBlock(bytes, LegacyStart, LegacyEnd) ?? bytes;
        var elsewhere = RuleElsewhere(directory);
        var result = BytesWithRule(bytes, language, elsewhere);
        if (bytes is null && result is not null && NeedsAgentsImport(directory, gitRoot))
            result = BytesWithRule(TrackedFiles.Utf8.GetBytes(AgentsImport + Environment.NewLine), language, elsewhere);
        return result;
    }

    /// <summary>
    /// Appends the block, or rewrites the one already there. Next to a hand-written rule the block only names
    /// the language, and English needs no block at all.
    /// </summary>
    public static byte[]? BytesWithRule(byte[]? bytes, string language = DefaultLanguage, bool ruleElsewhere = false)
    {
        var encoding = TrackedFiles.ByteEncoding(bytes);
        var text = bytes is null ? "" : encoding.GetString(bytes);
        // A file keeps the line endings it has; a new one (or one without any) gets those of the system.
        var eol = text.Contains("\r\n") ? "\r\n" : text.Contains('\n') ? "\n" : Environment.NewLine;
        var block = FindBlock(text, Start, End);
        var outside = block.Success ? text.Remove(block.Index, block.Length) : text;
        var byHand = ruleElsewhere || HasRule(outside);
        string[] lines = byHand ? [.. LanguageRule(language), .. TrialRule] : [.. Rule, .. LanguageRule(language), .. TrialRule];
        var add = string.Join(eol, [Start, .. lines, End]);
        if (block.Success)
        {
            if (block.Value.Replace("\r", "") == add.Replace("\r", "")) return bytes;
            return encoding.GetBytes(text.Remove(block.Index, block.Length).Insert(block.Index, add));
        }
        if (byHand && language == DefaultLanguage) return bytes;
        add += eol;
        if (text.Length > 0)
        {
            if (!text.EndsWith('\n')) add = eol + add;
            add = eol + add;
        }
        return encoding.GetBytes(text + add);
    }

    /// <summary>The bytes without the block (and the blank line before it), or null if there was no block.</summary>
    public static byte[]? WithoutBlock(byte[] bytes, string start, string end)
    {
        var encoding = TrackedFiles.ByteEncoding(bytes);
        var text = encoding.GetString(bytes);
        var pattern = @"(?:(?<=\n)\r?\n)?" + Regex.Escape(start) + @"[\s\S]*?" + Regex.Escape(end) + @"(?:\r?\n)?";
        var result = Regex.Replace(text, pattern, "");
        return result == text ? null : encoding.GetBytes(result);
    }

    /// <summary>Takes the block out of a file, Datgly's or AttemptMemory's. Returns true if it did.</summary>
    public static bool RemoveBlocks(string path)
    {
        var bytes = TrackedFiles.ReadBytes(path);
        if (bytes is null) return false;
        var changed = false;
        foreach (var (start, end) in new[] { (Start, End), (LegacyStart, LegacyEnd) })
        {
            if (WithoutBlock(bytes, start, end) is { } without)
            {
                bytes = without;
                changed = true;
            }
        }
        if (changed) File.WriteAllBytes(path, bytes);
        return changed;
    }
}
