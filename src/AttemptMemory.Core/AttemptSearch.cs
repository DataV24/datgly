namespace AttemptMemory.Core;

/// <summary>Finds the few records that matter for a task or an error. Output is at most 3 short lines.</summary>
public sealed class AttemptSearch(AttemptStore store)
{
    public const int MaxLines = 3;
    public const int MaxLineLength = 300;
    public const string NoResults = "0 attempts.";

    public string Find(string? task, string? error, IReadOnlyDictionary<string, string> environment) =>
        Find(store.LoadAll(), task, error, environment);

    public static string Find(IReadOnlyList<AttemptRecord> all, string? task, string? error, IReadOnlyDictionary<string, string> environment)
    {
        // d) Records superseded by another record are hidden before anything else,
        //    so they cannot raise the score threshold either.
        var replaced = all.Select(r => r.Replaces).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var visible = all.Where(r => !replaced.Contains(r.Id)).ToList();
        if (visible.Count == 0)
            return NoResults;

        // a) Same error signature.
        var signature = string.IsNullOrWhiteSpace(error) ? null : ErrorSignature.Create(error);
        var bySignature = signature is null
            ? new HashSet<string>()
            : visible.Where(r => r.ErrorSignature == signature).Select(r => r.Id).ToHashSet();

        // b) Keyword overlap with Goal, Attempt and Cause.
        var queryText = task + " " + (error is null ? "" : ErrorSignature.StripLocations(error));
        var query = TextNormalizer.Keywords(queryText);
        var minimum = query.Count == 1 ? 1 : 2;

        var scores = new Dictionary<string, int>();
        foreach (var r in visible)
        {
            if (query.Count == 0) break;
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

        // e) Group by outcome + normalized attempt. A record that confirms another joins that record's group.
        var byId = visible.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        string GroupKey(AttemptRecord r)
        {
            var target = r.Confirms is not null && byId.TryGetValue(r.Confirms, out var confirmed) ? confirmed : r;
            return target.Outcome + "|" + TextNormalizer.Normalize(target.Attempt);
        }

        var groups = visible
            .GroupBy(GroupKey)
            .Where(g => g.Any(r => hits.Contains(r.Id)))
            .Select(g => new
            {
                Members = g.ToList(),
                Latest = g.MaxBy(r => r.CreatedAt)!,
                Score = g.Max(r => scores.GetValueOrDefault(r.Id)),
                SignatureMatch = g.Any(r => bySignature.Contains(r.Id)),
                LastSeen = g.Max(r => r.CreatedAt),
            })
            // f) Signature matches first, then Worked, Partial, Failed, then score, then most recent.
            .OrderByDescending(g => g.SignatureMatch)
            .ThenBy(g => OutcomeRank(g.Latest.Outcome))
            .ThenByDescending(g => g.Score)
            .ThenByDescending(g => g.LastSeen)
            .Take(MaxLines);

        // g) One line per group.
        var lines = groups.Select(g => FormatLine(g.Latest, g.Members, environment)).ToList();
        return lines.Count == 0 ? NoResults : string.Join('\n', lines);
    }

    private static int OutcomeRank(AttemptOutcome outcome) => outcome switch
    {
        AttemptOutcome.Worked => 0,
        AttemptOutcome.Partial => 1,
        _ => 2,
    };

    /// <summary>The find_attempts line for one record (shown) and the group it stands for (members).</summary>
    public static string FormatLine(AttemptRecord shown, IReadOnlyCollection<AttemptRecord> members, IReadOnlyDictionary<string, string> environment)
    {
        var authors = members.Select(m => m.Author).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var count = $"x{members.Count}" + (authors > 1 ? $", {authors} authors" : "");

        var check = ConditionChecker.Evaluate(shown.Conditions, environment);
        var status = check.Status switch
        {
            ConditionStatus.Valid => "VALID",
            ConditionStatus.Changed => $"CHANGED ({string.Join(", ", check.Changes)})",
            _ => "UNVERIFIED",
        };

        var line = $"[{shown.ShortId}] {shown.Outcome.ToString().ToUpperInvariant()} {count} | {status} | {Flat(shown.Attempt)} | cause: {Flat(shown.Cause)} | goal: {Flat(shown.Goal)}";
        return line.Length <= MaxLineLength ? line : line[..(MaxLineLength - 3)] + "...";
    }

    private static string Flat(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
