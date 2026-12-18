namespace AttemptMemory.Core;

/// <summary>Finds the few records that matter for a task or an error. Output is at most 3 short lines.</summary>
public sealed class AttemptSearch(AttemptStore store)
{
    public const int MaxLines = 3;
    public const int MaxLineLength = 300;
    public const string NoResults = "0 attempts.";
    public const string ApplyWorked = "Apply the WORKED fix directly; do not reproduce the failure first.";

    /// <summary>My records that no other record of mine replaces.</summary>
    public static List<AttemptRecord> Current(IReadOnlyCollection<AttemptRecord> mine)
    {
        var replaced = mine.Select(r => r.Replaces).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        return mine.Where(r => !replaced.Contains(r.Id)).ToList();
    }

    /// <summary>Searches my records and the ones fetched from sources.</summary>
    public string Find(string? task, string? error, IReadOnlyDictionary<string, string> environment) =>
        FindMixed(store.LoadForSearch(), task, error, environment);

    /// <summary>Searches only the given records, all treated as mine.</summary>
    public static string Find(IReadOnlyList<AttemptRecord> all, string? task, string? error, IReadOnlyDictionary<string, string> environment) =>
        FindMixed(all.Select(r => new SearchRecord(r)).ToList(), task, error, environment);

    /// <summary>Searches mine and fetched records together.</summary>
    public static string FindMixed(IReadOnlyList<SearchRecord> all, string? task, string? error, IReadOnlyDictionary<string, string> environment)
    {
        // One entry per Id; mine win over fetched copies.
        var unique = all
            .GroupBy(r => r.Record.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.FirstOrDefault(r => !r.IsForeign) ?? g.First())
            .ToList();
        var byId = unique.ToDictionary(r => r.Record.Id, StringComparer.OrdinalIgnoreCase);

        // d) Records superseded by another record are hidden before anything else,
        //    so they cannot raise the score threshold either. Others' Replaces only reach their own records.
        var replaced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in unique)
            if (r.Record.Replaces is { } target && byId.TryGetValue(target, out var t) && MayAffect(r, t))
                replaced.Add(t.Record.Id);
        var visible = unique.Where(r => !replaced.Contains(r.Record.Id)).ToList();
        if (visible.Count == 0)
            return NoResults;

        // a) Same error signature.
        var signature = string.IsNullOrWhiteSpace(error) ? null : ErrorSignature.Create(error);
        var bySignature = signature is null
            ? new HashSet<string>()
            : visible.Where(r => r.Record.ErrorSignature == signature).Select(r => r.Record.Id).ToHashSet();

        // b) Keyword overlap with Goal, Attempt and Cause.
        var queryText = task + " " + (error is null ? "" : ErrorSignature.StripLocations(error));
        var query = TextNormalizer.Keywords(queryText);
        var minimum = query.Count == 1 ? 1 : 2;

        var scores = new Dictionary<string, int>();
        foreach (var sr in visible)
        {
            if (query.Count == 0) break;
            var r = sr.Record;
            var words = TextNormalizer.Keywords($"{r.Goal} {r.Attempt} {r.Cause}");
            var score = query.Count(words.Contains);
            if (score >= minimum)
                scores[r.Id] = score;
        }

        // c) Keep the best score and one less.
        var best = scores.Count == 0 ? 0 : scores.Values.Max();
        var hits = scores.Where(kv => kv.Value >= best - 1).Select(kv => kv.Key).ToHashSet();
        hits.UnionWith(bySignature);
        if (hits.Count == 0)
            return NoResults;

        // e) Group by outcome + normalized attempt. A record that confirms another joins that record's group
        //    (others' Confirms only reach their own records).
        var visibleById = visible.ToDictionary(r => r.Record.Id, StringComparer.OrdinalIgnoreCase);
        string GroupKey(SearchRecord r)
        {
            var target = r.Record.Confirms is { } c && visibleById.TryGetValue(c, out var confirmed) && MayAffect(r, confirmed)
                ? confirmed.Record
                : r.Record;
            return target.Outcome + "|" + TextNormalizer.Normalize(target.Attempt);
        }

