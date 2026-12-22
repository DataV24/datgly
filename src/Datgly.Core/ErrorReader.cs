using System.Text.RegularExpressions;

namespace Datgly.Core;

public enum ErrorClarity
{
    /// <summary>Nothing was printed, except perhaps "Exit code N".</summary>
    Empty,

    /// <summary>There is output, but none of it is an error (a version number, a file list, a "Failed: 0" summary).</summary>
    NoError,

    /// <summary>The only messages are compiler or package warnings.</summary>
    OnlyWarnings,

    /// <summary>It says that something failed but not what ("Some tests failed."): unrelated failures share that text.</summary>
    Vague,

    /// <summary>The excerpt names the error.</summary>
    Clear,
}

/// <summary>What a failed command's output says went wrong. The excerpt is empty unless the clarity is Clear or Vague.</summary>
public sealed record ErrorReading(ErrorClarity Clarity, string Excerpt)
{
    public string FirstLine => Excerpt.Split('\n')[0];
}

/// <summary>
/// Finds the lines that name the error in the output of a failed command. Lines in the format of an error
/// (error CS0246:, FooException:, [FAIL]) win over lines that only contain a word such as "failed", so a source
/// file or a list printed by the same command does not hide the real error.
/// </summary>
public static partial class ErrorReader
{
    /// <summary>A long build log would make the signature unstable and the keyword search match almost anything.</summary>
    public const int MaxLines = 5;

    // A PowerShell message is wrapped to the width of the console.
    private const int MaxWrappedLines = 6;

    private const RegexOptions Ignore = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    // "Exit code 1" says nothing about the error.
    [GeneratedRegex(@"^exit code\s+-?\d+$", Ignore)]
    private static partial Regex ExitCodeLine();

    // The parts of a Windows PowerShell error record that are never translated.
    [GeneratedRegex(@"^\+\s*CategoryInfo\s*:")]
    private static partial Regex CategoryInfo();

    [GeneratedRegex(@"^\+\s*FullyQualifiedErrorId\s*:\s*NativeCommandError")]
    private static partial Regex NativeCommandError();

    // At line:1 char:5 | En línea: 1 Carácter: 5 | At C:\x.ps1:3 char:5
    [GeneratedRegex(@":\s*\d+\s+\S+:\s*\d+$")]
    private static partial Regex PositionLine();

    // "flutter : 1 issue found.", "C:\x.ps1 : message"
    [GeneratedRegex(@"^(?:[A-Za-z]:)?[^\s:]+ : (?<message>.+)$")]
    private static partial Regex CommandPrefix();

    // "> " marks a match of Select-String -Context; "[161 ms]" is how long a test took.
    [GeneratedRegex(@"^>\s+|\s*\[(?:<\s*)?\d[\d.,]*\s*(?:ms|s|m|min|h)(?:\s+\d+\s*(?:ms|s))?\]$")]
    private static partial Regex Decoration();

    // A title whose message is on the next line: dotnet test, or an ASP.NET Core log entry.
    [GeneratedRegex(@"^(?:error message|mensaje de error|errors?|errores)\s*:$|^(?:fail|crit): [\w.]+\[\d+\]$", Ignore)]
    private static partial Regex Title();

    [GeneratedRegex(@"^(?:stack trace|seguimiento de la pila)\s*:$", Ignore)]
    private static partial Regex StackTitle();

    // Failed: 0 | Con error: 0 | 0 Error(s) | No issues found
    [GeneratedRegex(@"\b(?:con error|errors?|errores|failed|failures?)\s*[:=]\s*0\b|\b(?:0|no)\s+(?:errors?\b(?:\(s\))?|errores\b|failed\b|failures?\b|failing\b|issues?\b)", Ignore)]
    private static partial Regex ZeroCount();

    // x.csproj : warning NU1903: ... | warning: ... | npm warn ...
    [GeneratedRegex(@"(?:^|[\s:])(?:warning|advertencia)(?:\s+[A-Z]+\d+)?\s*:|^npm warn\b", Ignore)]
    private static partial Regex Warning();

    // dart analyze fails for these too:  info - Unused import: 'x' - lib\a.dart:5:8 - unused_import
    [GeneratedRegex(@"^(?:info|warning)\s+[-•]\s.+\s[-•]\s", Ignore)]
    private static partial Regex AnalyzerIssue();

    [GeneratedRegex(@"\bsome tests failed\.?$|^test failed\. see exception logs above\.?$|^(?:build failed|error al compilar)\.?$|^(?:failed|con error)!\s+-\s|^\d+\s+(?:errors?(?:\(s\))?|errores)$|^\d+ issues? found\b|\bfailed with exit code -?\d+\.?$|\bcompleted with exit code -?\d+\.?$", Ignore)]
    private static partial Regex VagueLine();

    // error CS0246: | error: NU1202: | error[E0425]: | fatal: | error - (dart). "Con error: 3, ..." is a count, not an error.
    [GeneratedRegex(@"(?:^|[\s:])(?:error|fatal|panic)(?:\s+[A-Z]+\d+|\[\w+\])?\s*:\s*(?!\d+\s*(?:,|$))\S|^error\s+[-•]\s", Ignore)]
    private static partial Regex ToolError();

    [GeneratedRegex(@"[;{}]$|^(?://|/\*|\*|#|<\w)|^(?:await|throw|expect)\b.*\(")]
    private static partial Regex SourceCode();

