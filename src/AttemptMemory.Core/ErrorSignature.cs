using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace AttemptMemory.Core;

/// <summary>A short, stable fingerprint of an error message, independent of paths, line numbers and, when codes exist, language.</summary>
public static partial class ErrorSignature
{
    // C:\dir\file.cs, \\server\share\x, /home/u/file.cs, src/Data/File.cs
    [GeneratedRegex(@"(?:[A-Za-z]:[\\/]|\\\\)[^\s""'<>|*?:]*|(?<![\w.])/(?:[\w.\-~@+]+/)+[\w.\-~@+]*|(?:[\w.\-]+[\\/])+[\w\-]+\.\w+")]
    private static partial Regex PathPattern();

    // (42,17)  :line 42  line 42  línea 42  :42:17
    [GeneratedRegex(@"\(\d+,\d+\)|:\s*line\s+\d+|\b(?:line|l[ií]nea)\s+\d+|:\d+(?::\d+)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex LinePattern();

    // NETSDK1168, CS0246, MSB3027 | 0x8007000B | Error 5
    [GeneratedRegex(@"\b[A-Z]{2,}\d{3,}\b|\b0x[0-9A-Fa-f]{4,}\b|\b(?:[Ee]rror|ERROR)\s+\d+\b")]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"\b(?:[A-Za-z_]\w*\.)*[A-Za-z_]\w*Exception\b")]
    private static partial Regex ExceptionPattern();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Create(string errorText)
    {
        var text = StripLocations(errorText ?? "");

        var codes = CodePattern().Matches(text)
            .Select(m => Spaces().Replace(m.Value, " ").ToUpperInvariant())
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        string basis;
        if (codes.Count > 0)
        {
            var exception = ExceptionPattern().Match(text);
            basis = (exception.Success ? exception.Value : "") + "|" + string.Join("|", codes);
        }
        else
        {
            basis = Spaces().Replace(Digits().Replace(text.ToLowerInvariant(), "<n>"), " ").Trim();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(basis));
        return Convert.ToHexStringLower(hash)[..12];
    }

    /// <summary>Removes file paths and line numbers.</summary>
    public static string StripLocations(string text) =>
        LinePattern().Replace(PathPattern().Replace(text, " "), " ");
}
