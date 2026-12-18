using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AttemptMemory.Core;

/// <summary>Checks a record that came from someone else. Others' records are hints, so anything odd is dropped.</summary>
public static partial class ForeignRecordValidator
{
    public const int MaxBytes = 16 * 1024;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^[0-9a-f]{12}$")]
    private static partial Regex SignaturePattern();

    /// <summary>Returns the cleaned record, or null with the reason it was dropped.</summary>
    public static AttemptRecord? Validate(string json, string expectedFileName, out string? reason)
    {
        reason = null;
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            reason = $"larger than {MaxBytes / 1024} KB";
            return null;
        }

        AttemptRecord? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<AttemptRecord>(json, AttemptStore.JsonOptions);
        }
        catch (JsonException ex)
        {
            reason = "invalid JSON: " + ex.Message;
            return null;
        }
        if (parsed is null)
        {
            reason = "empty record";
            return null;
        }

        // The Id becomes a file name, so it must be exactly what log_attempt produces.
        if (!IdPattern().IsMatch(parsed.Id ?? ""))
        {
            reason = "id is not 32 lowercase hex characters";
            return null;
        }
        if (!string.Equals(expectedFileName, parsed.Id + ".json", StringComparison.Ordinal))
        {
            reason = "file name does not match id";
            return null;
        }
        if (!Enum.IsDefined(parsed.Outcome))
        {
            reason = "invalid outcome";
            return null;
        }
        if (parsed.ErrorSignature is not null && !SignaturePattern().IsMatch(parsed.ErrorSignature))
        {
            reason = "invalid error signature";
            return null;
        }
        if ((parsed.Confirms is not null && !IdPattern().IsMatch(parsed.Confirms)) ||
            (parsed.Replaces is not null && !IdPattern().IsMatch(parsed.Replaces)))
        {
            reason = "invalid confirms or replaces";
            return null;
        }

        var record = parsed with
        {
            Goal = Clean(parsed.Goal),
            Attempt = Clean(parsed.Attempt),
            Cause = Clean(parsed.Cause),
            Author = string.IsNullOrWhiteSpace(Clean(parsed.Author)) ? "unknown" : Clean(parsed.Author),
            Commit = parsed.Commit is null ? null : Clean(parsed.Commit),
            Conditions = (parsed.Conditions ?? []).ToDictionary(kv => Clean(kv.Key), kv => Clean(kv.Value), StringComparer.OrdinalIgnoreCase),
            Files = (parsed.Files ?? []).Select(Clean).ToList(),
        };

        try
        {
            record.Validate();
            SecretFilter.Check(record);
            if (record.Author.Length > 100 || (record.Commit?.Length ?? 0) > 64)
                throw new AttemptValidationException("author or commit too long.");
            if (record.Conditions.Any(kv => kv.Key.Length > 200 || kv.Value.Length > 200) || record.Files.Any(f => f.Length > 300))
                throw new AttemptValidationException("condition or file too long.");
        }
        catch (AttemptValidationException ex)
        {
            reason = ex.Message;
            return null;
        }
        return record;
    }

    /// <summary>Removes control characters (newlines and tabs become spaces) and trims.</summary>
    public static string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is '\n' or '\r' or '\t')
                sb.Append(' ');
            else if (!char.IsControl(c) && c is not ('\u200B' or '\u200E' or '\u200F' or '\u202A' or '\u202B' or '\u202C' or '\u202D' or '\u202E' or '\u2066' or '\u2067' or '\u2068' or '\u2069'))
                sb.Append(c);
        }
        return sb.ToString().Trim();
    }
}
