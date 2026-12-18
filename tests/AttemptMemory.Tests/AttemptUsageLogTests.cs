using System.Text.Json;
using AttemptMemory.Core;

namespace AttemptMemory.Tests;

public class AttemptUsageLogTests
{
    [Fact]
    public void Record_AppendsOneJsonLinePerCall_WithAllFields()
    {
        using var p = new TempProject();
        var log = new AttemptUsageLog(p.Root, homePath: @"C:\Users\ana");

        log.Record("find_attempts", "sqlite database locked", "[a1b2c3d4] WORKED x1 | VALID | a | cause: b | goal: c\n[e5f6a7b8] FAILED x2 | VALID | d | cause: e | goal: f", ok: true);
        log.Record("find_attempts", "change the cancel button color", "0 attempts.", ok: true);

        var lines = File.ReadAllLines(Path.Combine(p.Root, ".attempts", "usage.jsonl"));
        Assert.Equal(2, lines.Length);

        using var first = JsonDocument.Parse(lines[0]);
        var root = first.RootElement;
        Assert.Equal("find_attempts", root.GetProperty("tool").GetString());
        Assert.Equal("sqlite database locked", root.GetProperty("query").GetString());
        Assert.Equal(2, root.GetProperty("results").GetInt32());
        Assert.True(root.GetProperty("responseChars").GetInt32() > 50);
        Assert.True(root.GetProperty("ok").GetBoolean());
        Assert.Equal(TimeSpan.Zero, root.GetProperty("time").GetDateTimeOffset().Offset);

        var all = log.ReadAll();
        Assert.Equal(0, all[1].Results);
        Assert.Equal("0 attempts.".Length, all[1].ResponseChars);
    }

    [Fact]
    public void Record_TrimsQueryTo120_AndHidesHomeFolder()
    {
        using var p = new TempProject();
        var log = new AttemptUsageLog(p.Root, homePath: @"C:\Users\ana");

        log.Record("find_attempts", @"error in C:\Users\ana\repo\Db.cs " + new string('x', 300), "0 attempts.", ok: true);

        var query = log.ReadAll().Single().Query;
        Assert.Equal(120, query.Length);
        Assert.StartsWith(@"error in ~\repo\Db.cs x", query);
    }

    [Fact]
    public void Record_HidesQueriesThatLookLikeSecrets()
    {
        using var p = new TempProject();
        var log = new AttemptUsageLog(p.Root, homePath: "C:/nohome");
        log.Record("find_attempts", "login fails with Password=hunter2", "0 attempts.", ok: true);
        Assert.Equal(AttemptUsageLog.SecretPlaceholder, log.ReadAll().Single().Query);
    }

    [Fact]
    public void Rejection_IsOkFalse_WithZeroResults()
    {
        using var p = new TempProject();
        var log = new AttemptUsageLog(p.Root, homePath: "C:/nohome");
        log.Record("log_attempt", "Fix SQLite lock", "outcome must be failed, partial or worked.", ok: false);
        log.Record("log_attempt", "Fix SQLite lock", "logged a1b2c3d4", ok: true);

        var all = log.ReadAll();
        Assert.False(all[0].Ok);
        Assert.Equal(0, all[0].Results);
        Assert.True(all[1].Ok);
        Assert.Equal(1, all[1].Results);
    }

    [Fact]
    public void WriteFailure_WarnsAndDoesNotThrow()
    {
        using var p = new TempProject();
        // A folder where the log file should be makes every append fail.
        Directory.CreateDirectory(Path.Combine(p.Root, ".attempts", "usage.jsonl"));
        var warnings = new StringWriter();
        var log = new AttemptUsageLog(p.Root, warnings, "C:/nohome");

        log.Record("find_attempts", "anything", "0 attempts.", ok: true);

        Assert.Contains("warning: could not write usage log", warnings.ToString());
    }

    [Fact]
    public void ReadAll_SkipsDamagedLines()
    {
        using var p = new TempProject();
        var warnings = new StringWriter();
        var log = new AttemptUsageLog(p.Root, warnings, "C:/nohome");
        log.Record("find_attempts", "a b", "0 attempts.", ok: true);
        File.AppendAllText(log.FilePath, "{ not json\n");
        log.Record("find_attempts", "c d", "0 attempts.", ok: true);

        Assert.Equal(2, log.ReadAll().Count);
        Assert.Contains("skipped damaged usage line 2", warnings.ToString());
    }
}
