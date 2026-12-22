using System.Runtime.Versioning;
using System.Text.Json.Nodes;
using Datgly.Core;
using Datgly.Core.Install;

namespace Datgly.Tests;

/// <summary>What changes between Windows and Linux: the program's name, path case, permissions and line endings.</summary>
public class PlatformTests
{
    private static string SettingsPath(string p) => Path.Combine(p, ".claude", "settings.local.json");

    private static IEnumerable<JsonNode> Hooks(string p) =>
        Settings.Read(SettingsPath(p))["hooks"]!.AsObject()
            .SelectMany(e => e.Value!.AsArray())
            .SelectMany(g => g!["hooks"]!.AsArray())
            .Select(h => h!);

    [Fact]
    public void ExeName_DependsOnTheSystem()
    {
        Assert.Equal(OperatingSystem.IsWindows() ? "datgly.exe" : "datgly", Settings.ExeName);
    }

    [Theory]
    [InlineData(@"C:\Users\ana\.datgly\bin\1.0.0\datgly.exe", true)]
    [InlineData(@"""C:\Program Files\Datgly\datgly.exe""", true)]
    [InlineData("/home/ana/.datgly/bin/1.0.0/datgly", true)]
    [InlineData("/home/ana/my tools/datgly", true)]
    [InlineData("datgly", true)]
    [InlineData("datgly.exe", true)]
    [InlineData("/usr/local/bin/notdatgly", false)]
    [InlineData(@"C:\tools\notdatgly.exe", false)]
    [InlineData("/home/ana/datgly-linux-x64", false)]
    [InlineData("/home/ana/datgly.sh", false)]
    [InlineData("/home/ana/datgly/run", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsDatglyCommand_LooksAtTheExactFileName(string? command, bool expected)
    {
        Assert.Equal(expected, Settings.IsDatglyCommand(command));
    }

    [FactOn("windows")]
    public void Paths_IgnoreCase_OnWindows()
    {
        Assert.True(PathComparison.Same(@"C:\Repo\App", @"c:\repo\app"));
        Assert.True(Settings.IsDatglyCommand(@"C:\x\DATGLY.EXE"));
        Assert.NotNull(ProjectList.Find([new ProjectEntry { Path = @"C:\Repo\App" }], @"c:\repo\app"));
    }

    [FactOn("linux")]
    public void Paths_DistinguishCase_OnLinux()
    {
        Assert.False(PathComparison.Same("/home/ana/App", "/home/ana/app"));
        Assert.True(PathComparison.Same("/home/ana/app", "/home/ana/app"));
        Assert.False(Settings.IsDatglyCommand("/home/ana/Datgly"));
        Assert.Null(ProjectList.Find([new ProjectEntry { Path = "/home/ana/App" }], "/home/ana/app"));
    }

    [Fact]
    public void Install_WithSpacesInThePaths_WritesEachArgumentWhole()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("my project", git: true);
        Assert.Equal(0, s.Install(p));
        Assert.Contains(' ', s.InstalledExe);
        var hooks = Hooks(p).ToList();
        Assert.Equal(Settings.HookEvents.Length, hooks.Count);
        foreach (var hook in hooks)
        {
            // Exec form: Claude Code runs command directly with args, without a shell, so nothing is quoted.
            Assert.Equal(s.InstalledExe, hook["command"]!.GetValue<string>());
            Assert.Equal(["hook", "--project", p], hook["args"]!.AsArray().Select(a => a!.GetValue<string>()));
        }
        Assert.Equal(["serve", "--project", p], s.Claude.Get(p, "datgly")!.Value.Args);
    }

    [FactOn("linux", "macos")]
    [UnsupportedOSPlatform("windows")]
    public void Install_OnUnix_LeavesTheCopyAbleToRun()
    {
        using var s = new InstallSandbox();
        File.SetUnixFileMode(s.Exe, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var p = s.Folder("runnable", git: true);
        Assert.Equal(0, s.Install(p));
        Assert.EndsWith("/datgly", s.InstalledExe);
        var mode = File.GetUnixFileMode(s.InstalledExe);
        Assert.True(mode.HasFlag(UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute), mode.ToString());
    }

    [FactOn("linux", "macos")]
    [UnsupportedOSPlatform("windows")]
    public void Update_OnUnix_PointsTheInstalledHooksAtTheNewCopy_AndLeavesOtherCommands()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("update linux", git: true);
        Assert.Equal(0, s.Install(p));
        var v1 = s.InstalledExe;
        Assert.EndsWith("/1.0.0/datgly", v1);
        // Commands of other tools whose names only look like ours.
        var settings = Settings.Read(SettingsPath(p));
        settings["hooks"]!["Stop"]!.AsArray().Add(new JsonObject
        {
            ["hooks"] = new JsonArray(
                new JsonObject { ["type"] = "command", ["command"] = "/usr/local/bin/notdatgly" },
                new JsonObject { ["type"] = "command", ["command"] = "/opt/datgly/run" },
                new JsonObject { ["type"] = "command", ["command"] = "/home/ana/datgly.sh" }),
        });
        File.WriteAllBytes(SettingsPath(p), Settings.ToBytes(settings));

        s.Version = "2.0.0";
        var download = Path.Combine(s.Root, "download 2", "datgly-linux-x64");
        InstallSandbox.Write(download, "not a program, version 2");
        Assert.Equal(0, s.Update(download));

        var commands = Hooks(p).Select(h => h["command"]!.GetValue<string>()).ToList();
        Assert.Equal(Settings.HookEvents.Length, commands.Count(c => c == s.InstalledExe));
        Assert.EndsWith("/2.0.0/datgly", s.InstalledExe);
        Assert.Contains("/usr/local/bin/notdatgly", commands);
        Assert.Contains("/opt/datgly/run", commands);
        Assert.Contains("/home/ana/datgly.sh", commands);
        Assert.DoesNotContain(v1, commands);
        Assert.Equal(s.InstalledExe, s.Claude.Get(p, "datgly")!.Value.Command);
        Assert.True(File.GetUnixFileMode(s.InstalledExe).HasFlag(UnixFileMode.UserExecute));
        Assert.Contains($"Updated {Settings.HookEvents.Length} hook command(s)", s.Output);
    }

    [FactOn("linux", "macos")]
    [UnsupportedOSPlatform("windows")]
    public void FindInPath_OnUnix_SkipsFilesThatCannotRun()
    {
        using var s = new InstallSandbox();
        var notRunnable = s.Folder("bin one");
        var runnable = s.Folder("bin two");
        InstallSandbox.Write(Path.Combine(notRunnable, "claude"), "#!/bin/sh\n");
        File.SetUnixFileMode(Path.Combine(notRunnable, "claude"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        InstallSandbox.Write(Path.Combine(runnable, "claude"), "#!/bin/sh\n");
        File.SetUnixFileMode(Path.Combine(runnable, "claude"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Assert.Equal(Path.Combine(runnable, "claude"), ClaudeCli.FindInPath("claude", notRunnable + ":" + runnable));
        Assert.Null(ClaudeCli.FindInPath("claude", notRunnable));
    }

    [Fact]
    public void ClaudeLocal_New_UsesTheSystemLineEndings_AndAnExistingOneKeepsItsOwn()
    {
        var created = TrackedFiles.Utf8.GetString(RuleText.BytesWithRule(null)!);
        Assert.Contains(RuleText.Start + Environment.NewLine, created);
        if (Environment.NewLine == "\n") Assert.DoesNotContain("\r\n", created);

        var lf = TrackedFiles.Utf8.GetString(RuleText.BytesWithRule(TrackedFiles.Utf8.GetBytes("# Mine\n"))!);
        Assert.DoesNotContain("\r\n", lf);
        var crlf = TrackedFiles.Utf8.GetString(RuleText.BytesWithRule(TrackedFiles.Utf8.GetBytes("# Mine\r\n"))!);
        Assert.Contains(RuleText.Start + "\r\n", crlf);
        Assert.DoesNotMatch("[^\r]\n", crlf);
    }
}
