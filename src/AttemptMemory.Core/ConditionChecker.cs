namespace AttemptMemory.Core;

public enum ConditionStatus
{
    Valid,
    Changed,
    NoConditions,
}

public sealed record ConditionResult(ConditionStatus Status, IReadOnlyList<string> Changes);

public static class ConditionChecker
{
    /// <summary>Compares the versions a record was logged with against the current environment.</summary>
    public static ConditionResult Evaluate(IReadOnlyDictionary<string, string> conditions, IReadOnlyDictionary<string, string> environment)
    {
        if (conditions.Count == 0)
            return new ConditionResult(ConditionStatus.NoConditions, []);

        var changes = new List<string>();
        foreach (var (name, recorded) in conditions)
        {
            var current = Lookup(environment, name);
            if (current is null)
                changes.Add($"{name} {recorded}->missing");
            else if (!string.Equals(current, recorded, StringComparison.Ordinal))
                changes.Add($"{name} {recorded}->{current}");
        }

        return new ConditionResult(changes.Count == 0 ? ConditionStatus.Valid : ConditionStatus.Changed, changes);
    }

    private static string? Lookup(IReadOnlyDictionary<string, string> environment, string name)
    {
        if (environment.TryGetValue(name, out var v))
            return v;
        foreach (var (k, value) in environment)
            if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
                return value;
        return null;
    }
}
