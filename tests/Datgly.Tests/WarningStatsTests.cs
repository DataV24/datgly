using System.Text.Json.Nodes;
using Datgly.Core;

namespace Datgly.Tests;

/// <summary>Whether the records a hook showed were followed by the same failure in the same session.</summary>
public class WarningStatsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 18, 10, 0, 0, TimeSpan.Zero);

    private static UsageEntry Shown(int minute, string session, params (string Id, string? Signature)[] records) =>
        new(T0.AddMinutes(minute), AttemptHook.PromptTool, "q", records.Length, 10, true, session, null,
            records.Select(r => new ShownRecord(r.Id, r.Signature)).ToList());

    private static UsageEntry Failure(int minute, string session, string signature) =>
        new(T0.AddMinutes(minute), AttemptHook.FailureTool, "q", 0, 11, true, session, signature);

    [Fact]
    public void Warnings_SplitIntoFailedAgain_NoRepeat_AndNoSignal()
    {
        List<UsageEntry> usage =
        [
            Failure(0, "s1", "sigA"),                         // before the warning: does not count
            Shown(1, "s1", ("a", "sigA"), ("b", "sigB"), ("c", null)),
            Failure(2, "s1", "sigA"),                         // a failed again
            Failure(3, "s2", "sigB"),                         // other session: b had no repeat in s1
            Shown(4, "s1", ("a", "sigA")),                    // same session and record: counted once
            Shown(5, "s2", ("a", "sigA")),                    // new session: counts again, no repeat there
        ];

        var w = AttemptReport.Warnings(usage);

        Assert.Equal(new AttemptReport.WarningCounts(Total: 4, FailedAgain: 1, NoRepeat: 2, NoSignal: 1), w);
        Assert.Equal(1, AttemptReport.ShownMoreThanOnce(usage));
    }

    [Fact]
    public void OldUsageLines_WithoutHookFields_StillRead_AndCountNothing()
    {
        using var p = new TempProject();
        p.Write(".attempts/usage.jsonl",
            """{"time":"2026-12-17T10:00:00+00:00","tool":"hook-prompt","query":"x","results":1,"responseChars":5,"ok":true}""" + "\n");

        var usage = new AttemptUsageLog(p.Root, TextWriter.Null).ReadAll();

        Assert.Single(usage);
        Assert.Equal(new AttemptReport.WarningCounts(0, 0, 0, 0), AttemptReport.Warnings(usage));
    }

    [Fact]
    public void Hooks_WriteSessionSignatureAndShownRecords_AndStatsCountThem()
    {
        using var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        const string error = "src/App/Program.cs(12,5): error CS0246: The type or namespace name 'Foo' could not be found";
        var store = new AttemptStore(p.Root);
        var logger = new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome");
        var withSignature = logger.Log(new LogRequest("Build the app", "Add using Foo.Core", "failed", "Foo lives in another assembly", null, null, error))["logged ".Length..];
        var noSignature = logger.Log(new LogRequest("Build the app faster", "Turn off analyzers", "failed", "The build still checks Foo"))["logged ".Length..];
        var hook = new AttemptHook(p.Root, TextWriter.Null, homePath: "C:/nohome");

        Assert.NotNull(hook.Handle(new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = "UserPromptSubmit", ["prompt"] = "build the app" }.ToJsonString()));
        Assert.NotNull(hook.Handle(new JsonObject
        {
            ["session_id"] = "s1",
            ["hook_event_name"] = "PostToolUseFailure",
            ["tool_name"] = "Bash",
            ["tool_input"] = new JsonObject { ["command"] = "dotnet build" },
            ["error"] = error,
        }.ToJsonString()));

        var usage = new AttemptUsageLog(p.Root, TextWriter.Null).ReadAll();
        var prompt = usage.Single(u => u.Tool == AttemptHook.PromptTool);
        Assert.Equal("s1", prompt.Session);
        Assert.Contains(prompt.Shown!, s => s.Id.EndsWith(withSignature, StringComparison.Ordinal) && s.Signature == ErrorSignature.Create(error));
        Assert.Contains(prompt.Shown!, s => s.Id.EndsWith(noSignature, StringComparison.Ordinal) && s.Signature is null);
        var failure = usage.Single(u => u.Tool == AttemptHook.FailureTool);
        Assert.Equal(ErrorSignature.Create(error), failure.Signature);

        // The prompt showed both; the same error came back afterwards in the same session.
        var w = AttemptReport.Warnings(usage);
        Assert.Equal(1, w.FailedAgain);
        Assert.Equal(1, w.NoSignal);
        Assert.Contains("hook warnings: 2 (did not prevent the failure: 1, no repeat: 0, no signal: 1)",
            AttemptReport.Stats(store.LoadAll(), usage));
        Assert.Contains("records shown more than once: 1", AttemptReport.Stats(store.LoadAll(), usage));
    }

    [Fact]
    public void Unwarned_CountsEachSignatureOncePerSession_AndWhetherItCameBack()
    {
        List<UsageEntry> usage =
        [
            Failure(0, "s1", "sigA"),                         // no warning before: counts
            Failure(1, "s1", "sigA"),                         // came back
            Failure(2, "s1", "sigB"),                         // counts, never came back
            Shown(3, "s2", ("x", "sigC")),
            Failure(4, "s2", "sigC"),                         // warned before: not in the baseline
            Failure(5, "s2", "sigA"),                         // other session: counts again
            new(T0.AddMinutes(6), AttemptHook.FailureTool, "q", 1, 11, true, "s3", "sigD"), // found something: not in the baseline
        ];

        Assert.Equal(new AttemptReport.UnwarnedCounts(Total: 3, RepeatedLater: 1), AttemptReport.Unwarned(usage));
    }
}
