using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Datgly.Core.Install;

public sealed record ProcessResult(int ExitCode, string Stdout, string Stderr)
{
    public string Message => (Stderr + Stdout).Trim();
}

/// <summary>The claude command, which install uses to register the MCP server with local scope.</summary>
public interface IClaudeCli
{
    /// <summary>False when claude is not in PATH, for example for someone who only uses the desktop app.</summary>
    bool IsAvailable { get; }

    /// <summary>Runs claude in a folder: the local scope of claude mcp depends on it.</summary>
    ProcessResult Run(string directory, params string[] args);
}

/// <summary>Finds claude in PATH. DATGLY_CLAUDE overrides it: a path, or "none" to act as if it were missing.</summary>
public sealed class ClaudeCli : IClaudeCli
{
    public const string Variable = "DATGLY_CLAUDE";

    private readonly string? _path;

    public ClaudeCli(string? path = null) => _path = path ?? Locate();

    public bool IsAvailable => _path is not null;

    public string? Path => _path;

    public static string? Locate()
    {
        var forced = Environment.GetEnvironmentVariable(Variable);
        if (!string.IsNullOrWhiteSpace(forced))
            return forced.Equals("none", StringComparison.OrdinalIgnoreCase) || !File.Exists(forced) ? null : forced;
        return FindInPath("claude");
    }

    /// <summary>The first match in PATH: on Windows trying the extensions of PATHEXT, elsewhere only files allowed to run.</summary>
    public static string? FindInPath(string name, string? pathVariable = null)
    {
        var extensions = OperatingSystem.IsWindows()
            ? (Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD").Split(';', StringSplitOptions.RemoveEmptyEntries)
            : [""];
        foreach (var folder in (pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var extension in extensions)
            {
                string candidate;
                try { candidate = System.IO.Path.Combine(folder.Trim('"'), name + extension.ToLowerInvariant()); }
                catch (ArgumentException) { continue; }
                if (File.Exists(candidate) && CanRun(candidate)) return candidate;
            }
        }
        return null;
    }

    private static bool CanRun(string file) =>
        OperatingSystem.IsWindows()
        || (File.GetUnixFileMode(file) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;

    public ProcessResult Run(string directory, params string[] args)
    {
        if (_path is null) return new ProcessResult(-1, "", "claude was not found in PATH.");
        var info = new ProcessStartInfo { WorkingDirectory = directory };
        if (_path.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) || _path.EndsWith(".bat", StringComparison.OrdinalIgnoreCase))
        {
            // A .cmd shim needs cmd.exe, which takes one command line.
            info.FileName = "cmd.exe";
            info.Arguments = $"/d /s /c \"\"{_path}\" {string.Join(' ', args.Select(Quote))}\"";
        }
        else
        {
            info.FileName = _path;
            foreach (var a in args) info.ArgumentList.Add(a);
        }
        return ProcessRunner.Run(info, TimeSpan.FromSeconds(60));
    }

    private static string Quote(string arg) =>
        arg.Length > 0 && !arg.Any(c => char.IsWhiteSpace(c) || c == '"') ? arg : "\"" + arg.Replace("\"", "\\\"") + "\"";

    /// <summary>The command of a local-scope MCP server, or null if there is none with that name.</summary>
    public static string? LocalMcpCommand(IClaudeCli claude, string directory, string name)
    {
        var r = claude.Run(directory, "mcp", "get", name);
        if (r.ExitCode != 0 || !Regex.IsMatch(r.Stdout, @"Scope:\s*Local")) return null;
        var m = Regex.Match(r.Stdout, @"(?m)^\s*Command:\s*(.+?)\s*$");
        return m.Success ? m.Groups[1].Value : "";
    }
}

public static class ProcessRunner
{
    public static ProcessResult Run(ProcessStartInfo info, TimeSpan timeout, string? stdin = null)
    {
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardInput = true;
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        info.StandardOutputEncoding = TrackedFiles.Utf8;
        info.StandardErrorEncoding = TrackedFiles.Utf8;
        Process? process;
        try { process = Process.Start(info); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new ProcessResult(-1, "", $"{info.FileName} could not start: {ex.Message}");
        }
        if (process is null) return new ProcessResult(-1, "", $"{info.FileName} could not start");
        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try
            {
                if (stdin is not null) process.StandardInput.Write(stdin);
                process.StandardInput.Close();
            }
            catch (IOException) { }
            if (!process.WaitForExit(timeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new ProcessResult(-1, "", $"timed out after {timeout.TotalSeconds:0} seconds");
            }
            return new ProcessResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }
    }
}
