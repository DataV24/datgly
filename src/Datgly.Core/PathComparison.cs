namespace Datgly.Core;

/// <summary>
/// How Datgly compares file paths. The one place that decides it: Windows and macOS ignore case (macOS unless the
/// disk was formatted otherwise), Linux does not.
/// </summary>
public static class PathComparison
{
    public static bool IgnoresCase => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public static StringComparison Comparison => IgnoresCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static StringComparer Comparer => IgnoresCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool Same(string? a, string? b) => string.Equals(a, b, Comparison);
}
