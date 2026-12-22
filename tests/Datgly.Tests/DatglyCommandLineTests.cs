using Datgly.Core;

namespace Datgly.Tests;

public class DatglyCommandLineTests
{
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "9.0.4")));
        var store = new AttemptStore(p.Root);
        return (p, store, new AttemptLogger(store, _ => new SourceInfo("abc1234", "Ana"), "C:/nohome"));
    }

    private static string Run(string root, params string[] args)
    {
        var options = DatglyCommandLine.Parse([args[0], "--project", root], "C:/", out var error);
        Assert.Null(error);
        var output = new StringWriter();
        Assert.Equal(0, DatglyCommandLine.RunReport(options!, output, TextWriter.Null));
        return output.ToString().TrimEnd();
    }

    [Fact]
    public void Parse_ServeDefaultsToCurrentFolder()
    {
        using var p = new TempProject();
        var options = DatglyCommandLine.Parse(["serve"], p.Root, out var error);
        Assert.Null(error);
        Assert.Equal(new CommandLineOptions(RunMode.Serve, Path.GetFullPath(p.Root)), options);
    }

    [Theory]
    [InlineData(RunMode.Help, "help")]
    [InlineData(RunMode.Help, "--help")]
    [InlineData(RunMode.Version, "--version")]
    [InlineData(RunMode.Update, "update")]
    [InlineData(RunMode.Hook, "hook")]
    [InlineData(RunMode.Stats, "stats")]
    public void Parse_KnowsEveryCommand(RunMode expected, string command)
    {
        Assert.Equal(expected, DatglyCommandLine.Parse([command], Path.GetTempPath(), out _)!.Mode);
    }

    [Fact]
    public void Parse_InstallTakesProjectAndLanguage()
    {
        using var p = new TempProject();
        var options = DatglyCommandLine.Parse(["install", "--project", p.Root, "--language", "es"], "C:/", out var error);
        Assert.Null(error);
        Assert.Equal(new CommandLineOptions(RunMode.Install, Path.GetFullPath(p.Root), Language: "es"), options);
    }

    [Theory]
    [InlineData]
    [InlineData("--list")]
    [InlineData("bogus")]
    [InlineData("list", "--project")]
    [InlineData("list", "stats")]
    [InlineData("list", "--project", @"C:\no\such\folder")]
    [InlineData("install")]
    [InlineData("uninstall")]
    [InlineData("update", "--project", "C:/")]
    [InlineData("stats", "--language", "es")]
    [InlineData("list", "--yes")]
    [InlineData("help", "me")]
    public void Parse_RejectsBadArguments(params string[] args)
    {
        Assert.Null(DatglyCommandLine.Parse(args, Path.GetTempPath(), out var error));
        Assert.StartsWith("error:", error);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1, "--bogus")]
    [InlineData(1, "list", "--project")]
    [InlineData(1, "install")]
    [InlineData(0, "hook", "--bogus")]
    [InlineData(0, "hook", "--project", @"C:\no\such\folder")]
    public void BadArguments_ExitWithOne_NeverTwo_AndHookWithZero(int expected, params string[] args)
    {
        Assert.Null(DatglyCommandLine.Parse(args, Path.GetTempPath(), out _));
        Assert.Equal(expected, DatglyCommandLine.ArgumentErrorExitCode(args));
    }

    [Fact]
    public void List_PrintsEveryRecord_NewestFirst_WithStatusAndTotal()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var older = logger.Log(new LogRequest("Fix SQLite lock", "Set busy timeout", "failed", "Second connection ignores it", [Sqlite]))[^8..];
        Thread.Sleep(20);
        var newer = logger.Log(new LogRequest("Fix SQLite lock", "Use one shared connection", "worked", "No writer contention"))[^8..];
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "10.0.1")));

        var lines = Run(p.Root, "list").Split('\n').Select(l => l.TrimEnd('\r')).ToArray();

        Assert.Equal(3, lines.Length);
        Assert.Equal($"[{newer}] WORKED x1 | VALID (no version check) | Use one shared connection | cause: No writer contention | goal: Fix SQLite lock", lines[0]);
        Assert.Equal($"[{older}] FAILED 1 report | CHANGED ({Sqlite} 9.0.4->10.0.1) | Set busy timeout | cause: Second connection ignores it | goal: Fix SQLite lock", lines[1]);
        Assert.Equal("total: 2 records", lines[2]);
    }

    [Fact]
    public void List_EmptyStore_PrintsZeroTotal()
    {
        using var p = new TempProject();
        Assert.Equal("total: 0 records", Run(p.Root, "list"));
    }

    [Fact]
    public void Stats_CountsRecordsAndUsage()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        logger.Log(new LogRequest("Fix SQLite lock", "Set busy timeout", "failed", "Second connection ignores it", [Sqlite]));
        logger.Log(new LogRequest("Fix SQLite lock", "Use one shared connection", "worked", "No writer contention"));

        var usage = new AttemptUsageLog(p.Root, homePath: "C:/nohome");
        usage.Record("find_attempts", "sqlite lock", "[a1b2c3d4] WORKED x1 | ...", ok: true); // 26 chars
        usage.Record("find_attempts", "cancel button color", "0 attempts.", ok: true);      // 11 chars
        usage.Record("find_attempts", "", "Pass task, error or both.", ok: false);          // 25 chars
        // Hook entries do not change the tool counts or the average.
        usage.Record(AttemptHook.FailureTool, "database is locked", "[a1b2c3d4] FAILED x1 | ...", ok: true);
        usage.Record(AttemptHook.FailureTool, "CS0246 missing type", "0 attempts.", ok: true);
        usage.Record(AttemptHook.FailureTool, AttemptHook.NoClearError, "0 attempts.", ok: true);
        usage.Record(AttemptHook.FailureTool, AttemptHook.NoClearError, "0 attempts.", ok: true);
        usage.Record(AttemptHook.FailureTool, AttemptHook.OnlyWarnings, "0 attempts.", ok: true);
        usage.Record(AttemptHook.StopTool, "database is locked", "This session hit the same error 2 times ...", ok: true);
        usage.Record("log_attempt", "Fix SQLite lock", "logged a1b2c3d4", ok: true);        // 15 chars
        usage.Record("log_attempt", "Fix SQLite lock", "outcome must be failed, partial or worked.", ok: false); // 42 chars
        usage.Record(AttemptHook.StopTool, "CS0246 missing type", "This session hit the same error 3 times ...", ok: true);

        var expected = string.Join('\n',
            "Datgly 0.0.0-dev",
            "records: 2 (worked: 1, partial: 0, failed: 1)",
            "find_attempts calls: 3 (with results: 1)",
            "log_attempt calls: 2",
            "rejections: 2",
            "average responseChars: 23.8",
            "records shown: 0 (valid: 0, changed: 0, not measured: 0, no version check: 0, doubtful: 0)",
            "hook starts seen: 0 (with notes: 0)",
            "hook prompts seen: 0 (with results: 0)",
            "hook prompts by origin: 0 (person: 0, teammate: 0, session: 0, system: 0)",
            "hook prompts with results by origin: 0 (person: 0, teammate: 0, session: 0, system: 0)",
            "hook failures seen: 2 (with results: 1)",
            "hook failures of subagents and teammates: 0 (agents: 0)",
            "failed commands without a clear error: 3 (only warnings: 1)",
            "stop reminders: 2 (followed by log_attempt: 1)",
            "hook warnings: 0 (did not prevent the failure: 0, no repeat: 0, no signal: 0)",
            "failures without warning: 0 (repeated later: 0)",
            "records shown more than once: 0",
            "remote records: 0",
            "last fetch: never");
        Assert.Equal(expected, Run(p.Root, "stats").ReplaceLineEndings("\n"));
    }

    [Fact]
    public void Stats_EmptyProject_PrintsZeros()
    {
        using var p = new TempProject();
        Assert.Equal(string.Join('\n',
            "Datgly 0.0.0-dev",
            "records: 0 (worked: 0, partial: 0, failed: 0)",
            "find_attempts calls: 0 (with results: 0)",
            "log_attempt calls: 0",
            "rejections: 0",
            "average responseChars: 0.0",
            "records shown: 0 (valid: 0, changed: 0, not measured: 0, no version check: 0, doubtful: 0)",
            "hook starts seen: 0 (with notes: 0)",
            "hook prompts seen: 0 (with results: 0)",
            "hook prompts by origin: 0 (person: 0, teammate: 0, session: 0, system: 0)",
            "hook prompts with results by origin: 0 (person: 0, teammate: 0, session: 0, system: 0)",
            "hook failures seen: 0 (with results: 0)",
            "hook failures of subagents and teammates: 0 (agents: 0)",
            "failed commands without a clear error: 0 (only warnings: 0)",
            "stop reminders: 0 (followed by log_attempt: 0)",
            "hook warnings: 0 (did not prevent the failure: 0, no repeat: 0, no signal: 0)",
            "failures without warning: 0 (repeated later: 0)",
            "records shown more than once: 0",
            "remote records: 0",
            "last fetch: never"), Run(p.Root, "stats").ReplaceLineEndings("\n"));
    }
}
