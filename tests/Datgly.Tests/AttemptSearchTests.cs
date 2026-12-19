using Datgly.Core;

namespace Datgly.Tests;

public class AttemptSearchTests
{
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";
    private static readonly Dictionary<string, string> Env904 = new() { [Sqlite] = "9.0.4", ["@framework"] = "net10.0" };
    private static readonly Dictionary<string, string> Env1001 = new() { [Sqlite] = "10.0.1", ["@framework"] = "net10.0" };

    private static int _clock;

    private static AttemptRecord Rec(string goal, string attempt, AttemptOutcome outcome, string cause,
        string author = "ana", string? replaces = null, string? signature = null, string? id = null) => new()
    {
        Id = id ?? Guid.CreateVersion7().ToString("N"),
        Goal = goal,
        Attempt = attempt,
        Outcome = outcome,
        Cause = cause,
        Conditions = new() { [Sqlite] = "9.0.4" },
        Author = author,
        Replaces = replaces,
        ErrorSignature = signature,
        CreatedAt = DateTimeOffset.UnixEpoch.AddMinutes(Interlocked.Increment(ref _clock)),
    };

    private static List<AttemptRecord> SqliteData() =>
    [
        Rec("Fix SQLite database locked during migrations", "Set busy timeout to 5000 ms in connection string", AttemptOutcome.Failed, "Migrations open a second connection that ignores the timeout"),
        Rec("Stop database locked errors when SQLite migrations run", "Use a single shared SQLite connection for migrations", AttemptOutcome.Worked, "One connection means no writer contention"),
        Rec("Speed up product list query", "Add index on Products.CategoryId", AttemptOutcome.Worked, "Query went from table scan to index seek"),
    ];

    [Fact]
    public void SameRecord_IsValidWith904_AndChangedWith1001()
    {
        var data = SqliteData();
        var valid = AttemptSearch.Find(data, "sqlite database locked migrations", null, Env904);
        var changed = AttemptSearch.Find(data, "sqlite database locked migrations", null, Env1001);

        Assert.Contains("| VALID |", valid);
        Assert.Contains($"| CHANGED ({Sqlite} 9.0.4->10.0.1) |", changed);
    }

    [Fact]
    public void MissingPackage_IsReportedAsChangedToMissing()
    {
        var result = AttemptSearch.Find(SqliteData(), "sqlite database locked migrations", null, new Dictionary<string, string>());
        Assert.Contains($"CHANGED ({Sqlite} 9.0.4->missing)", result);
    }

    [Fact]
    public void TwoHundredRepeatedRecords_GiveAtMost3Lines_WorkedFirst()
    {
        var data = new List<AttemptRecord>();
        for (var i = 0; i < 200; i++)
        {
            var (attempt, outcome) = (i % 4) switch
            {
                0 => ("Set busy timeout to 5000 ms", AttemptOutcome.Failed),
                1 => ("Enable WAL journal mode", AttemptOutcome.Partial),
                2 => ("Retry the migration in a loop", AttemptOutcome.Failed),
                _ => ("Use a single shared SQLite connection", AttemptOutcome.Worked),
            };
            data.Add(Rec("Fix SQLite database locked during migrations", attempt, outcome, "Writer contention on the database file", author: i % 3 == 0 ? "ana" : "luis"));
        }

        var lines = AttemptSearch.Find(data, "sqlite database locked", null, Env904).Split('\n');

        Assert.True(lines.Length <= 3);
        Assert.Contains("WORKED x50, 2 authors", lines[0]);
        Assert.All(lines, l => Assert.True(l.Length <= 300));
    }

    [Fact]
    public void SameProblemWithDifferentGoalWording_AppearsTogether()
    {
        var data = SqliteData();
        var result = AttemptSearch.Find(data, "sqlite migrations fail with database locked", null, Env904);

        Assert.Contains(data[0].ShortId, result);
        Assert.Contains(data[1].ShortId, result);
        Assert.DoesNotContain(data[2].ShortId, result);
        Assert.StartsWith($"[{data[1].ShortId}] WORKED", result);
    }

