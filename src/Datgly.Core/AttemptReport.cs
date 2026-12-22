using System.Globalization;

namespace Datgly.Core;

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
        // Only numbers: source names can be URLs or people's names.
        var remote = remoteBySource.Count == 0
            ? "0"
            : $"{remoteBySource.Values.Sum()} ({remoteBySource.Count} {(remoteBySource.Count == 1 ? "source" : "sources")})";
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

        // Output with no error in it, or with warnings only, says nothing about how often Datgly could have helped.
        var failed = usage.Where(u => u.Tool == AttemptHook.FailureTool).ToLookup(u => u.Query is AttemptHook.NoClearError or AttemptHook.OnlyWarnings);
        var failures = failed[false].ToList();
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
            $"failed commands without a clear error: {failed[true].Count()} (only warnings: {failed[true].Count(f => f.Query == AttemptHook.OnlyWarnings)})",
            $"stop reminders: {reminders.Count} (followed by log_attempt: {answered})",
            WarningLine(usage),
            UnwarnedLine(usage),
            $"records shown more than once: {ShownMoreThanOnce(usage)}");
    }

    public sealed record WarningCounts(int Total, int FailedAgain, int NoRepeat, int NoSignal);

    /// <summary>
    /// Each record a hook showed in a session counts once. With no error signature it is "no signal". If a later
    /// shell failure in the same session has its signature, the warning did not prevent it; otherwise there was no repeat
    /// (a session still open counts as no repeat until then).
    /// </summary>
    public static WarningCounts Warnings(IReadOnlyList<UsageEntry> usage)
    {
        var firstShown = new Dictionary<(string Session, string Id), (DateTimeOffset Time, string? Signature)>();
        foreach (var u in usage.Where(u => u.Shown is { Count: > 0 }).OrderBy(u => u.Time))
            foreach (var s in u.Shown!)
                firstShown.TryAdd((u.Session ?? "", s.Id), (u.Time, s.Signature));

        var failures = usage
            .Where(u => u.Tool == AttemptHook.FailureTool && u.Signature is not null)
            .ToLookup(u => u.Session ?? "");

        int failedAgain = 0, noRepeat = 0, noSignal = 0;
        foreach (var ((session, _), (time, signature)) in firstShown)
        {
            if (signature is null)
                noSignal++;
            else if (failures[session].Any(f => f.Time > time && f.Signature == signature))
                failedAgain++;
            else
                noRepeat++;
        }
        return new WarningCounts(firstShown.Count, failedAgain, noRepeat, noSignal);
    }

    private static string WarningLine(IReadOnlyList<UsageEntry> usage)
    {
        var w = Warnings(usage);
        return $"hook warnings: {w.Total} (did not prevent the failure: {w.FailedAgain}, no repeat: {w.NoRepeat}, no signal: {w.NoSignal})";
    }

    public sealed record UnwarnedCounts(int Total, int RepeatedLater);

    /// <summary>
    /// The baseline for "no repeat": most errors do not come back anyway. Each error signature counts once per
    /// session, at its first shell failure that found nothing and came after no warning with that signature. It
    /// repeated if a later shell failure in the same session has the same signature.
    /// </summary>
    public static UnwarnedCounts Unwarned(IReadOnlyList<UsageEntry> usage)
    {
        var ordered = usage.OrderBy(u => u.Time).ToList();
        var warned = new HashSet<(string Session, string Signature)>();
        var firstUnwarned = new Dictionary<(string Session, string Signature), DateTimeOffset>();
        var failures = new List<(string Session, string Signature, DateTimeOffset Time)>();

        foreach (var u in ordered)
        {
            var session = u.Session ?? "";
            foreach (var s in u.Shown ?? [])
                if (s.Signature is not null)
                    warned.Add((session, s.Signature));

            if (u.Tool != AttemptHook.FailureTool || u.Signature is null)
                continue;
            var key = (session, u.Signature);
            failures.Add((session, u.Signature, u.Time));
            if (u.Results == 0 && !warned.Contains(key))
                firstUnwarned.TryAdd(key, u.Time);
        }

        var repeated = firstUnwarned.Count(kv =>
            failures.Any(f => f.Session == kv.Key.Session && f.Signature == kv.Key.Signature && f.Time > kv.Value));
        return new UnwarnedCounts(firstUnwarned.Count, repeated);
    }

    private static string UnwarnedLine(IReadOnlyList<UsageEntry> usage)
    {
        var u = Unwarned(usage);
        return $"failures without warning: {u.Total} (repeated later: {u.RepeatedLater})";
    }

    /// <summary>Records that hooks showed in more than one hook call.</summary>
    public static int ShownMoreThanOnce(IReadOnlyList<UsageEntry> usage) =>
        usage.Where(u => u.Shown is { Count: > 0 })
            .SelectMany(u => u.Shown!.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Count(g => g.Count() > 1);
}