    // System.FooException: ... | ApiException(409: ...) | TypeError: ... | ---> FooException: ...
    [GeneratedRegex(@"^(?:--->\s*)?(?:unhandled exception[.:]\s*|uncaught\s+)?[\w.]*(?:Exception|Error)\b(?:\s*\(\w+\))?\s*[:(]", Ignore)]
    private static partial Regex ExceptionLine();

    // bash: foo: command not found | ls: cannot access ... | Python was not found; ...
    [GeneratedRegex(@"^[^\s:]+: .*\b(?:not found|no such file|permission denied|cannot|unexpected)\b|\bwas not found[;.]|\bis not recognized as\b|\bno se reconoce como\b", Ignore)]
    private static partial Regex SystemError();

    [GeneratedRegex(@"^(?:con error|failed)\s+[\w.]+|\[FAIL\]|\[E\]$|^--- FAIL:|\(\) Failure\b|^npm (?:err!|error)\s", Ignore)]
    private static partial Regex TestOrPackageError();

    [GeneratedRegex(@"\b(?:errors?|errores|exception|excepción|failed|failure|failures|falló|fallo|fatal|not found|denied|denegado|cannot|can't|could not|couldn't|unable to|no such|unexpected|invalid|not recognized|no se (?:puede|pudo|encontró|encuentra)|no existe|does not exist|refused|timed out|did not|aborted|killed|segmentation fault|is locked|unsupported)\b", Ignore)]
    private static partial Regex ErrorWord();

    public static ErrorReading Read(string? output)
    {
        var raw = (output ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !ExitCodeLine().IsMatch(l)).ToList();
        if (raw.Count == 0)
            return new ErrorReading(ErrorClarity.Empty, "");

        List<string> errors = [], issues = [], maybe = [], vague = [];
        var warnings = false;
        var afterTitle = false;
        foreach (var (text, isError) in UnwrapPowerShell(raw))
        {
            var line = Decoration().Replace(text, "");
            if (Title().IsMatch(line))
            {
                afterTitle = true;
                continue;
            }
            var titled = afterTitle && !StackTitle().IsMatch(line);
            afterTitle = false;

            var counted = ZeroCount().Replace(line, " ");
            if (isError || titled)
                errors.Add(line);
            else if (AnalyzerIssue().IsMatch(line))
                issues.Add(line);
            else if (VagueLine().IsMatch(counted))
                vague.Add(line);
            else if (ToolError().IsMatch(counted))
                errors.Add(line);
            else if (Warning().IsMatch(line))
                warnings = true;
            else if (SourceCode().IsMatch(line))
                continue;
            else if (ExceptionLine().IsMatch(counted) || SystemError().IsMatch(counted) || TestOrPackageError().IsMatch(counted))
                errors.Add(line);
            // Without paths: a file called error_page.dart is not an error.
            else if (ErrorWord().IsMatch(ErrorSignature.StripLocations(counted)))
                maybe.Add(line);
        }

        foreach (var lines in new[] { errors, issues, maybe })
            if (lines.Count > 0)
                return new ErrorReading(ErrorClarity.Clear, Join(lines));
        if (vague.Count > 0)
            return new ErrorReading(ErrorClarity.Vague, Join(vague));
        return new ErrorReading(warnings ? ErrorClarity.OnlyWarnings : ErrorClarity.NoError, "");
    }

    /// <summary>
    /// What to sign or search for an error that the agent passed: the same lines the hook reads, or all of it when no
    /// line stands out (the agent may have copied only the message).
    /// </summary>
    public static string? Relevant(string? error) => Read(error) is { Clarity: ErrorClarity.Clear } reading ? reading.Excerpt : error;

    private static string Join(List<string> lines) => string.Join('\n', lines.Distinct(StringComparer.Ordinal).Take(MaxLines));

    /// <summary>
    /// Windows PowerShell prints a message, the position and lines that start with "+". Keeps only the message, in one
    /// line and without the command's name. With 2>&amp;1 it also wraps whatever a program writes to stderr
    /// (NativeCommandError), so that text is not an error by itself; any other record is.
    /// </summary>
    private static List<(string Text, bool IsError)> UnwrapPowerShell(List<string> lines)
    {
        var result = new List<(string Text, bool IsError)>();
        // Where the lines that may belong to the next message start in the result.
        var floor = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (!IsPlusLine(lines[i]))
            {
                result.Add((lines[i], false));
                continue;
            }
            if (!CategoryInfo().IsMatch(lines[i]))
                continue;

            if (result.Count - floor >= 2 && PositionLine().IsMatch(result[^1].Text))
            {
                result.RemoveAt(result.Count - 1);
                var first = Math.Max(floor, result.Count - MaxWrappedLines);
                var start = result.FindLastIndex(result.Count - 1, result.Count - first, l => CommandPrefix().IsMatch(l.Text));
                if (start < 0)
                    start = result.Count - 1;
                var message = string.Join(' ', result.Skip(start).Select(l => l.Text));
                var prefix = CommandPrefix().Match(message);
                var native = i + 1 < lines.Count && NativeCommandError().IsMatch(lines[i + 1]);
                result.RemoveRange(start, result.Count - start);
                result.Add((prefix.Success ? prefix.Groups["message"].Value : message, !native));
            }
            floor = result.Count;
        }
        return result;
    }

    private static bool IsPlusLine(string line) => line[0] == '+' && (line.Length == 1 || char.IsWhiteSpace(line[1]));
}
