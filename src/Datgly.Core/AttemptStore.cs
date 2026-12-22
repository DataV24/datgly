using System.Text.Json;
using System.Text.Json.Serialization;

namespace Datgly.Core;

/// <summary>A record as search sees it: mine (Source null) or fetched from a source.</summary>
public sealed record SearchRecord(AttemptRecord Record, string? Source = null)
{
    public bool IsForeign => Source is not null;
}

/// <summary>
/// One JSON file per record. Mine live in .attempts/records, others' in .attempts/remote/&lt;source&gt;.
/// Records are only ever added: never edited or deleted.
/// </summary>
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
        AttemptsDirectory = Path.Combine(projectRoot, ".attempts");
        RecordsDirectory = Path.Combine(AttemptsDirectory, "records");
        RemoteDirectory = Path.Combine(AttemptsDirectory, "remote");
        _warnings = warnings ?? Console.Error;
    }

    public string ProjectRoot { get; }
    public string AttemptsDirectory { get; }
    public string RecordsDirectory { get; }
    public string RemoteDirectory { get; }

    public string RecordPath(string id) => Path.Combine(RecordsDirectory, id + ".json");

    public void Save(AttemptRecord record)
    {
        if (!TrySaveTo(RecordsDirectory, record))
            throw new InvalidOperationException($"record {record.Id} already exists; records are never edited.");
    }

    /// <summary>Saves a fetched record under remote/&lt;source&gt;. Returns false if it is already there.</summary>
    public bool SaveRemote(string source, AttemptRecord record) =>
        TrySaveTo(Path.Combine(RemoteDirectory, source), record);

    public int CountRemote(string source)
    {
        var directory = Path.Combine(RemoteDirectory, source);
        return Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.json").Count() : 0;
    }

    public bool HasRemote(string source, string id) => File.Exists(Path.Combine(RemoteDirectory, source, id + ".json"));

    /// <summary>Loads my records. Damaged files are skipped with a warning on stderr.</summary>
    public List<AttemptRecord> LoadAll() => LoadFrom(RecordsDirectory);

    /// <summary>Loads others' records, tagged with their source.</summary>
    public List<SearchRecord> LoadRemote()
    {
        var result = new List<SearchRecord>();
        if (!Directory.Exists(RemoteDirectory))
            return result;
        foreach (var dir in Directory.GetDirectories(RemoteDirectory).Order(StringComparer.Ordinal))
        {
            var source = Path.GetFileName(dir);
            result.AddRange(LoadFrom(dir).Select(r => new SearchRecord(r, source)));
        }
        return result;
    }

    /// <summary>Mine first, then others' records whose Id I do not already have.</summary>
    public List<SearchRecord> LoadForSearch()
    {
        var mine = LoadAll().Select(r => new SearchRecord(r)).ToList();
        var seen = mine.Select(r => r.Record.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var r in LoadRemote())
            if (seen.Add(r.Record.Id))
                mine.Add(r);
        return mine;
    }

    /// <summary>Turns the last 8 characters of an Id (or a full Id) into the full Id. Looks at mine and fetched records.</summary>
    public string ResolveShortId(string shortId)
    {
        var key = (shortId ?? "").Trim().Trim('[', ']');
        if (key.Length < 8)
            throw new AttemptValidationException($"'{key}' is too short; pass the 8-character id shown by find_attempts.");

        var matches = LoadForSearch()
            .Select(r => r.Record.Id)
            .Where(id => id.EndsWith(key, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return matches.Count switch
        {
            0 => throw new AttemptValidationException($"no record matches '{key}'."),
            1 => matches[0],
            _ => throw new AttemptValidationException($"'{key}' matches {matches.Count} records; pass the full id."),
        };
    }

    private static bool TrySaveTo(string directory, AttemptRecord record)
    {
        Directory.CreateDirectory(directory);
        var final = Path.Combine(directory, record.Id + ".json");
        if (File.Exists(final))
            return false;

        var temp = Path.Combine(directory, $".{record.Id}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(record, JsonOptions));
            File.Move(temp, final, overwrite: false);
            return true;
        }
        catch (IOException) when (File.Exists(final))
        {
            return false; // Someone else wrote the same record a moment ago.
        }
        finally
        {
            if (File.Exists(temp))
                File.Delete(temp);
        }
    }

    /// <summary>
    /// Several files at a time: an antivirus looks at each new file the first time it is read, and 1,000 of them one by one
    /// took over 1.5 seconds on Windows.
    /// </summary>
    private List<AttemptRecord> LoadFrom(string directory)
    {
        if (!Directory.Exists(directory))
            return [];

        var files = Directory.GetFiles(directory, "*.json");
        var records = new AttemptRecord?[files.Length];
        var problems = new string?[files.Length];
        void Load(int i)
        {
            try
            {
                var record = JsonSerializer.Deserialize<AttemptRecord>(File.ReadAllText(files[i]), JsonOptions);
                if (record is null || string.IsNullOrWhiteSpace(record.Id))
                    throw new JsonException("empty record or missing id");
                records[i] = record;
            }
            catch (Exception ex) when (ex is JsonException or IOException or NotSupportedException)
            {
                problems[i] = ex.Message;
            }
        }

        // Most projects have a few notes, and those are not worth the threads.
        if (files.Length < 50)
            for (var i = 0; i < files.Length; i++) Load(i);
        else
            Parallel.For(0, files.Length, new ParallelOptions { MaxDegreeOfParallelism = 8 }, Load);

        for (var i = 0; i < files.Length; i++)
            if (problems[i] is { } problem)
                _warnings.WriteLine($"warning: skipped damaged record {Path.GetFileName(files[i])}: {problem}");
        return records.OfType<AttemptRecord>().ToList();
    }
}
