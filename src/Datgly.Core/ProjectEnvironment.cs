using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Datgly.Core.Lockfiles;

namespace Datgly.Core;

/// <summary>Reads package, framework and language versions from the project files. Read it on every call: versions change during a session.</summary>
public static partial class ProjectEnvironment
{
    public const string FrameworkKey = "@framework";
    public const string SdkKey = "@sdk";
    public const string NodeKey = "@node";
    public const string PythonKey = "@python";
    public const string RustKey = "@rust";
    public const string PhpKey = "@php";
    public const string OsKey = "@os";
    public static readonly TimeSpan ToolTimeout = TimeSpan.FromSeconds(3);

    private static readonly HashSet<string> IgnoredDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".venv", "venv", "vendor", "target", "bin", "obj", ".git", ".dart_tool", ".attempts",
    };

    /// <summary>
    /// A language version: first from a project file; the command runs only when a record names the key,
    /// so a hook does not start node or python on every call.
    /// </summary>
    private sealed record LanguageTool(string Key, Func<string, string?> FromFile, Func<string, TimeSpan, string?> FromCommand);

    private static readonly LanguageTool[] Tools =
    [
        new(SdkKey, GlobalJsonSdk, DotnetVersion),
        new(NodeKey, root => FirstLineUpward(root, ".nvmrc", ".node-version"), (root, limit) => ToolVersion(root, "node", "--version", limit)),
        new(PythonKey, root => FirstLineUpward(root, ".python-version"), (root, limit) => ToolVersion(root, "python", "--version", limit)),
        new(RustKey, RustToolchainFile, (root, limit) => ToolVersion(root, "rustc", "--version", limit)),
        new(PhpKey, _ => null, (root, limit) => ToolVersion(root, "php", "--version", limit)),
    ];

    /// <summary>The keys whose version may need a command: @sdk, @node, @python, @rust and @php.</summary>
    public static IReadOnlyList<string> LanguageKeys { get; } = Tools.Select(t => t.Key).ToArray();

    /// <summary>
    /// The environment for these records: a language command runs only when one of them names its key, and the folders are
    /// looked through only when one of them names a package or @framework. The limit is for each of the two.
    /// </summary>
    public static MeasuredEnvironment ReadFor(string projectRoot, IEnumerable<AttemptRecord> records, TimeSpan? limit = null)
    {
        var names = records.SelectMany(r => r.Conditions.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Read(projectRoot, NamedLanguages(names), null, limit, names.Any(ComesFromPackageFiles));
    }

    /// <summary>True for packages and @framework, which come from files anywhere in the project.</summary>
    public static bool ComesFromPackageFiles(string key) =>
        !key.Equals(OsKey, StringComparison.OrdinalIgnoreCase) && !LanguageKeys.Contains(key, StringComparer.OrdinalIgnoreCase);

    public static bool NamesSdk(IEnumerable<string> names) => NamedLanguages(names).Contains(SdkKey);

    /// <summary>The language keys among these names, in any case.</summary>
    public static HashSet<string> NamedLanguages(IEnumerable<string> names)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names)
        {
            var key = LanguageKeys.FirstOrDefault(k => string.Equals(k, n.Trim(), StringComparison.OrdinalIgnoreCase));
            if (key is not null)
                result.Add(key);
        }
        return result;
    }

    /// <summary>
    /// Packages, @framework, @os, and @sdk from global.json. With <paramref name="measureSdk"/> and no global.json,
    /// @sdk comes from <paramref name="dotnetVersion"/> (by default <c>dotnet --version</c>); if that fails, @sdk is left out.
    /// </summary>
    public static MeasuredEnvironment Read(string projectRoot, bool measureSdk = false, Func<string, string?>? dotnetVersion = null) =>
        Read(projectRoot, measureSdk ? [SdkKey] : [], (key, root) => key == SdkKey ? (dotnetVersion ?? (r => DotnetVersion(r, ToolTimeout)))(root) : DefaultCommand(key, root, ToolTimeout));

    /// <summary>
    /// Packages, @framework, @os, and each language version a project file gives. For a key in <paramref name="measure"/>
    /// without such a file, <paramref name="command"/> (key, project folder) gives it; if that fails, the key is left out.
    /// The commands run at the same time, each with <paramref name="limit"/> (3 seconds by default); one that throws
    /// <see cref="TimeoutException"/> leaves its key in <see cref="MeasuredEnvironment.TimedOut"/>. The folders are looked
    /// through meanwhile; past <paramref name="limit"/>, if there is one, no package counts as measured.
    /// </summary>
    public static MeasuredEnvironment Read(string projectRoot, IReadOnlyCollection<string> measure, Func<string, string, string?>? command = null, TimeSpan? limit = null, bool packages = true)
    {
        var versions = new Dictionary<string, string>();
        command ??= (key, root) => DefaultCommand(key, root, limit ?? ToolTimeout);
        var running = new List<(string Key, Measurement Measurement)>();
        foreach (var tool in Tools)
        {
            var version = tool.FromFile(projectRoot);
            if (!string.IsNullOrWhiteSpace(version))
                versions[tool.Key] = version.Trim();
            else if (measure.Contains(tool.Key, StringComparer.OrdinalIgnoreCase))
                running.Add((tool.Key, new Measurement(() => command(tool.Key, projectRoot))));
        }
        var result = packages ? ReadPackages(projectRoot, limit) : new MeasuredEnvironment();
        result[OsKey] = CurrentOs();
        foreach (var (key, version) in versions)
            result[key] = version;
        foreach (var (key, measurement) in running)
        {
            var (version, timedOut) = measurement.Wait();
            if (timedOut)
                result.TimedOut.Add(key);
            else if (!string.IsNullOrWhiteSpace(version))
                result[key] = version.Trim();
        }
        return result;
    }

    /// <summary>One version command on a thread of its own: a busy thread pool could start it after its limit.</summary>
    private sealed class Measurement
    {
        private readonly Thread _thread;
        private string? _version;
        private Exception? _error;

        public Measurement(Func<string?> command)
        {
            _thread = new Thread(() =>
            {
                try { _version = command(); }
                catch (Exception ex) { _error = ex; }
            })
            { IsBackground = true, Name = "datgly version" };
            _thread.Start();
        }

        public (string? Version, bool TimedOut) Wait()
        {
            _thread.Join();
            if (_error is not null and not TimeoutException)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(_error);
            return (_version, _error is TimeoutException);
        }
    }

    private static string? DefaultCommand(string key, string projectRoot, TimeSpan limit) =>
        Tools.FirstOrDefault(t => t.Key == key)?.FromCommand(projectRoot, limit);

    public static string CurrentOs() =>
        OperatingSystem.IsWindows() ? "windows" : OperatingSystem.IsMacOS() ? "macos" : "linux";

    /// <summary>sdk.version from the nearest global.json in the project folder or above it, as dotnet looks for it.</summary>
    public static string? GlobalJsonSdk(string projectRoot)
    {
        var path = FindUpward(projectRoot, "global.json");
        if (path is null)
            return null;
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

    /// <summary>The nearest of these files in the project folder or above it, as nvm, pyenv and rustup look for them.</summary>
    private static string? FindUpward(string projectRoot, params string[] names)
    {
        for (var dir = new DirectoryInfo(projectRoot); dir is not null; dir = dir.Parent)
            foreach (var name in names)
            {
                var path = Path.Combine(dir.FullName, name);
                if (File.Exists(path))
                    return path;
            }
        return null;
    }

    /// <summary>The first line that is not empty or a comment, without a leading "v" (.nvmrc often has "v20.11.0").</summary>
    private static string? FirstLineUpward(string projectRoot, params string[] names)
    {
        var path = FindUpward(projectRoot, names);
        if (path is null)
            return null;
        try
        {
            var line = File.ReadLines(path).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && l[0] != '#');
            return line is null ? null : TrimV(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"warning: could not read {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>toolchain.channel from rust-toolchain.toml, or the old rust-toolchain file (TOML or a single line).</summary>
    private static string? RustToolchainFile(string projectRoot)
    {
        var path = FindUpward(projectRoot, "rust-toolchain.toml", "rust-toolchain");
        if (path is null)
            return null;
        try
        {
            var lines = File.ReadLines(path).Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').ToList();
            foreach (var line in lines)
                if (LineReader.TryValue(line, "channel", out var channel))
                    return channel;
            return lines.Count == 1 && !lines[0].StartsWith('[') ? lines[0] : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"warning: could not read {path}: {ex.Message}");
            return null;
        }
    }

    /// <summary>Output of <c>dotnet --version</c> in the project folder, or null if it fails. Throws <see cref="TimeoutException"/> after the limit.</summary>
    public static string? DotnetVersion(string projectRoot, TimeSpan limit)
    {
        var output = RunTool(projectRoot, "dotnet", "--version", new()
        {
            ["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1",
            ["DOTNET_NOLOGO"] = "1",
        }, limit, out var stdoutOnly);
        var version = stdoutOnly?.Trim();
        return output is not null && !string.IsNullOrEmpty(version) && !version.Contains('\n') ? version : null;
    }

    /// <summary>
    /// The version number in the first line that <paramref name="command"/> prints ("v20.11.0", "Python 3.12.1",
    /// "rustc 1.83.0 (...)", "PHP 8.3.1 (cli) ..."), or null if it fails. Throws <see cref="TimeoutException"/> after the limit.
    /// </summary>
    public static string? ToolVersion(string projectRoot, string command, string argument, TimeSpan limit)
    {
        var output = RunTool(projectRoot, command, argument, [], limit, out _);
        if (output is null)
            return null;
        var line = output.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        return line is null ? null : ParseVersion(line);
    }

    public static string? ParseVersion(string line)
    {
        var match = VersionNumber().Match(line);
        return match.Success ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"(?<![\w.])v?(\d+(?:\.\d+)+(?:[-+][0-9A-Za-z.+-]+)?)")]
    private static partial Regex VersionNumber();

    private static string TrimV(string version) =>
        version.Length > 1 && version[0] is 'v' or 'V' && char.IsAsciiDigit(version[1]) ? version[1..] : version;

    /// <summary>Stdout, or stderr if stdout is empty (old Pythons print the version there). Null if the command fails.</summary>
    private static string? RunTool(string projectRoot, string command, string argument, Dictionary<string, string> environment, TimeSpan limit, out string? stdoutOnly)
    {
        stdoutOnly = null;
        try
        {
            var info = new ProcessStartInfo(command)
            {
                WorkingDirectory = projectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            info.ArgumentList.Add(argument);
            foreach (var (k, v) in environment)
                info.Environment[k] = v;
            using var process = Process.Start(info);
            if (process is null)
                return null;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(limit))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                var message = string.Create(CultureInfo.InvariantCulture, $"{command} {argument} took longer than {limit.TotalSeconds:0.#} s; its version was not measured.");
                Console.Error.WriteLine("warning: " + message);
                throw new TimeoutException(message);
            }
            if (process.ExitCode != 0)
                return null;
            stdoutOnly = stdout.GetAwaiter().GetResult();
            return stdoutOnly.Trim().Length > 0 ? stdoutOnly : stderr.GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }

    private static MeasuredEnvironment ReadPackages(string projectRoot, TimeSpan? limit)
    {
        var table = new PackageTable();
        var clock = Stopwatch.StartNew();
        bool Late() => clock.Elapsed > limit;

        // Half of the versions could say CHANGED where nothing changed: past the limit, none counts.
        MeasuredEnvironment TooBig()
        {
            Console.Error.WriteLine($"warning: {projectRoot} was not looked through in time; package versions were not measured.");
            return new MeasuredEnvironment { PackagesTimedOut = true };
        }

        var files = new List<string>();
        foreach (var directory in PackageFiles(projectRoot))
        {
            if (Late())
                return TooBig();
            files.AddRange(directory);
        }

        foreach (var file in files.Order(StringComparer.Ordinal))
        {
            if (Late())
                return TooBig();
            var name = Path.GetFileName(file);
            try
            {
                // Directory.Build.props is a piece of every project below it: many solutions name their framework there.
                if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) || name.Equals("Directory.Build.props", StringComparison.OrdinalIgnoreCase))
                    ReadCsproj(file, table);
                else if (name.Equals("Directory.Packages.props", StringComparison.OrdinalIgnoreCase))
                    ReadPackagesProps(file, table);
                else if (name.Equals("pubspec.lock", StringComparison.OrdinalIgnoreCase))
                    ReadPubspecLock(file, table);
                else if (name.Equals("package-lock.json", StringComparison.OrdinalIgnoreCase))
                    JavaScriptLocks.ReadPackageLock(file, table);
                else if (name.Equals("pnpm-lock.yaml", StringComparison.OrdinalIgnoreCase))
                    JavaScriptLocks.ReadPnpmLock(file, table);
                else if (name.Equals("yarn.lock", StringComparison.OrdinalIgnoreCase))
                    JavaScriptLocks.ReadYarnLock(file, table);
                else if (name.Equals("uv.lock", StringComparison.OrdinalIgnoreCase) || name.Equals("poetry.lock", StringComparison.OrdinalIgnoreCase))
                    OtherLocks.ReadTomlPackages(file, Ecosystem.PyPI, table);
                else if (name.Equals("Pipfile.lock", StringComparison.OrdinalIgnoreCase))
                    OtherLocks.ReadPipfileLock(file, table);
                else if (OtherLocks.IsRequirements(name))
                    OtherLocks.ReadRequirements(file, table);
                else if (name.Equals("Cargo.lock", StringComparison.OrdinalIgnoreCase))
                    OtherLocks.ReadTomlPackages(file, Ecosystem.Cargo, table);
                else if (name.Equals("composer.lock", StringComparison.OrdinalIgnoreCase))
                    OtherLocks.ReadComposerLock(file, table);
            }
            catch (Exception ex) when (ex is XmlException or JsonException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"warning: could not read {file}: {ex.Message}");
            }
        }

        var result = new MeasuredEnvironment();
        table.WriteTo(result);
        return result;
    }

    /// <summary>
    /// The files with versions of each folder, one folder at a time. Only their names become strings: a big project has
    /// many thousands of other files. Links to folders are not followed, because one that points up never ends.
    /// </summary>
    private static IEnumerable<List<string>> PackageFiles(string root)
    {
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var files = new List<string>();
            var folders = new List<string>();
            try
            {
                var entries = new FileSystemEnumerable<(string Path, bool IsFolder)>(pending.Pop(),
                    (ref FileSystemEntry e) => (e.ToFullPath(), e.IsDirectory), options)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => e.IsDirectory ? !IsIgnored(ref e) : HasVersions(e.FileName),
                };
                foreach (var (path, isFolder) in entries)
                    (isFolder ? folders : files).Add(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            folders.ForEach(pending.Push);
            yield return files;
        }
    }

    /// <summary>OneDrive folders are reparse points too, so only a real link (one with a target) is left out.</summary>
    private static bool IsIgnored(ref FileSystemEntry entry) =>
        IgnoredDirectories.GetAlternateLookup<ReadOnlySpan<char>>().Contains(entry.FileName)
        || ((entry.Attributes & FileAttributes.ReparsePoint) != 0 && entry.ToFileSystemInfo().LinkTarget is not null);

    private static readonly string[] VersionFiles =
    [
        "Directory.Build.props", "Directory.Packages.props", "pubspec.lock", "package-lock.json", "pnpm-lock.yaml", "yarn.lock", "uv.lock", "poetry.lock",
        "Pipfile.lock", "Cargo.lock", "composer.lock",
    ];

    private static bool HasVersions(ReadOnlySpan<char> name)
    {
        if (name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
            || (name.StartsWith("requirements", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
            return true;
        foreach (var file in VersionFiles)
            if (name.Equals(file, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static void ReadCsproj(string file, PackageTable table)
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
                    table.Add(Ecosystem.NuGet, id, version);
                    break;
                case "TargetFramework":
                case "TargetFrameworks":
                    foreach (var tfm in el.Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        // $(Name) is a property, not a version.
                        if (!tfm.Contains("$(", StringComparison.Ordinal))
                            table.AddGlobal(FrameworkKey, tfm);
                    break;
            }
        }
    }

    private static void ReadPackagesProps(string file, PackageTable table)
    {
        var doc = XDocument.Load(file);
        foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "PackageVersion"))
        {
            var version = (string?)el.Attribute("Version")
                ?? el.Elements().FirstOrDefault(e => e.Name.LocalName == "Version")?.Value;
            table.Add(Ecosystem.NuGet, (string?)el.Attribute("Include") ?? (string?)el.Attribute("Update"), version);
        }
    }

    // pubspec.lock is YAML generated by the Dart tool, with a fixed shape:
    // packages:\n  name:\n    version: "1.2.3"
    private static void ReadPubspecLock(string file, PackageTable table)
    {
        var inPackages = false;
        string? current = null;
        foreach (var raw in File.ReadLines(file))
        {
            if (LineReader.Skip(raw))
                continue;

            var indent = LineReader.Indent(raw);
            var line = raw.Trim();

            if (indent == 0)
            {
                inPackages = line == "packages:";
                current = null;
            }
            else if (inPackages && indent == 2 && line.EndsWith(':'))
            {
                current = LineReader.Unquote(line[..^1]);
            }
            else if (inPackages && indent == 4 && current is not null && line.StartsWith("version:", StringComparison.Ordinal))
            {
                table.Add(Ecosystem.Pub, current, LineReader.Unquote(line["version:".Length..]));
            }
        }
    }
}
