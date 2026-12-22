using Datgly.Core.Lockfiles;

namespace Datgly.Core;

public enum ConditionStatus
{
    Valid,
    Changed,
    NoConditions,

    /// <summary>Nothing is known to have changed, but a version command did not answer in time.</summary>
    NotMeasured,
}

public sealed record ConditionResult(ConditionStatus Status, IReadOnlyList<string> Changes, IReadOnlyList<string> NotMeasured);

public static class ConditionChecker
{
    /// <summary>Compares the versions a record was logged with against the current environment.</summary>
    public static ConditionResult Evaluate(IReadOnlyDictionary<string, string> conditions, IReadOnlyDictionary<string, string> environment)
    {
        if (conditions.Count == 0)
            return new ConditionResult(ConditionStatus.NoConditions, [], []);

        var changes = new List<string>();
        var notMeasured = new List<string>();
        foreach (var (name, recorded) in conditions)
        {
            var current = EnvironmentKeys.Current(environment, name, recorded);
            if (current is null && environment is MeasuredEnvironment measured && measured.TimedOut.Contains(name))
                notMeasured.Add(name);
            else if (current is null)
                changes.Add($"{name} {recorded}->missing");
            else if (!string.Equals(current, recorded, StringComparison.Ordinal))
                changes.Add($"{name} {recorded}->{current}");
        }

        var status = changes.Count > 0 ? ConditionStatus.Changed
            : notMeasured.Count > 0 ? ConditionStatus.NotMeasured
            : ConditionStatus.Valid;
        return new ConditionResult(status, changes, notMeasured);
    }
}