    [Fact]
    public void UnrelatedTask_ReturnsZeroAttempts()
    {
        Assert.Equal("0 attempts.", AttemptSearch.Find(SqliteData(), "change the cancel button color", null, Env904));
    }

    [Fact]
    public void EmptyStore_ReturnsZeroAttempts()
    {
        Assert.Equal("0 attempts.", AttemptSearch.Find([], "anything at all here", null, Env904));
    }

    [Fact]
    public void ReplacedRecord_DoesNotAppear()
    {
        var data = SqliteData();
        var fix = Rec("Fix SQLite database locked during migrations", "Run migrations before the app opens connections", AttemptOutcome.Worked,
            "No other connection exists while migrating", replaces: data[1].Id);
        data.Add(fix);

        var result = AttemptSearch.Find(data, "sqlite database locked migrations", null, Env904);

        Assert.Contains(fix.ShortId, result);
        Assert.DoesNotContain(data[1].ShortId, result);
    }

    [Fact]
    public void SignatureMatch_ComesFirst_EvenWithoutKeywords()
    {
        const string error = "Microsoft.Data.Sqlite.SqliteException: SQLite Error 5: 'database is locked'.";
        var data = SqliteData();
        var byError = Rec("Seed data on startup", "Seed inside the migration transaction", AttemptOutcome.Failed, "Seeder opened its own connection",
            signature: ErrorSignature.Create(error));
        data.Add(byError);

        var result = AttemptSearch.Find(data, null, error, Env904);
        Assert.StartsWith($"[{byError.ShortId}] FAILED 1 report", result);
    }

    [Fact]
    public void Line_HasExpectedShape()
    {
        var result = AttemptSearch.Find(SqliteData(), "product list query index", null, Env904);
        Assert.Matches(@"^\[[0-9a-f]{8}\] WORKED x1 \| VALID \| Add index on Products.CategoryId \| cause: .+ \| goal: Speed up product list query \| Try the WORKED fix first; do not reproduce the failure\.$", result);
    }

    [Fact]
    public void UnrelatedCs0246_DoesNotShowTheOtherRecord()
    {
        const string logged = @"C:\repo\Data\Db.cs(3,7): error CS0246: The type or namespace name 'SqliteConnection' could not be found";
        const string now = @"C:\repo\ViewModels\Main.cs(9,30): error CS0246: The type or namespace name 'ObservableObject' could not be found";
        var record = Rec("Build the data layer", "Add package Microsoft.Data.Sqlite", AttemptOutcome.Worked, "Package was missing",
            signature: ErrorSignature.Create(logged));

        Assert.Equal(AttemptSearch.NoResults, AttemptSearch.Find([record], null, now, Env904));
        Assert.StartsWith($"[{record.ShortId}] WORKED", AttemptSearch.Find([record], null, logged, Env904));
    }

    [Fact]
    public void GenericSignature_NeedsAWordInCommon()
    {
        const string error = "Program.cs(4,10): error CS1002: ; expected";
        var unrelated = Rec("Render the invoice", "Close the switch expression in InvoiceView", AttemptOutcome.Worked, "Missing semicolon after a lambda",
            signature: ErrorSignature.Create("Views/InvoiceView.cs(88,2): error CS1002: ; expected"));
        Assert.Equal(AttemptSearch.NoResults, AttemptSearch.Find([unrelated], null, error, Env904));

        var related = unrelated with { Id = Guid.CreateVersion7().ToString("N"), Files = ["src/Program.cs"] };
        Assert.Contains(related.ShortId, AttemptSearch.Find([related], null, error, Env904));
    }

    [Fact]
    public void LongPrompt_SharingAFewWords_DoesNotMatch()
    {
        // A long status report that happens to mention "database" and "migrations" among many other words.
        var filler = string.Join(' ', Enumerable.Range(0, 120).Select(i => $"w{i:000}filler"));
        var prompt = "Weekly report: the database migrations job ran fine. " + filler;

        Assert.Equal(AttemptSearch.NoResults, AttemptSearch.Find(SqliteData(), prompt, null, Env904));
        Assert.NotEqual(AttemptSearch.NoResults, AttemptSearch.Find(SqliteData(), "database locked during migrations", null, Env904));
    }
}
