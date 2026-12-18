using System.Globalization;

namespace AttemptMemory.Core;

/// <summary>Text for the --list and --stats command-line options.</summary>
public static class AttemptReport
{
    public static readonly TimeSpan ReminderWindow = TimeSpan.FromMinutes(30);

    /// <summary>Every record, newest first, in the find_attempts line format with its status against current versions.</summary>
    public static string List(IReadOnlyList<AttemptRecord> records, IReadOnlyDictionary<string, string> environment)
    {
        var lines = records
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id, StringComparer.Ordinal)
            .Select(r => AttemptSearch.FormatLine(r, [r], environment))
            .ToList();
        lines.Add($"total: {records.Count} {(records.Count == 1 ? "record" : "records")}");
        return string.Join('\n', lines);
    }

    public static string Stats(IReadOnlyList<AttemptRecord> records, IReadOnlyList<UsageEntry> usage) =>
        Stats(records, usage, new Dictionary<string, int>(), null);

    public static string Stats(IReadOnlyList<AttemptRecord> records, IReadOnlyList<UsageEntry> usage,
        IReadOnlyDictionary<string, int> remoteBySource, DateTimeOffset? lastFetch)
    {
        var remote = remoteBySource.Count == 0
            ? "none"
            : string.Join(", ", remoteBySource.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key} {kv.Value}"));
        var fetched = lastFetch is { } t ? t.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : "never";
        return StatsCore(records, usage) + "\n" +
            $"remote records: {remote}\n" +
            $"last fetch: {fetched}";
    }

    private static string StatsCore(IReadOnlyList<AttemptRecord> records, IReadOnlyList<UsageEntry> usage)
    {
        int Count(AttemptOutcome o) => records.Count(r => r.Outcome == o);
        var finds = usage.Where(u => u.Tool == "find_attempts").ToList();
        var logs = usage.Where(u => u.Tool == "log_attempt").ToList();
        var tools = usage.Where(u => u.Tool is not (AttemptHook.FailureTool or AttemptHook.StopTool or AttemptHook.PromptTool)).ToList();
        var average = tools.Count == 0 ? 0 : tools.Average(u => u.ResponseChars);

        var failures = usage.Where(u => u.Tool == AttemptHook.FailureTool).ToList();
        var reminders = usage.Where(u => u.Tool == AttemptHook.StopTool).ToList();
        var prompts = usage.Where(u => u.Tool == AttemptHook.PromptTool).ToList();
        // usage.jsonl has no session, so a reminder counts as answered when a log_attempt follows within 30 minutes.
        var answered = reminders.Count(r => logs.Any(l => l.Ok && l.Time >= r.Time && l.Time <= r.Time + ReminderWindow));

        return string.Join('\n',
            $"records: {records.Count} (worked {Count(AttemptOutcome.Worked)}, partial {Count(AttemptOutcome.Partial)}, failed {Count(AttemptOutcome.Failed)})",
            $"find_attempts calls: {finds.Count} (with results: {finds.Count(f => f.Ok && f.Results > 0)})",
            $"log_attempt calls: {logs.Count}",
            $"rejections: {tools.Count(u => !u.Ok)}",
            $"average responseChars: {average.ToString("0.0", CultureInfo.InvariantCulture)}",
            $"hook prompts seen: {prompts.Count} (with results: {prompts.Count(p => p.Results > 0)})",
            $"hook failures seen: {failures.Count} (with results: {failures.Count(f => f.Results > 0)})",
            $"stop reminders: {reminders.Count} (followed by log_attempt: {answered})");
    }
}
