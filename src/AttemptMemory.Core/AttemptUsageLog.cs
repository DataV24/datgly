using System.Text.Json;

namespace AttemptMemory.Core;

/// <summary>A record a hook showed, with its error signature (null when it has none).</summary>
public sealed record ShownRecord(string Id, string? Signature);

/// <summary>
/// One line of .attempts/usage.jsonl. Hooks also write the session, the signature of the failure (hook-failure)
/// and the records they showed, so --stats can tell whether a warning was followed by the same failure.
/// Older lines have none of these and still read.
/// </summary>
public sealed record UsageEntry(DateTimeOffset Time, string Tool, string Query, int Results, int ResponseChars, bool Ok,
    string? Session = null, string? Signature = null, IReadOnlyList<ShownRecord>? Shown = null);

/// <summary>Appends one line per tool call to .attempts/usage.jsonl. Logging never breaks a tool: failures only warn on stderr.</summary>
public sealed class AttemptUsageLog
{
    public const int MaxQuery = 120;
    public const string SecretPlaceholder = "[hidden: looked like a secret]";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Lines without hook data stay as short as before.
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
    private static readonly Lock WriteLock = new();

    private readonly TextWriter _warnings;
    private readonly string _homePath;

    public AttemptUsageLog(string projectRoot, TextWriter? warnings = null, string? homePath = null)
    {
        FilePath = Path.Combine(projectRoot, ".attempts", "usage.jsonl");
        _warnings = warnings ?? Console.Error;
        _homePath = homePath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    }

    public string FilePath { get; }

    /// <summary>Records a call. <paramref name="response"/> is what the tool returned, or the rejection message.</summary>
    public void Record(string tool, string? query, string response, bool ok) => Record(tool, query, response, ok, null, null, null);

    /// <summary>Records a hook call with its session, the failure signature and the records shown.</summary>
    public void Record(string tool, string? query, string response, bool ok, string? session, string? signature, IReadOnlyList<AttemptRecord>? shown)
    {
        try
        {
            var entry = new UsageEntry(DateTimeOffset.UtcNow, tool, CleanQuery(query), CountResults(response, ok), response.Length, ok,
                string.IsNullOrEmpty(session) ? null : session,
                signature,
                shown is null || shown.Count == 0 ? null : shown.Select(r => new ShownRecord(r.Id, r.ErrorSignature)).ToList());
            var line = JsonSerializer.Serialize(entry, JsonOptions) + "\n";
            lock (WriteLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                File.AppendAllText(FilePath, line);
            }
        }
        catch (Exception ex)
        {
            _warnings.WriteLine($"warning: could not write usage log: {ex.Message}");
        }
    }

    /// <summary>Lines returned; 0 for "0 attempts." and for rejections.</summary>
    public static int CountResults(string response, bool ok)
    {
        if (!ok || string.IsNullOrWhiteSpace(response) || response.Trim() == AttemptSearch.NoResults)
            return 0;
        return response.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>Reads every readable entry. Damaged lines are skipped with a warning.</summary>
    public List<UsageEntry> ReadAll()
    {
        var entries = new List<UsageEntry>();
        if (!File.Exists(FilePath))
            return entries;

        var number = 0;
        foreach (var line in File.ReadLines(FilePath))
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                var entry = JsonSerializer.Deserialize<UsageEntry>(line, JsonOptions);
                if (entry is not null)
                    entries.Add(entry);
            }
            catch (JsonException ex)
            {
                _warnings.WriteLine($"warning: skipped damaged usage line {number}: {ex.Message}");
            }
        }
        return entries;
    }

    private string CleanQuery(string? query)
    {
        var text = string.Join(' ', (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (SecretFilter.ContainsSecret(text))
            return SecretPlaceholder;
        if (!string.IsNullOrWhiteSpace(_homePath))
            text = SecretFilter.RedactHome(text, _homePath);
        return text.Length <= MaxQuery ? text : text[..MaxQuery];
    }
}
