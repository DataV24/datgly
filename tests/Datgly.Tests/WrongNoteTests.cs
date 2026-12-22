using System.Text.Json.Nodes;
using Datgly.Core;

namespace Datgly.Tests;

/// <summary>A WORKED note can be wrong or old. The benchmark showed that agents follow it, so the line must not insist.</summary>
public class WrongNoteTests
{
    private const string Error = "TimeoutException: TL500: sync timed out after 500 ms";

    private static (TempProject Project, AttemptStore Store) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        var store = new AttemptStore(p.Root);
        new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome")
            .Log(new LogRequest("Turn on the inventory sync", "Set timeoutMs to 60000", "worked", "The warehouse is slow", ["Serilog"], Error: Error));
        return (p, store);
    }

    private static string Handle(TempProject p, string name, string session, string? agent, string field, string value)
    {
        var json = new JsonObject { ["session_id"] = session, ["hook_event_name"] = name, ["tool_name"] = "Bash", [field] = value };
        if (agent is not null) json["agent_id"] = agent;
        return new AttemptHook(p.Root, TextWriter.Null, () => DateTimeOffset.UtcNow.AddHours(1), "C:/nohome").Handle(json.ToJsonString()) ?? "";
    }

    private static string Prompt(TempProject p) => Handle(p, "UserPromptSubmit", "s1", null, "prompt", "Turn on the inventory sync");

    private static string Failure(TempProject p, string session = "s1", string? agent = null) =>
        Handle(p, "PostToolUseFailure", session, agent, "error", Error);

    [Fact]
    public void AfterTheAgentSawIt_AFailureDoesNotSayToApplyItAgain()
    {
        var (p, _) = Setup();
        using var _p = p;
        Assert.Contains(AttemptSearch.TryWorked, Prompt(p));
        var again = Failure(p);
        Assert.Contains(AttemptSearch.AlreadyShown, again);
        Assert.DoesNotContain(AttemptSearch.TryWorked, again);
    }

    [Fact]
    public void AnotherSessionOrAgent_HasNotSeenIt()
    {
        var (p, _) = Setup();
        using var _p = p;
        Prompt(p);
        Assert.Contains(AttemptSearch.TryWorked, Failure(p, "s2"));
        Assert.Contains(AttemptSearch.TryWorked, Failure(p, "s1", "a1"));
        Assert.Contains(AttemptSearch.AlreadyShown, Failure(p, "s1", "a1"));
    }

    [Fact]
    public void WhenVersionsChanged_ItSaysToCheckTheCause()
    {
        var (p, store) = Setup();
        using var _p = p;
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "5.0.0")));
        var line = new AttemptSearch(store).Find("Turn on the inventory sync", null);
        Assert.Contains("CHANGED", line);
        Assert.EndsWith(AttemptSearch.CheckWorked, line);

        Assert.Contains(AttemptSearch.CheckWorked, Prompt(p));
        Assert.Contains(AttemptSearch.CheckAgain, Failure(p));
    }

    [Fact]
    public void WhenTheErrorCameBackInTwoSessions_TheNextOneChecksTheCauseFirst()
    {
        var (p, store) = Setup();
        using var _p = p;
        Prompt(p);
        // The session is not over: the current one has its own advice.
        Assert.Contains(AttemptSearch.AlreadyShown, Failure(p));
        // One session is not enough to doubt it.
        Assert.Contains(AttemptSearch.TryWorked, Failure(p, "s2"));
        Failure(p, "s2");

        var id = store.LoadAll().Single().ShortId;
        var line = new AttemptSearch(store).Find("Turn on the inventory sync", null);
        Assert.Contains("] " + AttemptSearch.Doubtful, line);
        Assert.DoesNotContain("WORKED", line);
        Assert.DoesNotContain("VALID", line);
        Assert.EndsWith(AttemptSearch.CheckDoubted, line);
        Assert.Contains(id, line);
        Assert.Contains(AttemptSearch.CheckDoubted, Failure(p, "s3"));
        Assert.Contains(AttemptSearch.Doubtful, AttemptReport.List(store.LoadAll(), ProjectEnvironment.Read(p.Root), NoteDoubts.In(new AttemptUsageLog(p.Root))));

        // The right fix, logged without replaces, goes first and is the one to try.
        new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome")
            .Log(new LogRequest("Turn on the inventory sync", "Set channel to inventory", "worked", "The other channel never answers", ["Serilog"], Error: Error));
        var lines = new AttemptSearch(store).Find("Turn on the inventory sync", null).Split('\n');
        Assert.Contains("Set channel", lines[0]);
        Assert.EndsWith(AttemptSearch.TryWorked, lines[0]);
        Assert.EndsWith(AttemptSearch.CheckDoubted, lines[1]);
    }

    private static UsageEntry Entry(int minute, string session, string tool, string? failure = null, string? note = "sig", string? agent = null) =>
        new(DateTimeOffset.UnixEpoch.AddMinutes(minute), tool, "q", 1, 1, true, session, failure, [new ShownRecord("A1", note)], agent);

    /// <summary>Two sessions, "a" and "b", with the same entries.</summary>
    private static List<UsageEntry> Twice(params UsageEntry[] entries) =>
        [.. entries.Select(e => e with { Session = "a" + e.Session }), .. entries.Select(e => e with { Session = "b" + e.Session, Time = e.Time.AddMinutes(100) })];

    [Fact]
    public void Doubt_NeedsTheSameErrorInTheSameSessionAndAgent()
    {
        var prompt = AttemptHook.PromptTool;
        var failure = AttemptHook.FailureTool;
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", failure, "sig"))));
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s1", prompt))));
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s2", failure, "sig"))));
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s1", failure, "sig", agent: "a1"))));
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s1", failure, "another"))));
        Assert.Empty(NoteDoubts.Find([Entry(1, "s1", prompt), Entry(2, "s1", failure, "sig")]));
        Assert.Equal(["a1"], NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s1", failure, "sig"))));
        Assert.Equal(["a1"], NoteDoubts.Find(Twice(Entry(1, "s1", prompt, note: null), Entry(2, "s1", failure, "any", note: null))));
        Assert.Empty(NoteDoubts.Find(Twice(Entry(1, "s1", prompt), Entry(2, "s1", failure, "sig")), except: "as1"));
    }

    [Fact]
    public void Doubt_GoesAwayWhenItHelpsMoreOftenThanNot()
    {
        var usage = Twice(Entry(1, "s1", AttemptHook.PromptTool), Entry(2, "s1", AttemptHook.FailureTool, "sig"), Entry(3, "s2", AttemptHook.PromptTool));
        Assert.Equal(["a1"], NoteDoubts.Find(usage));
        // Sessions that saw it as doubtful do not clear it.
        UsageEntry Warned(int minute, string session) => Entry(minute, session, AttemptHook.PromptTool) with { Shown = [new ShownRecord("A1", "sig", ShownRecord.Doubtful)] };
        Assert.Equal(["a1"], NoteDoubts.Find([.. usage, Warned(4, "s4"), Warned(5, "s5")]));
        Assert.Empty(NoteDoubts.Find([.. usage, Entry(6, "s3", AttemptHook.PromptTool)]));
    }
}