        var groups = visible
            .GroupBy(GroupKey)
            .Where(g => g.Any(r => hits.Contains(r.Record.Id)))
            .Select(g => new
            {
                Members = g.ToList(),
                Latest = g.MaxBy(r => r.Record.CreatedAt)!,
                Score = g.Max(r => scores.GetValueOrDefault(r.Record.Id)),
                SignatureMatch = g.Any(r => bySignature.Contains(r.Record.Id)),
                LastSeen = g.Max(r => r.Record.CreatedAt),
            })
            // f) Signature matches first, then Worked, Partial, Failed, then score, then most recent.
            .OrderByDescending(g => g.SignatureMatch)
            .ThenBy(g => OutcomeRank(g.Latest.Record.Outcome))
            .ThenByDescending(g => g.Score)
            .ThenByDescending(g => g.LastSeen)
            .Take(MaxLines);

        // g) One line per group. The first WORKED line of mine that still applies says to use it right away.
        //    Never for others' text: that would be an instruction coming from a stranger.
        var told = false;
        var lines = groups.Select(g =>
        {
            var apply = !told && !g.Latest.IsForeign
                && g.Latest.Record.Outcome == AttemptOutcome.Worked
                && ConditionChecker.Evaluate(g.Latest.Record.Conditions, environment).Status != ConditionStatus.Changed;
            told |= apply;
            return FormatLine(g.Latest.Record, g.Members, environment, apply ? " | " + ApplyWorked : "");
        }).ToList();
        return lines.Count == 0 ? NoResults : string.Join('\n', lines);
    }

    /// <summary>Mine may point at anything; a fetched record only at records of the same source and author.</summary>
    private static bool MayAffect(SearchRecord actor, SearchRecord target) =>
        !actor.IsForeign ||
        (target.IsForeign
         && string.Equals(actor.Source, target.Source, StringComparison.OrdinalIgnoreCase)
         && string.Equals(actor.Record.Author, target.Record.Author, StringComparison.OrdinalIgnoreCase));

    private static int OutcomeRank(AttemptOutcome outcome) => outcome switch
    {
        AttemptOutcome.Worked => 0,
        AttemptOutcome.Partial => 1,
        _ => 2,
    };

    /// <summary>The find_attempts line for one of my records (shown) and the group it stands for (members).</summary>
    public static string FormatLine(AttemptRecord shown, IReadOnlyCollection<AttemptRecord> members, IReadOnlyDictionary<string, string> environment) =>
        FormatLine(shown, members.Select(m => new SearchRecord(m)).ToList(), environment);

    /// <summary>
    /// The find_attempts line. Status is always measured against my project. A group made only of others'
    /// records ends with "| unverified, from &lt;author&gt;". That suffix and <paramref name="ending"/> are never cut.
    /// </summary>
    public static string FormatLine(AttemptRecord shown, IReadOnlyCollection<SearchRecord> members, IReadOnlyDictionary<string, string> environment, string ending = "")
    {
        var authors = members.Select(m => m.Record.Author).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var count = $"x{members.Count}" + (authors.Count > 1 ? $", {authors.Count} authors" : "");

        var check = ConditionChecker.Evaluate(shown.Conditions, environment);
        var status = check.Status switch
        {
            ConditionStatus.Valid => "VALID",
            ConditionStatus.Changed => $"CHANGED ({string.Join(", ", check.Changes)})",
            _ => "VALID (no version check)",
        };

        var suffix = members.Count > 0 && members.All(m => m.IsForeign)
            ? $" | unverified, from {Shorten(string.Join(", ", authors), 60)}"
            : ending;

        var body = $"[{shown.ShortId}] {shown.Outcome.ToString().ToUpperInvariant()} {count} | {status} | {Flat(shown.Attempt)} | cause: {Flat(shown.Cause)} | goal: {Flat(shown.Goal)}";
        return Shorten(body, MaxLineLength - suffix.Length) + suffix;
    }

    private static string Shorten(string text, int max) =>
        text.Length <= max ? text : text[..(max - 3)] + "...";

    private static string Flat(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
