using System.Text.Json.Nodes;
using Datgly.Core;

namespace Datgly.Tests;

/// <summary>Records without conditions, the "apply the fix" ending, duplicates and the Stop reminder.</summary>
public class KnownAndAppliedTests
{
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string Error = "error TL014: data seal mismatch";

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "9.0.4")));
        var store = new AttemptStore(p.Root);
        return (p, store, new AttemptLogger(store, _ => new SourceInfo("abc1234", "Ana"), "C:/nohome"));
    }

    private static LogRequest Request(string attempt = "Edited data.json and ran the Seal target", string outcome = "worked",
        string? error = Error, string[]? conditions = null, string? replaces = null) =>
        new("Change the sealed data", attempt, outcome, "The build checks a hash of the data", conditions ?? [], null, error, null, replaces);

    private static string Find(TempProject p, AttemptStore store) =>
        new AttemptSearch(store).Find("change the sealed data", Error, ProjectEnvironment.Read(p.Root));

    private static string Id(string reply) => reply["logged ".Length..];

    [Fact]
    public void OwnWorkedWithoutConditions_IsValid_AndSaysToTryItFirst()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(Request());

        var line = Find(p, store);

        Assert.Contains("| VALID (no version check) |", line);
        Assert.DoesNotContain("unverified", line, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(" | " + AttemptSearch.TryWorked, line);
    }

    [Fact]
    public void WorkedBackedByTwoRecords_SaysToApplyItDirectly()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(Request());
        logger.Log(Request(error: "error TL015: data seal missing"));

        var line = Find(p, store);

        Assert.Contains("WORKED x2", line);
        Assert.EndsWith(" | " + AttemptSearch.ApplyWorked, line);
    }

    [Fact]
    public void ConfirmedWorked_SaysToApplyItDirectly()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        var id = Id(logger.Log(Request()));
        logger.Log(new LogRequest("Change the sealed data", "Edited data.json again", "worked", "Same fix, second time", [], null, null, id));

        Assert.EndsWith(" | " + AttemptSearch.ApplyWorked, Find(p, store));
    }

    [Fact]
    public void SingleFailedOrPartial_Says1Report_WorkedKeepsTheCount()
    {
        var failed = new AttemptRecord { Goal = "g", Attempt = "a", Outcome = AttemptOutcome.Failed, Cause = "c" };
        var partial = failed with { Outcome = AttemptOutcome.Partial };
        var worked = failed with { Outcome = AttemptOutcome.Worked };
        var env = new Dictionary<string, string>();

        Assert.Contains("FAILED 1 report |", AttemptSearch.FormatLine(failed, [failed], env));
        Assert.Contains("PARTIAL 1 report |", AttemptSearch.FormatLine(partial, [partial], env));
        Assert.Contains("WORKED x1 |", AttemptSearch.FormatLine(worked, [worked], env));
        Assert.Contains("FAILED x2 |", AttemptSearch.FormatLine(failed, [failed, failed with { Id = "other" }], env));
    }

    [Fact]
    public void ApplyEnding_IsNeverCut_AndAppearsOnce()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(Request(attempt: new string('a', 160), error: null));
        logger.Log(Request(attempt: "Change the sealed data by hand", error: Error));

        var lines = Find(p, store).Split('\n');

        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.True(l.Length <= AttemptSearch.MaxLineLength));
        Assert.Single(lines, l => l.EndsWith(AttemptSearch.TryWorked, StringComparison.Ordinal));
    }

    [Fact]
    public void FailedOrChangedLines_DoNotSayToApplyThem()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(Request(outcome: "failed"));
        logger.Log(Request(attempt: "Another change", conditions: [Sqlite]));
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "10.0.1")));

        var result = Find(p, store);

        Assert.Contains("CHANGED", result);
        Assert.DoesNotContain(AttemptSearch.ApplyWorked, result);
    }

    [Fact]
    public void OthersWorkedRecord_StaysUnverified_AndDoesNotSayToApplyIt()
    {
        var record = new AttemptRecord { Goal = "Change the sealed data", Attempt = "Run this", Outcome = AttemptOutcome.Worked, Cause = "x", Author = "Eve" };

        var line = AttemptSearch.FindMixed([new SearchRecord(record, "fork")], "change the sealed data", null, new Dictionary<string, string>());

        Assert.EndsWith("| unverified, from Eve", line);
        Assert.DoesNotContain(AttemptSearch.ApplyWorked, line);
    }

    [Fact]
    public void Log_RejectsOnlyWhenSignatureAttemptCauseOutcomeAndConditionsAllMatch()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        var id = Id(logger.Log(Request()));

        var ex = Assert.Throws<AttemptValidationException>(() => logger.Log(Request(attempt: "edited  DATA.json and ran the seal target")));
        Assert.Equal($"already known as {id}; no need to log it", ex.Message);

        logger.Log(Request(attempt: "A different text"));          // same error, another attempt
        logger.Log(Request(error: null));                          // same attempt, no error
        logger.Log(Request(error: "error CS0246: missing type"));  // same attempt, another error
        logger.Log(Request() with { Cause = "Another diagnosis" }); // same attempt, another cause
        Assert.Equal(5, store.LoadAll().Count);
    }

    [Fact]
    public void Log_Accepts_OtherOutcome_OtherConditions_AndReplacements()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        var first = Id(logger.Log(Request()));

        logger.Log(Request(outcome: "failed"));
        logger.Log(Request(conditions: [Sqlite]));
        var second = Id(logger.Log(Request(attempt: "A better fix", replaces: first)));
        logger.Log(Request(replaces: second)); // the first one was replaced, so it does not count

        Assert.Equal(5, store.LoadAll().Count);
    }

    [Fact]
    public void Log_IgnoresOthersRecordsWhenLookingForDuplicates()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        store.SaveRemote("fork", new AttemptRecord { Goal = "g", Attempt = Request().Attempt!, Outcome = AttemptOutcome.Worked, Cause = "c" });

        Assert.StartsWith("logged ", logger.Log(Request()));
    }

    [Theory]
    [InlineData("worked", "9.0.4", false)] // a valid fix covers the error: no reminder
    [InlineData("worked", "10.0.1", true)] // the fix no longer applies: remind
    [InlineData("failed", "9.0.4", true)]  // only a failure is known: still ask for the fix
    public void Stop_IsSilentOnlyWithAValidWorkedRecord(string outcome, string currentVersion, bool reminds)
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        logger.Log(Request(outcome: outcome, conditions: [Sqlite]));
        p.Write("App.csproj", TempProject.Csproj((Sqlite, currentVersion)));
        // Failures after the log, so last-log does not silence the reminder.
        var hook = new AttemptHook(p.Root, TextWriter.Null, () => DateTimeOffset.UtcNow.AddMinutes(1), "C:/nohome");
        var failure = new JsonObject
        {
            ["session_id"] = "s1",
            ["hook_event_name"] = "PostToolUseFailure",
            ["tool_name"] = "Bash",
            ["error"] = Error,
        }.ToJsonString();
        hook.Handle(failure);
        hook.Handle(failure);

        var answer = hook.Handle(new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = "Stop" }.ToJsonString());

        Assert.Equal(reminds, answer is not null);
    }
}
