using System.Text.Json;
using System.Text.RegularExpressions;

namespace AttemptMemory.Core;

/// <summary>One place to fetch others' records from: a git remote name or URL.</summary>
public sealed record AttemptSource(string Name, string Remote);

/// <summary>Reads .attempts/sources.json. A missing file means no sources.</summary>
public static partial class AttemptSources
{
    [GeneratedRegex("^[A-Za-z0-9_-]{1,40}$")]
    private static partial Regex ValidName();

    public static string FilePath(string projectRoot) => Path.Combine(projectRoot, ".attempts", "sources.json");

    public static List<AttemptSource> Read(string projectRoot, TextWriter? warnings = null)
    {
        warnings ??= Console.Error;
        var path = FilePath(projectRoot);
        if (!File.Exists(path))
            return [];

        List<AttemptSource>? raw;
        try
        {
            raw = JsonSerializer.Deserialize<List<AttemptSource>>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            warnings.WriteLine($"warning: could not read sources.json: {ex.Message}");
            return [];
        }

        var sources = new List<AttemptSource>();
        foreach (var s in raw ?? [])
        {
            // The name becomes a ref name and a folder name, so it is kept to a safe set of characters.
            if (s is null || string.IsNullOrWhiteSpace(s.Name) || !ValidName().IsMatch(s.Name) || string.IsNullOrWhiteSpace(s.Remote))
            {
                warnings.WriteLine($"warning: skipped source '{s?.Name}': name must be letters, digits, - or _, and remote is required.");
                continue;
            }
            if (s.Remote.TrimStart().StartsWith('-'))
            {
                warnings.WriteLine($"warning: skipped source '{s.Name}': remote cannot start with '-'.");
                continue;
            }
            if (sources.Any(x => x.Name.Equals(s.Name, StringComparison.OrdinalIgnoreCase)))
            {
                warnings.WriteLine($"warning: skipped duplicate source '{s.Name}'.");
                continue;
            }
            sources.Add(new AttemptSource(s.Name, s.Remote.Trim()));
        }
        return sources;
    }

    public static bool IsValidName(string name) => ValidName().IsMatch(name);
}
