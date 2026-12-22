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
}
