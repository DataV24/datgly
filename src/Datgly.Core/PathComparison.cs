namespace Datgly.Core;

/// <summary>
/// How Datgly compares file paths. The one place that decides it: Windows ignores case, Linux does not.
/// macOS ignores case by default; decide here when it is supported.
/// </summary>
public static class PathComparison
{
    public static bool IgnoresCase => OperatingSystem.IsWindows();

    public static StringComparison Comparison => IgnoresCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer => IgnoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool Same(string? a, string? b) => string.Equals(a, b, Comparison);
}
