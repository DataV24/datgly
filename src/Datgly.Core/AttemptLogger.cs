using Datgly.Core.Lockfiles;

namespace Datgly.Core;

/// <summary>What the agent sends to log_attempt. The agent names things; the server measures versions, commit and author.</summary>
public sealed record LogRequest(
    string? Goal,
    string? Attempt,
    string? Outcome,
    string? Cause,
    IReadOnlyList<string>? Conditions = null,
    IReadOnlyList<string>? Files = null,
    string? Error = null,
    string? Confirms = null,
    string? Replaces = null);

/// <summary>Commit and author measured by the server.</summary>
public sealed record SourceInfo(string? Commit, string Author);

public sealed class AttemptLogger(AttemptStore store, Func<string, SourceInfo> readSource, string? homePath = null)
{
    /// <summary>
    /// Validates, measures, filters and saves. Returns "logged xxxxxxxx" and, if one of my records about something else
    /// than this error looks like it, a second line that names it.
    /// </summary>
    public string Log(LogRequest request)
    {
        var outcome = ParseOutcome(request.Outcome);
        var environment = ProjectEnvironment.Read(store.ProjectRoot, ProjectEnvironment.NamedLanguages(request.Conditions ?? []));
        var conditions = MeasureConditions(request.Conditions ?? [], environment);
        var source = readSource(store.ProjectRoot);

        var record = new AttemptRecord
        {
            Goal = request.Goal?.Trim() ?? "",
            Attempt = request.Attempt?.Trim() ?? "",
            Outcome = outcome,
            Cause = request.Cause?.Trim() ?? "",
            Conditions = conditions,
            Files = (request.Files ?? []).Select(f => f.Trim()).Where(f => f.Length > 0).Distinct().ToList(),
            ErrorSignature = string.IsNullOrWhiteSpace(request.Error) ? null : ErrorSignature.Create(ErrorReader.Relevant(request.Error)!),
            Commit = source.Commit,
            Author = string.IsNullOrWhiteSpace(source.Author) ? "unknown" : source.Author,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        SecretFilter.Check(record);
        record = SecretFilter.RedactHome(record, homePath);
        record.Validate();

        // Resolve references last: they read the store, and the cheap checks above should fail first.
        record = record with
        {
            Confirms = string.IsNullOrWhiteSpace(request.Confirms) ? null : store.ResolveShortId(request.Confirms),
            Replaces = string.IsNullOrWhiteSpace(request.Replaces) ? null : store.ResolveShortId(request.Replaces),
        };

        RejectKnown(record);
        var similar = Similar(record);

        store.Save(record);
        // The Stop hook compares this time with the session's repeated failures.
        AttemptHook.WriteLastLog(store, record.CreatedAt);
        return $"logged {record.ShortId}" + (similar is null ? "" :
            $"\nsimilar to [{similar.ShortId}] {similar.Attempt}\nIf both say the same, use that id in replaces or confirms next time.");
    }

    /// <summary>
    /// A failed attempt and its fix are meant to look alike, and so are several attempts at one goal: only a record with
    /// the same outcome and a goal in other words counts.
    /// </summary>
    private AttemptRecord? Similar(AttemptRecord record) =>
        record.Confirms is not null || record.Replaces is not null ? null
            : AttemptSearch.MostSimilar(record, AttemptSearch.Current(store.LoadAll())
                .Where(r => r.Outcome == record.Outcome && TextNormalizer.Normalize(r.Goal) != TextNormalizer.Normalize(record.Goal)));

    /// <summary>
    /// Only my records count: a fetched one must not stop me from logging. A record that this one replaces,
    /// or that was already replaced, does not count either.
    /// </summary>
    private void RejectKnown(AttemptRecord record)
    {
        var attempt = TextNormalizer.Normalize(record.Attempt);
        // Another cause is something new: it may correct the first diagnosis.
        var cause = TextNormalizer.Normalize(record.Cause);
        var known = AttemptSearch.Current(store.LoadAll())
            .Where(r => !string.Equals(r.Id, record.Replaces, StringComparison.OrdinalIgnoreCase))
            .Where(r => r.Outcome == record.Outcome
                && r.ErrorSignature == record.ErrorSignature
                && TextNormalizer.Normalize(r.Attempt) == attempt
                && TextNormalizer.Normalize(r.Cause) == cause
                && SameConditions(r.Conditions, record.Conditions))
            .MaxBy(r => r.CreatedAt);
        if (known is not null)
            throw new AttemptValidationException($"already known as {known.ShortId}; no need to log it");
    }

    private static bool SameConditions(Dictionary<string, string> a, Dictionary<string, string> b) =>
        a.Count == b.Count && a.All(kv => b.Any(o =>
            string.Equals(o.Key, kv.Key, StringComparison.OrdinalIgnoreCase) && o.Value == kv.Value));

    private static AttemptOutcome ParseOutcome(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "failed" => AttemptOutcome.Failed,
        "partial" => AttemptOutcome.Partial,
        "worked" => AttemptOutcome.Worked,
        _ => throw new AttemptValidationException("outcome must be failed, partial or worked."),
    };

    private static Dictionary<string, string> MeasureConditions(IReadOnlyList<string> names, MeasuredEnvironment environment)
    {
        var cleaned = names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (cleaned.Count > AttemptRecord.MaxConditions)
            throw new AttemptValidationException($"conditions has {cleaned.Count} entries; max is {AttemptRecord.MaxConditions}.");

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in cleaned)
        {
            // "npm:@types/node" is fine: only the part after the ecosystem prefix must not carry a version.
            var bare = Lockfiles.Ecosystems.TrySplit(name, out _, out var rest) ? rest : name;
            if (name.Any(char.IsWhiteSpace) || name.Contains('=') || bare.IndexOf('@', 1) > 0)
                throw new AttemptValidationException($"condition '{name}': pass only the package name; the server reads the version.");

            switch (EnvironmentKeys.Resolve(name, environment))
            {
                case EnvironmentKeys.Found found:
                    result[found.Key] = environment[found.Key];
                    break;
                case EnvironmentKeys.Ambiguous ambiguous:
                    throw new AttemptValidationException(
                        $"condition '{name}' is in more than one ecosystem; use {string.Join(" or ", ambiguous.Keys)}.");
                case var _ when environment.TimedOut.Contains(name):
                    throw new AttemptValidationException($"condition '{name}': its version command did not answer in time; try again or leave it out.");
                default:
                    var closest = Closest(name, environment.Keys, 3);
                    var hint = closest.Count == 0 ? "the project has no packages." : "closest: " + string.Join(", ", closest) + ".";
                    throw new AttemptValidationException($"condition '{name}' is not in this project; {hint}");
            }
        }
        return result;
    }

    private static List<string> Closest(string name, IEnumerable<string> candidates, int take)
    {
        var target = name.ToLowerInvariant();
        return candidates
            // Edit distance relative to length, so a long name that differs by a prefix ranks above a short unrelated one.
            .Select(c => (Name: c, Distance: c.Contains(name, StringComparison.OrdinalIgnoreCase)
                ? -1.0
                : Levenshtein(target, c.ToLowerInvariant()) / (double)Math.Max(target.Length, c.Length)))
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(take)
            .Select(x => x.Name)
            .ToList();
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }
        return prev[b.Length];
    }
}
