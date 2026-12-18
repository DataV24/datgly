using AttemptMemory.Core;

namespace AttemptMemory.Tests;

public class AttemptLoggerTests
{
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup(string? home = null)
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "9.0.4"), ("Serilog", "4.2.0"), ("Microsoft.EntityFrameworkCore.Design", "9.0.4")));
        var store = new AttemptStore(p.Root);
        var logger = new AttemptLogger(store, _ => new SourceInfo("abc1234", "Ana"), home ?? @"C:\Users\ana");
        return (p, store, logger);
    }

    private static LogRequest Request(string goal = "Fix SQLite database locked", string attempt = "Set busy timeout",
        string cause = "Second connection ignores the timeout", string outcome = "failed",
        string[]? conditions = null, string[]? files = null, string? error = null, string? replaces = null) =>
        new(goal, attempt, outcome, cause, conditions ?? [Sqlite], files, error, null, replaces);

    [Fact]
    public void Log_MeasuresVersionsCommitAuthorAndSignature()
    {
        var (p, store, logger) = Setup();
        using var _ = p;

        var reply = logger.Log(Request(error: @"C:\x\Db.cs(3,4): SQLite Error 5: 'database is locked'"));

        Assert.Matches("^logged [0-9a-f]{8}$", reply);
        var r = store.LoadAll().Single();
        Assert.Equal("9.0.4", r.Conditions[Sqlite]);
        Assert.Equal("abc1234", r.Commit);
        Assert.Equal("Ana", r.Author);
        Assert.Equal(ErrorSignature.Create("SQLite Error 5: 'database is locked'"), r.ErrorSignature);
        Assert.Equal(TimeSpan.Zero, r.CreatedAt.Offset);
        Assert.EndsWith(r.ShortId, reply);
    }

    [Fact]
    public void Log_SameRecordBecomesChanged_WhenVersionMoves()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(Request());

        var before = new AttemptSearch(store).Find("sqlite database locked", null, ProjectEnvironment.Read(p.Root));
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "10.0.1"), ("Serilog", "4.2.0")));
        var after = new AttemptSearch(store).Find("sqlite database locked", null, ProjectEnvironment.Read(p.Root));

        Assert.Contains("| VALID |", before);
        Assert.Contains($"| CHANGED ({Sqlite} 9.0.4->10.0.1) |", after);
    }

    [Theory]
    [InlineData("goal", 121)]
    [InlineData("attempt", 161)]
    [InlineData("cause", 201)]
    public void Log_RejectsTooLongText_NamingTheField(string field, int length)
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var text = new string('a', length);
        var req = field switch
        {
            "goal" => Request(goal: text),
            "attempt" => Request(attempt: text),
            _ => Request(cause: text),
        };

        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(req));
        Assert.StartsWith($"{field} is {length} characters; max is {length - 1}", ex.Message);
    }

    [Fact]
    public void Log_RejectsMoreThan5Files()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(files: ["a", "b", "c", "d", "e", "f"])));
        Assert.Contains("files has 6 entries", ex.Message);
    }

    [Fact]
    public void Log_RejectsMoreThan5Conditions()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(conditions: ["a", "b", "c", "d", "e", "f"])));
        Assert.Contains("conditions has 6 entries", ex.Message);
    }

    [Theory]
    [InlineData("Server=x;Password=hunter2")]
    [InlineData("pwd=hunter2")]
    [InlineData("Authorization: Bearer eyJhbGciOi")]
    [InlineData("token ghp_abcdef123456")]
    [InlineData("github_pat_11ABCDEF")]
    [InlineData("key sk-abcdefghijklmnopqrstuvwxyz")]
    [InlineData("AKIAIOSFODNN7EXAMPLE")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----")]
    public void Log_RejectsSecrets_WholeRecord(string secret)
    {
        var (p, store, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(cause: "Used " + secret)));
        Assert.Contains("cause looks like it contains a secret", ex.Message);
        Assert.DoesNotContain("hunter2", ex.Message);
        Assert.Empty(store.LoadAll());
    }

    [Fact]
    public void Log_DoesNotFlagHarmlessText()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        logger.Log(Request(cause: "Background task-runner-for-the-queue-worker kept the file open; the bearer of the lock never released it"));
    }

    [Fact]
    public void Log_ReplacesHomeFolderWithTilde()
    {
        var (p, store, logger) = Setup(home: @"C:\Users\ana");
        using var __ = p;
        logger.Log(Request(cause: @"File C:\Users\ana\repo\app.db was locked", files: [@"c:\users\ana\repo\Db.cs", "C:/Users/ana/repo/x.cs"]));

        var r = store.LoadAll().Single();
        Assert.Equal(@"File ~\repo\app.db was locked", r.Cause);
        Assert.Equal([@"~\repo\Db.cs", "~/repo/x.cs"], r.Files);
    }

    [Fact]
    public void Log_UnknownPackage_IsRejected_WithClosestNames()
    {
        var (p, store, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(conditions: ["EntityFrameworkCore.Sqlite"])));
        Assert.Contains("condition 'EntityFrameworkCore.Sqlite' is not in this project", ex.Message);
        Assert.Contains($"closest: {Sqlite}", ex.Message);
        Assert.Empty(store.LoadAll());
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite=9.0.4")]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite 9.0.4")]
    [InlineData("Microsoft.EntityFrameworkCore.Sqlite@9.0.4")]
    public void Log_NeverAcceptsVersionsFromTheAgent(string condition)
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(conditions: [condition])));
        Assert.Contains("pass only the package name", ex.Message);
    }

    [Fact]
    public void Log_AcceptsFrameworkCondition()
    {
        var (p, store, logger) = Setup();
        using var __ = p;
        logger.Log(Request(conditions: ["@framework"]));
        Assert.Equal("net10.0", store.LoadAll().Single().Conditions["@framework"]);
    }

    [Fact]
    public void Log_RejectsUnknownOutcome()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(outcome: "maybe")));
        Assert.Equal("outcome must be failed, partial or worked.", ex.Message);
    }

    [Fact]
    public void Log_ReplacesWithShortId_StoresFullId()
    {
        var (p, store, logger) = Setup();
        using var __ = p;
        var first = logger.Log(Request())["logged ".Length..];
        logger.Log(Request(attempt: "Use one shared connection", outcome: "worked", replaces: first));

        var fix = store.LoadAll().Single(r => r.Outcome == AttemptOutcome.Worked);
        Assert.Equal(32, fix.Replaces!.Length);
        Assert.EndsWith(first, fix.Replaces);
    }

    [Fact]
    public void Log_WhenGitFails_UsesNullAndUnknown()
    {
        using var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "9.0.4")));
        var store = new AttemptStore(p.Root);
        var logger = new AttemptLogger(store, _ => new SourceInfo(null, ""), "C:/nohome");
        logger.Log(Request());
        var r = store.LoadAll().Single();
        Assert.Null(r.Commit);
        Assert.Equal("unknown", r.Author);
    }
}
