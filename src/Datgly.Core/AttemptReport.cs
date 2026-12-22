using System.Globalization;

namespace Datgly.Core;

/// <summary>Text for the --list and --stats command-line options.</summary>
public static class AttemptReport
{
    public static readonly TimeSpan ReminderWindow = TimeSpan.FromMinutes(30);

    /// <summary>Every record, newest first, in the find_attempts line format with its status against current versions.
    /// The WORKED ones that <paramref name="doubted"/> accepts say so: they are the ones to review.</summary>
    public static string List(IReadOnlyList<AttemptRecord> records, IReadOnlyDictionary<string, string> environment, Func<AttemptRecord, bool>? doubted = null)
    {
        var lines = records
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id, StringComparer.Ordinal)
            .Select(r => AttemptSearch.FormatLine(r, [new SearchRecord(r)], environment,
                doubtful: r.Outcome == AttemptOutcome.Worked && doubted?.Invoke(r) == true))
            .ToList();
        lines.Add($"total: {records.Count} {(records.Count == 1 ? "record" : "records")}");
        return string.Join('\n', lines);
    }

    public static string Stats(IReadOnlyList<AttemptRecord> records, IReadOnlyList<UsageEntry> usage) => Text(Rows(records, usage));

    public static string Text(IEnumerable<StatRow> rows) => string.Join('\n', rows.Select(r => r.ToText()));

    public static string Csv(IEnumerable<StatRow> rows) => string.Join('\n', rows.SelectMany(r => r.ToCsv()).Prepend("metric,detail,value"));

    /// <summary>What was fetched from others. Only numbers: source names can be URLs or people's names.</summary>
    public static IEnumerable<StatRow> RemoteRows(IReadOnlyDictionary<string, int> remoteBySource, DateTimeOffset? lastFetch)
    {
        yield return remoteBySource.Count == 0
            ? new StatRow("remote records", 0)
            : new StatRow("remote records", remoteBySource.Values.Sum(), ("sources", remoteBySource.Count));
        yield return new StatRow("last fetch", lastFetch is { } t ? t.UtcDateTime.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture) : "never");
    }

    public static List<StatRow> Rows(IReadOnlyList<AttemptRecord> records, IReadOnlyList<UsageEntry> usage)
    {
        int Count(AttemptOutcome o) => records.Count(r => r.Outcome == o);
        var finds = usage.Where(u => u.Tool == "find_attempts").ToList();
        var logs = usage.Where(u => u.Tool == "log_attempt").ToList();
        var tools = usage.Where(u => !IsHook(u)).ToList();
        var average = tools.Count == 0 ? 0 : tools.Average(u => u.ResponseChars);

        // Output with no error in it, or with warnings only, says nothing about how often Datgly could have helped.
        var failed = usage.Where(u => u.Tool == AttemptHook.FailureTool).ToLookup(u => u.Query is AttemptHook.NoClearError or AttemptHook.OnlyWarnings);
        var failures = failed[false].ToList();
        var byAgents = failures.Where(f => f.Agent is not null).ToList();
        var reminders = usage.Where(u => u.Tool == AttemptHook.StopTool).ToList();
        var starts = usage.Where(u => u.Tool == AttemptHook.StartTool).ToList();
        var prompts = usage.Where(u => u.Tool == AttemptHook.PromptTool).ToList();
        // log_attempt has no session, so a reminder counts as answered when one follows within 30 minutes.
        var answered = reminders.Count(r => logs.Any(l => l.Ok && l.Time >= r.Time && l.Time <= r.Time + ReminderWindow));
        var shown = usage.SelectMany(u => u.Shown ?? []).Where(s => s.Status is not null).ToList();
        int Status(string status) => shown.Count(s => s.Status == status);
        var warnings = Warnings(usage);
        var unwarned = Unwarned(usage);

        return
        [
            new("records", records.Count, ("worked", Count(AttemptOutcome.Worked)), ("partial", Count(AttemptOutcome.Partial)), ("failed", Count(AttemptOutcome.Failed))),
            new("find_attempts calls", finds.Count, ("with results", finds.Count(f => f.Ok && f.Results > 0))),
            new("log_attempt calls", logs.Count),
            new("rejections", tools.Count(u => !u.Ok)),
            new("average responseChars", average.ToString("0.0", CultureInfo.InvariantCulture)),
            new("records shown", shown.Count, [.. new[] { ShownRecord.Valid, ShownRecord.Changed, ShownRecord.NotMeasured, ShownRecord.NoCheck, ShownRecord.Doubtful }.Select(s => (s, Status(s)))]),
            new("hook starts seen", starts.Count, ("with notes", starts.Count(s => s.Results > 0))),
            new("hook prompts seen", prompts.Count, ("with results", prompts.Count(p => p.Results > 0))),
            ByOrigin("hook prompts by origin", prompts),
            ByOrigin("hook prompts with results by origin", prompts.Where(p => p.Results > 0).ToList()),
            new("hook failures seen", failures.Count, ("with results", failures.Count(f => f.Results > 0))),
            new("hook failures of subagents and teammates", byAgents.Count, ("agents", byAgents.Select(f => (f.Session, f.Agent)).Distinct().Count())),
            new("failed commands without a clear error", failed[true].Count(), ("only warnings", failed[true].Count(f => f.Query == AttemptHook.OnlyWarnings))),
            new("stop reminders", reminders.Count, ("followed by log_attempt", answered)),
            new("hook warnings", warnings.Total, ("did not prevent the failure", warnings.FailedAgain), ("no repeat", warnings.NoRepeat), ("no signal", warnings.NoSignal)),
            new("failures without warning", unwarned.Total, ("repeated later", unwarned.RepeatedLater)),
            new("records shown more than once", ShownMoreThanOnce(usage)),
        ];
    }

    private static bool IsHook(UsageEntry u) => u.Tool is AttemptHook.FailureTool or AttemptHook.StopTool or AttemptHook.PromptTool or AttemptHook.StartTool;

    /// <summary>Lines written before the origin was kept are told apart by the start of the prompt.</summary>
    private static StatRow ByOrigin(string name, List<UsageEntry> prompts)
    {
        var origins = prompts.CountBy(p => p.Origin ?? PromptOrigin.Of(p.Query, p.Agent)).ToDictionary();
        return new StatRow(name, prompts.Count, [.. PromptOrigin.All.Select(o => (o, origins.GetValueOrDefault(o)))]);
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
        foreach (var u in usage.Where(u => IsHook(u) && u.Shown is { Count: > 0 }).OrderBy(u => u.Time))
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

    /// <summary>Records that hooks showed in more than one hook call.</summary>
    public static int ShownMoreThanOnce(IReadOnlyList<UsageEntry> usage) =>
        usage.Where(u => IsHook(u) && u.Shown is { Count: > 0 })
            .SelectMany(u => u.Shown!.Select(s => s.Id).Distinct(StringComparer.OrdinalIgnoreCase))
            .GroupBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Count(g => g.Count() > 1);
}
