using System.Diagnostics;
using System.Runtime.InteropServices;
using Datgly.Core.Install;

namespace Datgly.Tests;

/// <summary>Publishes Datgly as the release does (datgly.exe on Windows, datgly on Linux), installs it in a temp folder and runs it as Claude Code would.</summary>
public class EndToEndTests
{
    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Datgly.slnx"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }

    private static ProcessResult Run(string file, string[] args, string? stdin = null, Dictionary<string, string>? env = null, int seconds = 60)
    {
        var info = new ProcessStartInfo(file);
        foreach (var a in args) info.ArgumentList.Add(a);
        foreach (var (k, v) in env ?? []) info.Environment[k] = v;
        return ProcessRunner.Run(info, TimeSpan.FromSeconds(seconds), stdin);
    }

    [FactOn("windows", "linux", "macos")]
    public async Task PublishedExe_Installs_AndAnswersAHook()
    {
        using var s = new InstallSandbox();
        var publish = Path.Combine(s.Root, "publish");
        var rid = (OperatingSystem.IsWindows() ? "win-" : OperatingSystem.IsMacOS() ? "osx-" : "linux-") + (RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64");
        var built = Run("dotnet", ["publish", Path.Combine(RepoRoot(), "src", "Datgly", "Datgly.csproj"), "-c", "Release", "-r", rid,
            "--self-contained", "-p:PublishSingleFile=true", "-p:Version=0.0.1-e2e", "-o", publish, "--nologo"], seconds: 600);
        Assert.True(built.ExitCode == 0, built.Message);
        var exe = Path.Combine(publish, Settings.ExeName);
        Assert.True(File.Exists(exe));
        // A single file: nothing else is needed next to it.
        Assert.Empty(Directory.GetFiles(publish, "*.dll"));

        var env = new Dictionary<string, string> { [DatglyPaths.HomeVariable] = s.Paths.Home, [ClaudeCli.Variable] = "none" };
        var project = s.Folder("project", git: true);

        var version = Run(exe, ["--version"], env: env);
        Assert.Equal("Datgly 0.0.1-e2e", version.Stdout.Trim());
        Assert.Equal(1, Run(exe, [], env: env).ExitCode);
        Assert.Equal(1, Run(exe, ["bogus"], env: env).ExitCode);

        var install = Run(exe, ["install", "--project", project, "--language", "es"], env: env);
        Assert.True(install.ExitCode == 0, install.Message);
        // Only ASCII: redirected console output uses the OEM code page.
        Assert.Contains("Listo. Abre una sesi", install.Stdout);
        var installed = Path.Combine(s.Paths.Bin, "0.0.1-e2e", Settings.ExeName);
        Assert.True(File.Exists(installed));
        Assert.Equal(installed, Settings.McpJsonCommand(Settings.Read(Path.Combine(project, ".mcp.json"))));

        var hook = Run(installed, ["hook", "--project", project], stdin: "{}", env: env);
        Assert.True(hook.ExitCode == 0, hook.Message);
        Assert.Equal("", hook.Stdout.Trim());

        var stats = Run(installed, ["stats", "--project", project], env: env);
        Assert.Equal(0, stats.ExitCode);
        Assert.StartsWith("Datgly 0.0.1-e2e", stats.Stdout);

        // serve answers an MCP initialize on stdout.
        var initialize = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""" + "\n";
        var info = new ProcessStartInfo(installed)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = TrackedFiles.Utf8,
        };
        foreach (var a in new[] { "serve", "--project", project }) info.ArgumentList.Add(a);
        foreach (var (k, v) in env) info.Environment[k] = v;
        using (var serve = Process.Start(info)!)
        {
            _ = serve.StandardError.ReadToEndAsync();
            serve.StandardInput.Write(initialize);
            serve.StandardInput.Flush();
            var line = await serve.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
            serve.StandardInput.Close();
            if (!serve.WaitForExit(10_000)) serve.Kill(entireProcessTree: true);
            Assert.Contains("\"serverInfo\"", line);
            Assert.Contains("\"datgly\"", line);
        }

        var uninstall = Run(installed, ["uninstall", "--project", project], env: env);
        Assert.True(uninstall.ExitCode == 0, uninstall.Message);
        Assert.False(File.Exists(Path.Combine(project, ".mcp.json")));
    }
}
