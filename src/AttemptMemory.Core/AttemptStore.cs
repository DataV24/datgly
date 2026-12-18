using System.Text.Json;
using System.Text.Json.Serialization;

namespace AttemptMemory.Core;

/// <summary>One JSON file per record under .attempts/records. Records are only ever added: never edited or deleted.</summary>
public sealed class AttemptStore
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly TextWriter _warnings;

    public AttemptStore(string projectRoot, TextWriter? warnings = null)
    {
        ProjectRoot = projectRoot;
        RecordsDirectory = Path.Combine(projectRoot, ".attempts", "records");
        _warnings = warnings ?? Console.Error;
    }

    public string ProjectRoot { get; }
    public string RecordsDirectory { get; }

    public void Save(AttemptRecord record)
    {
        Directory.CreateDirectory(RecordsDirectory);
        var final = Path.Combine(RecordsDirectory, record.Id + ".json");
        if (File.Exists(final))
            throw new InvalidOperationException($"record {record.Id} already exists; records are never edited.");

        var temp = Path.Combine(RecordsDirectory, $".{record.Id}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(record, JsonOptions));
            File.Move(temp, final, overwrite: false);
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    /// <summary>Loads every readable record. Damaged files are skipped with a warning on stderr.</summary>
    public List<AttemptRecord> LoadAll()
    {
        var records = new List<AttemptRecord>();
        if (!Directory.Exists(RecordsDirectory))
            return records;

        foreach (var file in Directory.EnumerateFiles(RecordsDirectory, "*.json"))
        {
            try
            {
                var record = JsonSerializer.Deserialize<AttemptRecord>(File.ReadAllText(file), JsonOptions);
                if (record is null || string.IsNullOrWhiteSpace(record.Id))
                    throw new JsonException("empty record or missing id");
                records.Add(record);
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
            {
                _warnings.WriteLine($"warning: skipped damaged record {Path.GetFileName(file)}: {ex.Message}");
            }
        }
        return records;
    }

    /// <summary>Turns the last 8 characters of an Id (or a full Id) into the full Id.</summary>
    public string ResolveShortId(string shortId)
    {
        var key = (shortId ?? "").Trim().Trim('[', ']');
        if (key.Length < 8)
            throw new AttemptValidationException($"'{key}' is too short; pass the 8-character id shown by find_attempts.");

        var matches = LoadAll()
            .Where(r => r.Id.EndsWith(key, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Id)
            .Distinct()
            .ToList();

        return matches.Count switch
        {
            0 => throw new AttemptValidationException($"no record matches '{key}'."),
            1 => matches[0],
            _ => throw new AttemptValidationException($"'{key}' matches {matches.Count} records; pass the full id."),
        };
    }
}
