using Datgly.Core;
using Datgly.Core.Install;

namespace Datgly.Tests;

/// <summary>
/// Stands in for the claude command: keeps local-scope MCP servers per repository (or per folder outside git),
/// like Claude Code does, so tests never touch the real Claude Code configuration.
/// </summary>
public sealed class FakeClaude(bool available = true) : IClaudeCli
{
    private readonly Dictionary<string, Dictionary<string, (string Command, string[] Args)>> _scopes = new(StringComparer.OrdinalIgnoreCase);

    public bool IsAvailable { get; set; } = available;

    public List<string> Calls { get; } = [];

    private static string Scope(string directory)
    {
        for (var d = new DirectoryInfo(directory); d is not null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, ".git"))) return d.FullName;
        return Path.GetFullPath(directory);
    }

    public (string Command, string[] Args)? Get(string directory, string name) =>
        _scopes.TryGetValue(Scope(directory), out var servers) && servers.TryGetValue(name, out var s) ? s : null;

    public void Add(string directory, string name, string command, params string[] args)
    {
        if (!_scopes.TryGetValue(Scope(directory), out var servers)) _scopes[Scope(directory)] = servers = [];
        servers[name] = (command, args);
    }

    public ProcessResult Run(string directory, params string[] args)
    {
        Calls.Add(string.Join(' ', args));
        if (!IsAvailable) return new ProcessResult(-1, "", "not available");
        switch (args)
        {
            case ["mcp", "get", var name]:
                return Get(directory, name) is { } s
                    ? new ProcessResult(0, $"{name}:\n  Scope: Local config (private to you in this project)\n  Type: stdio\n  Command: {s.Command}\n  Args: {string.Join(' ', s.Args)}\n", "")
                    : new ProcessResult(1, "", $"No MCP server found with name: {name}");
            case ["mcp", "remove", var name, "-s", "local"]:
                return _scopes.TryGetValue(Scope(directory), out var servers) && servers.Remove(name)
                    ? new ProcessResult(0, "Removed", "")
                    : new ProcessResult(1, "", "not found");
            case ["mcp", "add", "--transport", "stdio", var name, "-s", "local", "--", var command, .. var rest]:
                Add(directory, name, command, rest);
                return new ProcessResult(0, "Added", "");
            default:
                return new ProcessResult(1, "", "unknown fake command");
        }
    }
}

/// <summary>A temp folder, with a space in its path, holding a Datgly home, a fake datgly.exe (datgly on Linux) and project folders.</summary>
public sealed class InstallSandbox : IDisposable
{
    public InstallSandbox()
    {
        Root = Path.Combine(Path.GetTempPath(), "datgly install", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Root);
        Paths = new DatglyPaths(Path.Combine(Root, "home", ".datgly"));
        Exe = Path.Combine(Root, "download", Settings.ExeName);
        Directory.CreateDirectory(Path.GetDirectoryName(Exe)!);
        File.WriteAllText(Exe, "not a program, version 1");
    }

    public string Root { get; }
    public DatglyPaths Paths { get; }
    public string Exe { get; }
    public FakeClaude Claude { get; } = new();
    public string Output { get; private set; } = "";
    public string Version { get; set; } = "1.0.0";

    /// <summary>Where install copies the fake program of this version.</summary>
    public string InstalledExe => Path.Combine(Paths.Bin, Version, Settings.ExeName);

    public string Folder(string name, bool git = false)
    {
        var folder = Path.Combine(Root, name);
        Directory.CreateDirectory(folder);
        if (git) GitSandbox.Git(Root, "init", "-q", folder);
        return folder;
    }

    private int Run(Func<Installer, int> action)
    {
        var output = new StringWriter();
        var code = action(new Installer(Paths, Claude, output));
        Output = output.ToString();
        return code;
    }

    public int Install(string folder, string? language = null) => Run(i => i.Install(folder, language, Exe, Version));

    public int DryRun(string folder, string? language = null) => Run(i => i.Install(folder, language, Exe, Version, dryRun: true));

    public int Uninstall(string folder) => Run(i => i.Uninstall(folder));

    public int Update(string exe) => Run(i => i.Update(exe, Version));

    public List<ProjectEntry> Projects => ProjectList.Read(Paths.ProjectsFile);

    public static void Write(string path, string text, bool bom = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text, new System.Text.UTF8Encoding(bom));
    }

    public static string Snapshot(string folder) => string.Join(';',
        new[] { Path.Combine(".claude", "settings.local.json"), "CLAUDE.md", "CLAUDE.local.md", Path.Combine(".git", "info", "exclude"), ".mcp.json" }
            .Select(f => f + "=" + TrackedFiles.Base64(TrackedFiles.ReadBytes(Path.Combine(folder, f)))));

    public static int Count(string path, string text)
    {
        var all = File.ReadAllText(path);
        var count = 0;
        for (var i = all.IndexOf(text, StringComparison.Ordinal); i >= 0; i = all.IndexOf(text, i + text.Length, StringComparison.Ordinal)) count++;
        return count;
    }

    public void Dispose()
    {
        try { Directory.Delete(Root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
