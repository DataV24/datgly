using System.Text.RegularExpressions;

namespace AttemptMemory.Core;

/// <summary>Rejects records that look like they hold secrets and hides the user's home folder.</summary>
public static partial class SecretFilter
{
    // Password=/Pwd= ignore case (connection strings vary); the token prefixes are case-sensitive and must start a word,
    // so "task-..." or "the bearer of" are not flagged.
    [GeneratedRegex(@"(?<kind>(?i:password=|pwd=))|(?<![A-Za-z0-9])(?<kind>Bearer )[A-Za-z0-9]|(?<![A-Za-z0-9])(?<kind>ghp_|github_pat_)[A-Za-z0-9]|(?<![A-Za-z0-9])(?<kind>sk-)[A-Za-z0-9_\-]{20,}|(?<![A-Za-z0-9])(?<kind>AKIA)|(?<kind>-----BEGIN)")]
    private static partial Regex SecretPattern();

    /// <summary>Throws if any text field contains something that looks like a secret. The secret itself is never echoed.</summary>
    public static void Check(AttemptRecord record)
    {
        foreach (var (field, value) in Texts(record))
        {
            var match = SecretPattern().Match(value);
            if (match.Success)
                throw new AttemptValidationException(
                    $"rejected: {field} looks like it contains a secret ({match.Groups["kind"].Value.Trim()}). Remove it and log again.");
        }
    }

    public static bool ContainsSecret(string text) => SecretPattern().IsMatch(text);

    /// <summary>Replaces the user's home folder with ~ in every text field.</summary>
    public static AttemptRecord RedactHome(AttemptRecord record, string? homePath = null)
    {
        homePath ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(homePath))
            return record;

        string R(string s) => RedactHome(s, homePath);
        return record with
        {
            Goal = R(record.Goal),
            Attempt = R(record.Attempt),
            Cause = R(record.Cause),
            Files = record.Files.Select(R).ToList(),
            Conditions = record.Conditions.ToDictionary(kv => R(kv.Key), kv => R(kv.Value), StringComparer.OrdinalIgnoreCase),
        };
    }

    public static string RedactHome(string text, string homePath)
    {
        var trimmed = homePath.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
            return text;
        var alt = trimmed.Replace('\\', '/');
        var result = text.Replace(trimmed, "~", StringComparison.OrdinalIgnoreCase);
        return alt == trimmed ? result : result.Replace(alt, "~", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<(string Field, string Value)> Texts(AttemptRecord r)
    {
        yield return ("goal", r.Goal);
        yield return ("attempt", r.Attempt);
        yield return ("cause", r.Cause);
        foreach (var (k, v) in r.Conditions)
        {
            yield return ("conditions", k);
            yield return ("conditions", v);
        }
        foreach (var f in r.Files)
            yield return ("files", f);
        if (r.Confirms is not null) yield return ("confirms", r.Confirms);
        if (r.Replaces is not null) yield return ("replaces", r.Replaces);
    }
}
