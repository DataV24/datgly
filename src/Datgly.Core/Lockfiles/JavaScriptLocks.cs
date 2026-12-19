using System.Text.Json;

namespace Datgly.Core.Lockfiles;

/// <summary>Exact versions from package-lock.json, pnpm-lock.yaml and yarn.lock. package.json has ranges, so it is not read.</summary>
internal static class JavaScriptLocks
{
    private const string NodeModules = "node_modules/";

    /// <summary>lockfileVersion 2 and 3 list "packages" by path; version 1 nests "dependencies".</summary>
    public static void ReadPackageLock(string file, PackageTable table)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return;

        if (root.TryGetProperty("packages", out var packages) && packages.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in packages.EnumerateObject())
            {
                // "" is the project itself and a path without node_modules/ is a workspace: neither is a locked dependency.
                var at = p.Name.LastIndexOf(NodeModules, StringComparison.Ordinal);
                if (at < 0 || p.Value.ValueKind != JsonValueKind.Object)
                    continue;
                table.Add(Ecosystem.Npm, p.Name[(at + NodeModules.Length)..], Version(p.Value));
            }
            return;
        }

        if (root.TryGetProperty("dependencies", out var dependencies))
            ReadV1(dependencies, table);
    }

    private static void ReadV1(JsonElement dependencies, PackageTable table)
    {
        if (dependencies.ValueKind != JsonValueKind.Object)
            return;
        foreach (var d in dependencies.EnumerateObject())
        {
            if (d.Value.ValueKind != JsonValueKind.Object)
                continue;
            table.Add(Ecosystem.Npm, d.Name, Version(d.Value));
            if (d.Value.TryGetProperty("dependencies", out var nested))
                ReadV1(nested, table);
        }
    }

    private static string? Version(JsonElement package) =>
        package.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String ? Exact(v.GetString()) : null;

    /// <summary>A local folder is not a version.</summary>
    private static string? Exact(string? version) =>
        version is null || version.StartsWith("file:", StringComparison.Ordinal) || version.StartsWith("link:", StringComparison.Ordinal)
            || version.StartsWith("workspace:", StringComparison.Ordinal)
            ? null
            : version;

    /// <summary>
    /// The keys under the top-level "packages:": "/name/1.0.0_peer" in lockfileVersion 5, "/name@1.0.0(peer)" in 6
    /// and "name@1.0.0" in 9. Keys whose version is not a number (tarballs, git) are skipped.
    /// </summary>
    public static void ReadPnpmLock(string file, PackageTable table)
    {
        var slashFormat = false;
        var inPackages = false;
        foreach (var raw in File.ReadLines(file))
        {
            if (LineReader.Skip(raw))
                continue;
            var indent = LineReader.Indent(raw);
            var line = raw.Trim();

            if (indent == 0)
            {
                if (line.StartsWith("lockfileVersion:", StringComparison.Ordinal))
                {
                    var version = LineReader.Unquote(line["lockfileVersion:".Length..]);
                    slashFormat = version.Length > 0 && version[0] is >= '1' and <= '5' && (version.Length == 1 || version[1] == '.');
                }
                inPackages = line == "packages:";
            }
            else if (inPackages && indent == 2 && line.EndsWith(':'))
            {
                if (PnpmKey(LineReader.Unquote(line[..^1]), slashFormat) is var (name, version))
                    table.Add(Ecosystem.Npm, name, version);
            }
        }
    }

    internal static (string Name, string Version)? PnpmKey(string key, bool slashFormat)
    {
        key = key.TrimStart('/');
        var paren = key.IndexOf('(');
        if (paren > 0)
            key = key[..paren];

        string name, version;
        if (slashFormat)
        {
            var slash = key.LastIndexOf('/');
            if (slash <= 0)
                return null;
            name = key[..slash];
            version = key[(slash + 1)..];
            var peers = version.IndexOf('_');
            if (peers > 0)
                version = version[..peers];
        }
        else
        {
            var at = key.IndexOf('@', 1);
            if (at <= 0)
                return null;
            name = key[..at];
            version = key[(at + 1)..];
        }
        return version.Length > 0 && char.IsAsciiDigit(version[0]) ? (name, version) : null;
    }

    /// <summary>
    /// Classic: <c>"a@^1", "a@^1.2":</c> then <c>  version "1.2.3"</c>. Berry: <c>"a@npm:^1":</c> then <c>  version: 1.2.3</c>.
    /// __metadata and workspace entries are skipped.
    /// </summary>
    public static void ReadYarnLock(string file, PackageTable table)
    {
        string? current = null;
        foreach (var raw in File.ReadLines(file))
        {
            if (LineReader.Skip(raw))
                continue;
            var indent = LineReader.Indent(raw);
            var line = raw.Trim();

            if (indent == 0)
            {
                current = line.EndsWith(':') ? YarnName(line[..^1]) : null;
            }
            else if (indent == 2 && current is not null)
            {
                string? version = null;
                if (line.StartsWith("version:", StringComparison.Ordinal))
                    version = line["version:".Length..];
                else if (line.StartsWith("version ", StringComparison.Ordinal))
                    version = line["version ".Length..];
                if (version is null)
                    continue;
                table.Add(Ecosystem.Npm, current, LineReader.Unquote(version));
                current = null;
            }
        }
    }

    private static string? YarnName(string header)
    {
        var first = header.Split(',')[0].Trim().Trim('"');
        var at = first.IndexOf('@', 1);
        if (at <= 0)
            return null;
        var range = first[(at + 1)..];
        foreach (var local in (string[])["workspace:", "link:", "portal:", "file:"])
            if (range.StartsWith(local, StringComparison.Ordinal))
                return null;
        return first[..at];
    }
}

internal static class LineReader
{
    public static bool Skip(string raw)
    {
        var t = raw.AsSpan().Trim();
        return t.Length == 0 || t[0] == '#';
    }

    public static int Indent(string raw) => raw.Length - raw.TrimStart().Length;

    public static string Unquote(string s) => s.Trim().Trim('"', '\'');

    /// <summary>For TOML lines at column 0 such as <c>name = "serde"</c>.</summary>
    public static bool TryValue(string line, string key, out string value)
    {
        value = "";
        if (!line.StartsWith(key, StringComparison.Ordinal))
            return false;
        var rest = line.AsSpan(key.Length).TrimStart();
        if (rest.Length == 0 || rest[0] != '=')
            return false;
        value = Unquote(rest[1..].ToString());
        return true;
    }
}
