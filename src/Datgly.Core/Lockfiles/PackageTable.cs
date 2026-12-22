using System.Text.RegularExpressions;

namespace Datgly.Core.Lockfiles;

/// <summary>Where a package name comes from. A name found in two of them gets a prefix such as npm: or pypi:.</summary>
public enum Ecosystem
{
    NuGet,
    Pub,
    Npm,
    PyPI,
    Cargo,
    Composer,
}

public static partial class Ecosystems
{
    /// <summary>The order used when a name is in several: nuget and pub first, because v0.1 measured only those.</summary>
    public static readonly IReadOnlyList<Ecosystem> Order =
        [Ecosystem.NuGet, Ecosystem.Pub, Ecosystem.Npm, Ecosystem.PyPI, Ecosystem.Cargo, Ecosystem.Composer];

    public static string Prefix(Ecosystem ecosystem) => ecosystem switch
    {
        Ecosystem.NuGet => "nuget",
        Ecosystem.Pub => "pub",
        Ecosystem.Npm => "npm",
        Ecosystem.PyPI => "pypi",
        Ecosystem.Cargo => "cargo",
        Ecosystem.Composer => "composer",
        _ => throw new ArgumentOutOfRangeException(nameof(ecosystem)),
    };

    public static string Key(Ecosystem ecosystem, string name) => Prefix(ecosystem) + ":" + Normalize(ecosystem, name);

    /// <summary>Splits "npm:react" into its ecosystem and name. False for a name without a known prefix.</summary>
    public static bool TrySplit(string key, out Ecosystem ecosystem, out string name)
    {
        ecosystem = default;
        name = "";
        var colon = key.IndexOf(':');
        if (colon <= 0 || colon == key.Length - 1)
            return false;
        var prefix = key[..colon];
        foreach (var e in Order)
        {
            if (string.Equals(Prefix(e), prefix, StringComparison.OrdinalIgnoreCase))
            {
                ecosystem = e;
                name = Normalize(e, key[(colon + 1)..]);
                return true;
            }
        }
        return false;
    }

    public static string Normalize(Ecosystem ecosystem, string name) =>
        ecosystem == Ecosystem.PyPI ? Pep503(name) : name.Trim();

    /// <summary>PEP 503: lower case, and any run of "-", "_" and "." becomes one "-".</summary>
    public static string Pep503(string name) => SeparatorRun().Replace(name.Trim(), "-").ToLowerInvariant();

    [GeneratedRegex("[-_.]+")]
    private static partial Regex SeparatorRun();
}

/// <summary>The measured environment, and which ecosystem each package key came from.</summary>
public sealed class MeasuredEnvironment : Dictionary<string, string>
{
    public MeasuredEnvironment() : base(StringComparer.OrdinalIgnoreCase) { }

    public Dictionary<string, Ecosystem> Origins { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Language keys whose command did not answer in time: their version is unknown, not gone.</summary>
    public HashSet<string> TimedOut { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The project was too big to look through in the time a hook has, so no package version is known.</summary>
    public bool PackagesTimedOut { get; set; }

    /// <summary>True if the version of this key is missing because there was no time to measure it.</summary>
    public bool NotMeasured(string key) => TimedOut.Contains(key) || (PackagesTimedOut && ProjectEnvironment.ComesFromPackageFiles(key));
}

/// <summary>Package versions found while reading the project, grouped by name and ecosystem.</summary>
internal sealed class PackageTable
{
    private readonly Dictionary<string, Dictionary<Ecosystem, SortedSet<string>>> _packages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SortedSet<string>> _global = new(StringComparer.OrdinalIgnoreCase);

    public void Add(Ecosystem ecosystem, string? name, string? version)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
            return;
        name = Ecosystems.Normalize(ecosystem, name);
        if (!_packages.TryGetValue(name, out var byEcosystem))
            _packages[name] = byEcosystem = [];
        if (!byEcosystem.TryGetValue(ecosystem, out var set))
            byEcosystem[ecosystem] = set = new SortedSet<string>(StringComparer.Ordinal);
        set.Add(version.Trim());
    }

    /// <summary>A key that belongs to no ecosystem, such as @framework.</summary>
    public void AddGlobal(string key, string? version)
    {
        if (string.IsNullOrWhiteSpace(version))
            return;
        if (!_global.TryGetValue(key, out var set))
            _global[key] = set = new SortedSet<string>(StringComparer.Ordinal);
        set.Add(version.Trim());
    }

    /// <summary>A name in one ecosystem keeps its plain name; a name in several gets one prefixed key for each.</summary>
    public void WriteTo(MeasuredEnvironment environment)
    {
        foreach (var (key, versions) in _global)
            environment[key] = string.Join(" | ", versions);

        foreach (var (name, byEcosystem) in _packages)
        {
            foreach (var (ecosystem, versions) in byEcosystem)
            {
                var key = byEcosystem.Count == 1 ? name : Ecosystems.Key(ecosystem, name);
                environment[key] = string.Join(" | ", versions);
                environment.Origins[key] = ecosystem;
            }
        }
    }
}
