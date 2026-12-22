namespace Datgly.Core;

/// <summary>
/// Which notes did not help before, from what the hooks saw. A note can be wrong at the right versions, and VALID does not
/// tell. In the benchmark the error came back after the note was shown in 16 of 16 runs with a wrong note, and in 5 of 38
/// with a correct one.
/// </summary>
public static class NoteDoubts
{
    /// <summary>
    /// One session is not enough. The agent that finds a note wrong replaces it (16 of 16 in the benchmark), so one that is
    /// still there after its error came back is more likely right, and doubting a right note costs all that it saves.
    /// </summary>
    public const int MinSessions = 2;

    /// <summary>
    /// The records whose error came back, in the same session and agent, after a hook showed them. There must be
    /// <see cref="MinSessions"/> of those sessions, and at least as many as the ones where it did not come back. A session that
    /// already saw it as doubtful says nothing for it: the agent may not have applied it.
    /// <paramref name="except"/> is the current session: it is not over yet.
    /// </summary>
    public static HashSet<string> Find(IEnumerable<UsageEntry> usage, string? except = null)
    {
        var cameBack = new Dictionary<(string Id, string Session, string? Agent), bool>();
        var warned = new HashSet<(string Id, string Session, string? Agent)>();
        foreach (var u in usage.Where(u => !string.IsNullOrEmpty(u.Session) && u.Session != except && u.Shown is { Count: > 0 }).OrderBy(u => u.Time))
        {
            foreach (var s in u.Shown!)
            {
                var key = (s.Id.ToLowerInvariant(), u.Session!, u.Agent);
                if (s.Status == ShownRecord.Doubtful)
                    warned.Add(key);
                // A note with a signature must fail with it; without one, being found again by its words has to do.
                if (!cameBack.TryAdd(key, false) && u.Tool == AttemptHook.FailureTool && (s.Signature is null || s.Signature == u.Signature))
                    cameBack[key] = true;
            }
        }
        return cameBack
            .Where(kv => kv.Value || !warned.Contains(kv.Key))
            .GroupBy(kv => kv.Key.Id)
            .Where(g => g.Count(kv => kv.Value) is >= MinSessions and var bad && bad * 2 >= g.Count())
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The same as a test for one record. The usage log is read only if it is asked.</summary>
    public static Func<AttemptRecord, bool> In(AttemptUsageLog usage, string? except = null)
    {
        var ids = new Lazy<HashSet<string>>(() => Find(usage.ReadAll(), except));
        return r => ids.Value.Contains(r.Id);
    }
}
