using System.Text.Json;
using System.Text.RegularExpressions;

namespace Datgly.Core.Lockfiles;

/// <summary>Exact versions for Python (uv.lock, poetry.lock, Pipfile.lock, requirements*.txt), Rust (Cargo.lock) and PHP (composer.lock).</summary>
internal static partial class OtherLocks
{
    /// <summary>
    /// uv.lock, poetry.lock and Cargo.lock list <c>[[package]]</c> tables with name and version at column 0.
    /// The project's own packages are skipped: uv marks them editable or virtual, and Cargo gives them no source.
    /// </summary>
    public static void ReadTomlPackages(string file, Ecosystem ecosystem, PackageTable table)
    {
        string? name = null, version = null;
        bool inPackage = false, local = false, hasSource = false;

        void Commit()
        {
            if (inPackage && !local && (ecosystem != Ecosystem.Cargo || hasSource))
                table.Add(ecosystem, name, version);
            name = version = null;
            inPackage = local = hasSource = false;
        }

        foreach (var raw in File.ReadLines(file))
        {
            if (raw.StartsWith('['))
            {
                Commit();
                inPackage = raw.TrimEnd() == "[[package]]";
                continue;
            }
            if (!inPackage || raw.Length == 0 || char.IsWhiteSpace(raw[0]))
                continue;

            if (LineReader.TryValue(raw, "name", out var n))
                name = n;
            else if (LineReader.TryValue(raw, "version", out var v))
                version = v;
            else if (LineReader.TryValue(raw, "source", out var s))
            {
                hasSource = true;
                local = s.Contains("editable", StringComparison.Ordinal) || s.Contains("virtual", StringComparison.Ordinal);
            }
        }
        Commit();
    }

    /// <summary>"default" and "develop", with versions written as "==1.2.3".</summary>
    public static void ReadPipfileLock(string file, PackageTable table)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return;
        foreach (var section in (string[])["default", "develop"])
        {
            if (!doc.RootElement.TryGetProperty(section, out var packages) || packages.ValueKind != JsonValueKind.Object)
                continue;
            foreach (var p in packages.EnumerateObject())
            {
                if (p.Value.ValueKind == JsonValueKind.Object
                    && p.Value.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                    table.Add(Ecosystem.PyPI, p.Name, Pinned(v.GetString()!));
            }
        }
    }

    public static bool IsRequirements(string fileName) =>
        fileName.StartsWith("requirements", StringComparison.OrdinalIgnoreCase)
        && fileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);

    /// <summary>Only lines pinned with == (or ===). Ranges, options, URLs and wildcards are not versions.</summary>
    public static void ReadRequirements(string file, PackageTable table)
    {
        foreach (var raw in File.ReadLines(file))
        {
            var line = raw;
            var hash = line.IndexOf('#');
            if (hash == 0 || (hash > 0 && char.IsWhiteSpace(line[hash - 1])))
                line = line[..hash];
            var marker = line.IndexOf(';');
            if (marker >= 0)
                line = line[..marker];
            line = line.Trim();
            if (line.Length == 0 || line[0] == '-')
                continue;

            var eq = line.IndexOf("==", StringComparison.Ordinal);
            if (eq <= 0)
                continue;
            var name = line[..eq];
            var extras = name.IndexOf('[');
            if (extras >= 0)
                name = name[..extras];
            name = name.Trim();
            if (!RequirementName().IsMatch(name))
                continue;

            var rest = line[(eq + 2)..].TrimStart('=').TrimStart();
            var end = rest.IndexOfAny([' ', '\t', ',', '\\']);
            var version = end < 0 ? rest : rest[..end];
            if (version.Length > 0 && !version.Contains('*'))
                table.Add(Ecosystem.PyPI, name, version);
        }
    }

    private static string? Pinned(string version) =>
        version.StartsWith("===", StringComparison.Ordinal) ? version[3..]
        : version.StartsWith("==", StringComparison.Ordinal) ? version[2..]
        : null;

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]*$")]
    private static partial Regex RequirementName();

    /// <summary>"packages" and "packages-dev".</summary>
    public static void ReadComposerLock(string file, PackageTable table)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return;
        foreach (var section in (string[])["packages", "packages-dev"])
        {
            if (!doc.RootElement.TryGetProperty(section, out var packages) || packages.ValueKind != JsonValueKind.Array)
                continue;
            foreach (var p in packages.EnumerateArray())
            {
                if (p.ValueKind == JsonValueKind.Object
                    && p.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    && p.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                    table.Add(Ecosystem.Composer, n.GetString(), v.GetString());
            }
        }
    }
}
