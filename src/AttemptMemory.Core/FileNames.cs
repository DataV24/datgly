using System.Text.RegularExpressions;

namespace AttemptMemory.Core;

/// <summary>Compares file names the way people write them: MigrationService.cs, src/Data/MigrationService.cs and MigrationService are the same.</summary>
public static partial class FileNames
{
    public const int MinStem = 3;

    [GeneratedRegex(@"[\w.\-/\\]+")]
    private static partial Regex Token();

    [GeneratedRegex(@"\.[A-Za-z0-9]{1,8}$")]
    private static partial Regex Extension();

    /// <summary>The file name without folders and without its last extension, in lower case.</summary>
    public static string Stem(string path)
    {
        var name = path.Replace('\\', '/').TrimEnd('/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
            name = name[(slash + 1)..];
        var ext = Extension().Match(name);
        if (ext.Success && ext.Index > 0)
            name = name[..ext.Index];
        return name.ToLowerInvariant();
    }

    /// <summary>
    /// Stems of what looks like a file or a class in the text: words with a folder or an extension, and words that
    /// start with a capital letter (class names). Plain lower-case words are left out, so "data" does not match data.json.
    /// </summary>
    public static HashSet<string> Mentioned(string? text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Token().Matches(text ?? ""))
        {
            var token = m.Value.Trim('.', '-', '/', '\\');
            if (token.Length < MinStem)
                continue;

            var hasPath = token.Contains('/') || token.Contains('\\');
            var hasExtension = Extension().IsMatch(token);
            var classLike = char.IsUpper(token[0]);
            if (!hasPath && !hasExtension && !classLike)
                continue;

            Add(result, Stem(token));
            // TrapLab.Export.CsvExporter names the class CsvExporter.
            var last = token.Replace('\\', '/').Split('/')[^1].Split('.')[^1];
            if (last.Length > 0 && char.IsUpper(last[0]))
                Add(result, last.ToLowerInvariant());
        }
        return result;
    }

    private static void Add(HashSet<string> set, string stem)
    {
        if (stem.Length >= MinStem)
            set.Add(stem);
    }
}
