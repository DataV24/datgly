using System.Text.Json;
using System.Text.Json.Serialization;

namespace Datgly.Core.Install;

/// <summary>Where Datgly keeps its own files: %USERPROFILE%\.datgly\, or DATGLY_HOME if it is set.</summary>
public sealed record DatglyPaths(string Home)
{
    public const string HomeVariable = "DATGLY_HOME";

    public static DatglyPaths Default()
    {
        var home = Environment.GetEnvironmentVariable(HomeVariable);
        if (string.IsNullOrWhiteSpace(home))
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".datgly");
        return new DatglyPaths(Path.GetFullPath(home));
    }

    public string Bin => Path.Combine(Home, "bin");

    public string ProjectsFile => Path.Combine(Home, "projects.json");

    /// <summary>AttemptMemory, the old name, lived next to it in .attemptmemory.</summary>
    public string LegacyHome => Path.Combine(Path.GetDirectoryName(Home)!, ".attemptmemory");

    public string LegacyProjectsFile => Path.Combine(LegacyHome, "projects.json");
}

/// <summary>One installed project and what install changed in it.</summary>
public sealed class ProjectEntry
{
    [JsonPropertyName("path")] public string Path { get; set; } = "";
    [JsonPropertyName("gitRoot")] public string? GitRoot { get; set; }
    [JsonPropertyName("createdClaudeDir")] public bool CreatedClaudeDir { get; set; }
    /// <summary>"local" (claude mcp add) or "file" (.mcp.json, for machines without the claude command).</summary>
    [JsonPropertyName("mcp")] public string? Mcp { get; set; }
    [JsonPropertyName("settings")] public FileRecord Settings { get; set; } = new();
    [JsonPropertyName("exclude")] public ExcludeRecord? Exclude { get; set; }
    [JsonPropertyName("claudeLocal")] public FileRecord? ClaudeLocal { get; set; }
    /// <summary>Only in entries of early AttemptMemory versions, which wrote the rule in CLAUDE.md.</summary>
    [JsonPropertyName("claudeMd")] public FileRecord? ClaudeMd { get; set; }
    [JsonPropertyName("mcpJson")] public FileRecord? McpJson { get; set; }
}

/// <summary>The list of installed projects (projects.json).</summary>
public static class ProjectList
{
    private sealed class FileShape
    {
        [JsonPropertyName("projects")] public List<ProjectEntry?>? Projects { get; set; }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static List<ProjectEntry> Read(string file)
    {
        if (!File.Exists(file)) return [];
        try
        {
            var data = JsonSerializer.Deserialize<FileShape>(File.ReadAllText(file), Options);
            return data?.Projects?.Where(p => p is not null && p.Path.Length > 0).Select(p => p!).ToList() ?? [];
        }
        catch (JsonException ex)
        {
            throw new InstallException($"{file} is not valid JSON: {ex.Message}");
        }
    }

    public static void Save(string file, IEnumerable<ProjectEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(new FileShape { Projects = entries.Select(e => (ProjectEntry?)e).ToList() }, Options) + "\n", TrackedFiles.Utf8);
        File.Move(temp, file, overwrite: true);
    }

    public static ProjectEntry? Find(IEnumerable<ProjectEntry> entries, string path) =>
        entries.FirstOrDefault(e => string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A problem found before changing anything, or one that stops install or uninstall.</summary>
public sealed class InstallException(string message) : Exception(message);
