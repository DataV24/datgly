namespace Datgly.Tests;

/// <summary>A test that only makes sense on some systems ("windows", "linux", "macos"). Elsewhere it shows as skipped.</summary>
public sealed class FactOnAttribute : FactAttribute
{
    public FactOnAttribute(params string[] systems)
    {
        if (!systems.Any(OperatingSystem.IsOSPlatform))
            Skip = $"Only on {string.Join(" and ", systems)}.";
    }
}
