using System.Globalization;

namespace AttemptMemory.Core;

/// <summary>Text for the --list and --stats command-line options.</summary>
public static class AttemptReport
{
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
        var average = usage.Count == 0 ? 0 : usage.Average(u => u.ResponseChars);

        return string.Join('\n',
            $"records: {records.Count} (worked {Count(AttemptOutcome.Worked)}, partial {Count(AttemptOutcome.Partial)}, failed {Count(AttemptOutcome.Failed)})",
            $"find_attempts calls: {finds.Count} (with results: {finds.Count(f => f.Ok && f.Results > 0)})",
            $"log_attempt calls: {logs.Count}",
            $"rejections: {usage.Count(u => !u.Ok)}",
            $"average responseChars: {average.ToString("0.0", CultureInfo.InvariantCulture)}");
    }
}
