using System.Diagnostics;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace AttemptMemory.Core;

/// <summary>Reads package and framework versions from the project files. Read it on every call: versions change during a session.</summary>
public static class ProjectEnvironment
{
    public const string FrameworkKey = "@framework";
    public const string SdkKey = "@sdk";
    public const string OsKey = "@os";
    public static readonly TimeSpan DotnetTimeout = TimeSpan.FromSeconds(3);

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".dart_tool", "node_modules", ".attempts",
    };

    /// <summary>
    /// The environment for these records: @sdk falls back to <c>dotnet --version</c> only when one of them names it,
    /// so a hook does not start dotnet on every call.
    /// </summary>
    public static Dictionary<string, string> ReadFor(string projectRoot, IEnumerable<AttemptRecord> records) =>
        Read(projectRoot, records.Any(r => NamesSdk(r.Conditions.Keys)));

    public static bool NamesSdk(IEnumerable<string> names) =>
        names.Any(n => string.Equals(n.Trim(), SdkKey, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Packages, @framework, @os, and @sdk from global.json. With <paramref name="measureSdk"/> and no global.json,
    /// @sdk comes from <paramref name="dotnetVersion"/> (by default <c>dotnet --version</c>); if that fails, @sdk is left out.
    /// </summary>
    public static Dictionary<string, string> Read(string projectRoot, bool measureSdk = false, Func<string, string?>? dotnetVersion = null)
    {
        var result = ReadPackages(projectRoot);
        result[OsKey] = CurrentOs();
        var sdk = GlobalJsonSdk(projectRoot);
        if (sdk is null && measureSdk)
            sdk = (dotnetVersion ?? DotnetVersion)(projectRoot);
        if (!string.IsNullOrWhiteSpace(sdk))
            result[SdkKey] = sdk.Trim();
        return result;
    }

    public static string CurrentOs() =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    /// <summary>sdk.version from the nearest global.json in the project folder or above it, as dotnet looks for it.</summary>
    public static string? GlobalJsonSdk(string projectRoot)
    {
        for (var dir = new DirectoryInfo(projectRoot); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "global.json");
            if (!File.Exists(path))
                continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true,
                });
                return doc.RootElement.ValueKind == JsonValueKind.Object
                    && doc.RootElement.TryGetProperty("sdk", out var s) && s.ValueKind == JsonValueKind.Object
                    && s.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString()
                    : null;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"warning: could not read {path}: {ex.Message}");
                return null;
            }
        }
        return null;
    }

    /// <summary>Output of <c>dotnet --version</c> in the project folder, or null if it fails or takes longer than 3 seconds.</summary>
    public static string? DotnetVersion(string projectRoot)
    {
        try
        {
            var info = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = projectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add("--version");
            info.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            info.Environment["DOTNET_NOLOGO"] = "1";
            using var process = Process.Start(info);
            if (process is null)
                return null;
            var stdout = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(DotnetTimeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                Console.Error.WriteLine("warning: dotnet --version took longer than 3 seconds; @sdk not measured.");
                return null;
            }
            var version = stdout.GetAwaiter().GetResult().Trim();
            return process.ExitCode == 0 && version.Length > 0 && !version.Contains('\n') ? version : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static Dictionary<string, string> ReadPackages(string projectRoot)
    {
        var found = new Dictionary<string, SortedSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in EnumerateFiles(projectRoot).Order(StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            try
            {
                if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                    ReadCsproj(file, found);
                else if (name.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase))
                    ReadPackagesProps(file, found);
                else if (name.Equals("pubspec.lock", StringComparison.OrdinalIgnoreCase))
                    ReadPubspecLock(file, found);
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"warning: could not read {file}: {ex.Message}");
            }
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, versions) in found)
            result[key] = string.Join(" | ", versions);
        return result;
    }

    private static IEnumerable<string> EnumerateFiles(string root)
    {
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            string[] files, subdirs;
            try
            {
                files = Directory.GetFiles(dir);
                subdirs = Directory.GetDirectories(dir);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (var f in files)
                yield return f;
            foreach (var d in subdirs)
                if (!IgnoredDirectories.Contains(Path.GetFileName(d)))
                    pending.Push(d);
        }
    }

    private static void ReadCsproj(string file, Dictionary<string, SortedSet<string>> found)
    {
        var doc = XDocument.Load(file);
        foreach (var el in doc.Descendants())
        {
            switch (el.Name.LocalName)
            {
                case "PackageReference":
                    var id = (string?)el.Attribute("Include") ?? (string?)el.Attribute("Update");
                    var version = (string?)el.Attribute("Version")
                        ?? el.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value;
                    Add(found, id, version);
                    break;
                case "TargetFramework":
                case "TargetFrameworks":
                    foreach (var tfm in el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        Add(found, FrameworkKey, tfm);
                    break;
            }
        }
    }

    private static void ReadPackagesProps(string file, Dictionary<string, SortedSet<string>> found)
    {
        var doc = XDocument.Load(file);
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "PackageVersion"))
        {
            var version = (string?)el.Attribute("Version")
                ?? el.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value;
            Add(found, (string?)el.Attribute("Include") ?? (string?)el.Attribute("Update"), version);
        }
    }

    // pubspec.lock is YAML generated by the Dart tool, with a fixed shape:
    // packages:\n  name:\n    version: "1.2.3"
    private static void ReadPubspecLock(string file, Dictionary<string, SortedSet<string>> found)
    {
        var inPackages = false;
        string? current = null;
        foreach (var raw in File.ReadLines(file))
        {
            if (raw.Trim().Length == 0 || raw.TrimStart().StartsWith('#'))
                continue;

            var indent = raw.Length - raw.TrimStart().Length;
            var line = raw.Trim();

            if (indent == 0)
            {
                inPackages = line == "packages:";
                current = null;
            }
            else if (inPackages && indent == 2 && line.EndsWith(':'))
            {
                current = Unquote(line[..^1]);
            }
            else if (inPackages && indent == 4 && current is not null && line.StartsWith("version:", StringComparison.Ordinal))
            {
                Add(found, current, Unquote(line["version:".Length..].Trim()));
            }
        }
    }

    private static string Unquote(string s) => s.Trim().Trim('"', '\'');

    private static void Add(Dictionary<string, SortedSet<string>> found, string? name, string? version)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(version))
            return;
        name = name.Trim();
        if (!found.TryGetValue(name, out var set))
            found[name] = set = new SortedSet<string>(StringComparer.Ordinal);
        set.Add(version.Trim());
    }
}
