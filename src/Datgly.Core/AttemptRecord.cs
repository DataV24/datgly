using System.Text.Json.Serialization;

namespace Datgly.Core;

/// <summary>One attempt. Each record is its own JSON file and is never edited.</summary>
public sealed record AttemptRecord
{
    public const int MaxGoal = 120;
    public const int MaxAttempt = 160;
    public const int MaxCause = 200;
    public const int MaxConditions = 5;
    public const int MaxFiles = 5;

    public string Id { get; init; } = Guid.CreateVersion7().ToString("N");
    public string Goal { get; init; } = "";
    public string Attempt { get; init; } = "";
    public AttemptOutcome Outcome { get; init; }
    public string Cause { get; init; } = "";
    public Dictionary<string, string> Conditions { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> Files { get; init; } = [];
    public string? ErrorSignature { get; init; }
    public string? Commit { get; init; }
    public string Author { get; init; } = "unknown";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public string? Confirms { get; init; }
    public string? Replaces { get; init; }

    /// <summary>Last 8 characters of the Id, used in search output and by agents.</summary>
    [JsonIgnore]
    public string ShortId => Id.Length <= 8 ? Id : Id[^8..];

    /// <summary>
    /// About the computer and not about this code: it names no file, and its conditions are only the system or a language
    /// (@os, @sdk, @node...). These notes are shown when a session starts.
    /// </summary>
    [JsonIgnore]
    public bool IsAboutTheSetup =>
        Files.Count == 0 && Conditions.Count > 0
        && Conditions.Keys.All(k => k.Equals(ProjectEnvironment.OsKey, StringComparison.OrdinalIgnoreCase)
            || ProjectEnvironment.LanguageKeys.Contains(k, StringComparer.OrdinalIgnoreCase));

    /// <summary>Throws <see cref="AttemptValidationException"/> naming the first field over its limit.</summary>
    public void Validate()
    {
        Require(nameof(Goal), Goal, MaxGoal);
        Require(nameof(Attempt), Attempt, MaxAttempt);
        Require(nameof(Cause), Cause, MaxCause);

        if (Conditions.Count > MaxConditions)
            throw new AttemptValidationException($"conditions has {Conditions.Count} entries; max is {MaxConditions}.");
        if (Files.Count > MaxFiles)
            throw new AttemptValidationException($"files has {Files.Count} entries; max is {MaxFiles}.");
    }

    private static void Require(string field, string value, int max)
    {
        var name = field.ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(value))
            throw new AttemptValidationException($"{name} is required.");
        if (value.Length > max)
            throw new AttemptValidationException($"{name} is {value.Length} characters; max is {max}.");
    }
}
