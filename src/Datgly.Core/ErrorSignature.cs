using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Datgly.Core;

/// <summary>
/// The signature of an error and whether it is generic. A generic signature comes from codes alone (no exception
/// name, no quoted identifier), so two unrelated errors can share it; search asks for a word in common before using it.
/// </summary>
public sealed record ErrorFingerprint(string Signature, bool IsGeneric);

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

    // 'Foo', "react-dom", `x`, ‘Foo’, “Foo”, «Foo». Only one token with no spaces: identifiers, module and package names
    // are not translated, while quoted prose ('database is locked', 'dotnet workload restore') may be.
    [GeneratedRegex(@"['‘’`](?<id>[^'‘’`\s]{1,100})['‘’`]|[""“”«»](?<id>[^""“”«»\s]{1,100})[""“”«»]")]
    private static partial Regex QuotedIdentifierPattern();

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static string Create(string errorText) => Analyze(errorText).Signature;

    /// <summary>
    /// With codes, the signature is the exception name, the codes and the quoted identifiers, so it does not depend on
    /// the language of the message but two CS0246 for different types differ. Without codes it is the whole text.
    /// </summary>
    public static ErrorFingerprint Analyze(string errorText)
    {
        var text = StripLocations(errorText ?? "");

        var codes = CodePattern().Matches(text)
            .Select(m => Spaces().Replace(m.Value, " ").ToUpperInvariant())
            .Distinct()
            .Order(StringComparer.Ordinal)
            .ToList();

        string basis;
        var generic = false;
        if (codes.Count > 0)
        {
            var exception = ExceptionPattern().Match(text);
            var identifiers = QuotedIdentifiers(text);
            basis = (exception.Success ? exception.Value : "") + "|" + string.Join("|", codes);
            // Errors with no identifiers keep the signature they always had.
            if (identifiers.Count > 0)
                basis += "|ids:" + string.Join("|", identifiers);
            generic = !exception.Success && identifiers.Count == 0;
        }
        else
        {
            basis = Spaces().Replace(Digits().Replace(text.ToLowerInvariant(), "<n>"), " ").Trim();
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(basis));
        return new ErrorFingerprint(Convert.ToHexStringLower(hash)[..12], generic);
    }

    /// <summary>Distinct quoted single-token names in the text (case kept), sorted.</summary>
    public static List<string> QuotedIdentifiers(string text) =>
        QuotedIdentifierPattern().Matches(text)
            .Select(m => m.Groups["id"].Value.Trim('.', ',', ';', ':'))
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>Removes error codes such as CS0246 or 0x8007000B, so they do not count as a shared word.</summary>
    public static string StripCodes(string text) => CodePattern().Replace(text, " ");

    /// <summary>Removes file paths and line numbers.</summary>
    public static string StripLocations(string text) =>
        StripLineNumbers(PathPattern().Replace(text, " "));

    public static string StripLineNumbers(string text) => LinePattern().Replace(text, " ");
}
