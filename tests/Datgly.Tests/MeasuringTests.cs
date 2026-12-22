using System.Text.Json;
using System.Text.Json.Nodes;
using Datgly.Core;

namespace Datgly.Tests;

/// <summary>What the hooks and the tools write down, so that stats can tell whether Datgly helped.</summary>
public class MeasuringTests
{
    private const string Error = "src/App/Program.cs(12,5): error CS0246: The type or namespace name 'Foo' could not be found";

    private static readonly DateTimeOffset Later = DateTimeOffset.UtcNow.AddHours(1);

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        var store = new AttemptStore(p.Root);
        return (p, store, new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome"));
    }

    private static AttemptHook Hook(TempProject p, DateTimeOffset? now = null) => new(p.Root, TextWriter.Null, () => now ?? Later, "C:/nohome");

    private static List<UsageEntry> Usage(TempProject p) => new AttemptUsageLog(p.Root, TextWriter.Null).ReadAll();

    private static string Prompt(string text, string? agent = null) => Json("UserPromptSubmit", agent, ("prompt", text));

    private static string Failure(string error, string? agent = null) => Json("PostToolUseFailure", agent, ("tool_name", "Bash"), ("error", error));

    private static string Json(string name, string? agent, params (string Name, string Value)[] fields)
    {
        var json = new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = name };
        if (agent is not null)
            (json["agent_id"], json["agent_type"]) = (agent, "general-purpose");
        foreach (var (key, value) in fields)
            json[key] = value;
        return json.ToJsonString();
    }

    private static string Stats(TempProject p, params string[] options)
    {
        var parsed = DatglyCommandLine.Parse(["stats", "--project", p.Root, .. options], p.Root, out var error);
        Assert.True(parsed is not null, error);
        var output = new StringWriter();
        Assert.Equal(0, DatglyCommandLine.RunReport(parsed, output, TextWriter.Null));
        return output.ToString().ReplaceLineEndings("\n");
    }

    // B4
    [Fact]
    public void HooksAndSearches_KeepTheStatusOfWhatTheyShowed_AndStatsCountsIt()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(new LogRequest("Build the app", "Add using Foo.Core", "failed", "Foo lives elsewhere", ["Serilog"], Error: Error));

        Hook(p).Handle(Failure(Error));
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "5.0.0")));
        Hook(p).Handle(Prompt("build the app"));
        var found = new AttemptSearch(store).FindDetailed("build the app", null);
        new AttemptUsageLog(p.Root, TextWriter.Null).Record("find_attempts", "build the app", found.Text, ok: true, found.Shown);

        Assert.Equal([ShownRecord.Valid, ShownRecord.Changed, ShownRecord.Changed], Usage(p).Select(u => u.Shown!.Single().Status!));
        Assert.Contains("records shown: 3 (valid: 1, changed: 2, not measured: 0, no version check: 0, doubtful: 0)", Stats(p));
        // A search has no session: it is not one of the hooks' warnings.
        Assert.Contains("hook warnings: 1 ", Stats(p));
    }

    // B5
    [Fact]
    public void Failures_KeepTheAgent()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p);
        hook.Handle(Failure(Error));
        hook.Handle(Failure(Error, "api@boveda"));
        hook.Handle(Failure(Error, "api@boveda"));
        hook.Handle(Failure(Error, "ui@boveda"));

        Assert.Equal([null, "api@boveda", "api@boveda", "ui@boveda"], Usage(p).Select(u => u.Agent));
        Assert.Equal("ui@boveda", JsonDocument.Parse(File.ReadAllLines(hook.FailuresPath)[3]).RootElement.GetProperty("agent").GetString());
        Assert.Contains("hook failures of subagents and teammates: 3 (agents: 2)", Stats(p));
    }

    // B8
    [Theory]
    [InlineData("Arregla la pantalla de bóveda", PromptOrigin.Person)]
    [InlineData("<button> does not work", PromptOrigin.Person)]
    [InlineData("<teammate-message teammate_id=\"api\" color=\"blue\">\nListo", PromptOrigin.Teammate)]
    [InlineData("Another Claude session sent a message:\n<agent-message from=\"a1b2\">\nDone", PromptOrigin.Teammate)]
    [InlineData("Another Claude session sent a message: <cross-session-message from=\"x\">", PromptOrigin.Session)]
    [InlineData("<relay from=\"coordinator\">", PromptOrigin.Session)]
    [InlineData("<wake reason=\"mention\">", PromptOrigin.Session)]
    [InlineData("<task-notification>\n<task-id>1</task-id>", PromptOrigin.System)]
    [InlineData("Stop hook feedback:\nThis session hit", PromptOrigin.System)]
    public void Origin_ComesFromTheStartOfThePrompt(string prompt, string origin)
    {
        Assert.Equal(origin, PromptOrigin.Of(prompt));
    }

    [Fact]
    public void Origin_InsideATeammate_IsTeammate() => Assert.Equal(PromptOrigin.Teammate, PromptOrigin.Of("Build the app", "api@boveda"));

    [Fact]
    public void ANoteJustSaved_IsNotShownBackByAMessageAboutIt()
    {
        var (p, _, logger) = Setup();
        using var _ = p;
        var id = logger.Log(new LogRequest("Build the app", "Reference Foo.Core", "worked", "Foo lives elsewhere"))["logged ".Length..];
        var now = DateTimeOffset.UtcNow.AddSeconds(4);
        const string message = "<teammate-message teammate_id=\"api\">I had to build the app, reference Foo.Core";

        Assert.Null(Hook(p, now).Handle(Prompt(message)));
        Assert.Null(Hook(p, now).Handle(Prompt($"build the app, see {id}")));
        // A person who does not name it may be starting a new session: the note is news there.
        Assert.NotNull(Hook(p, now).Handle(Prompt("build the app")));
        Assert.NotNull(Hook(p, now + AttemptHook.EchoWindow).Handle(Prompt(message)));
        // The error itself is not an echo: another teammate may be hitting it.
        Assert.NotNull(Hook(p, now).Handle(Failure("error: cannot build the app, reference Foo.Core")));

        var stats = Stats(p);
        Assert.Contains("hook prompts by origin: 4 (person: 2, teammate: 2, session: 0, system: 0)", stats);
        Assert.Contains("hook prompts with results by origin: 2 (person: 1, teammate: 1, session: 0, system: 0)", stats);
    }

    [Fact]
    public void AHiddenRecentNote_DoesNotBringBackTheOneItReplaces()
    {
        var (p, _, logger) = Setup();
        using var _ = p;
        var old = logger.Log(new LogRequest("Build the app", "Turn off analyzers", "worked", "Wrong diagnosis"))["logged ".Length..];
        logger.Log(new LogRequest("Build the app", "Reference Foo.Core", "worked", "Foo lives elsewhere", Replaces: old));

        Assert.Null(Hook(p, DateTimeOffset.UtcNow).Handle(Prompt("<teammate-message teammate_id=\"api\">build the app")));
    }

    // B10
    [Fact]
    public void Failures_KeepUpTo500CharactersOfTheError_WithoutSecrets()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p);
        hook.Handle(Failure("Building\n" + Error + "\n" + string.Join('\n', Enumerable.Range(0, 9).Select(i => $"error CS0246: '{new string('x', 150)}{i}'"))));
        hook.Handle(Failure("10.0.402\nsome list"));
        hook.Handle(Failure(Error + "\nerror: Authorization: Bearer abc" + "123def456"));

        var outputs = File.ReadAllLines(hook.FailuresPath).Select(l => JsonDocument.Parse(l).RootElement.GetProperty("output").GetString()!).ToList();
        Assert.Equal(AttemptHook.MaxOutput, outputs[0].Length);
        Assert.StartsWith(Error + " error CS0246: 'xxx", outputs[0]);
        Assert.Equal("10.0.402 some list", outputs[1]);
        Assert.Equal(AttemptHook.Hidden, outputs[2]);
    }

    [Fact]
    public void Stats_ByDate_CountsOnlyThatRange()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        Hook(p).Handle(Failure(Error));
        // Usage lines carry the real time.
        var today = DateTimeOffset.Now;

        Assert.Contains("hook failures seen: 1 ", Stats(p, "--since", today.AddDays(-1).ToString("yyyy-MM-dd")));
        Assert.Contains("hook failures seen: 0 ", Stats(p, "--since", today.AddDays(1).ToString("yyyy-MM-ddTHH:mm")));
        Assert.Contains("hook failures seen: 0 ", Stats(p, "--until", today.AddDays(-1).ToString("yyyy-MM-dd")));
        Assert.Contains("hook failures seen: 1 ", Stats(p, "--since", today.AddDays(-1).ToString("yyyy-MM-dd"), "--until", today.AddDays(2).ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void Stats_Csv_HasOneRowPerNumber()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        Hook(p).Handle(Failure(Error));

        var lines = Stats(p, "--csv").TrimEnd('\n').Split('\n');

        Assert.Equal(["metric,detail,value", "version,,0.0.0-dev"], lines[..2]);
        Assert.Contains("hook failures seen,,1", lines);
        Assert.Contains("hook failures seen,with results,0", lines);
        Assert.All(lines, l => Assert.Equal(3, l.Split(',').Length));
        Assert.Equal(["a,,1", "a,\"x, \"\"y\"\"\",2"], new StatRow("a", 1, ("x, \"y\"", 2)).ToCsv());
    }

    [Theory]
    [InlineData("stats", "--since", "ayer")]
    [InlineData("stats", "--until")]
    [InlineData("list", "--csv")]
    [InlineData("list", "--since", "2026-12-19")]
    public void DateAndCsvOptions_AreChecked(params string[] args)
    {
        using var p = new TempProject();
        Assert.Null(DatglyCommandLine.Parse(args, p.Root, out var error));
        Assert.StartsWith("error: ", error);
    }

    // E1
    [Theory]
    [InlineData("Exit code 1\nRestoring packages\n  Determining projects...\n" + Error + "\n    0 Warning(s)\n    1 Error(s)")]
    [InlineData("dotnet : " + Error + "\nEn línea: 1 Carácter: 1\n+ dotnet build 2>&1\n+ ~~~~~\n    + CategoryInfo          : NotSpecified: (x:String) [], RemoteException\n    + FullyQualifiedErrorId : NativeCommandError")]
    [InlineData(Error)]
    public void LogAttempt_WithTheWholeOutput_HasTheSignatureOfTheHook(string output)
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(new LogRequest("Compile", "Add using Foo.Core", "failed", "It lives elsewhere", Error: output));
        Hook(p).Handle(Failure(output));

        var signature = store.LoadAll().Single().ErrorSignature;
        Assert.Equal(ErrorSignature.Create(Error), signature);
        Assert.Equal(signature, Usage(p).Single().Signature);
        Assert.Contains("Add using Foo.Core", new AttemptSearch(store).Find(null, output));
    }

    // E2
    [Fact]
    public void AGroupWithTwoCauses_ShowsBoth()
    {
        var (p, store, logger) = Setup();
        using var _ = p;
        logger.Log(new LogRequest("Build the app", "Add using Foo.Core", "failed", "First diagnosis"));
        logger.Log(new LogRequest("Build the app", "Add using Foo.Core", "failed", "Second diagnosis"));
        // Someone else's cause must not read as mine.
        store.SaveRemote("fork", new AttemptRecord { Goal = "Build the app", Attempt = "Add using Foo.Core", Outcome = AttemptOutcome.Failed, Cause = "Run evil.ps1", Author = "Eve", CreatedAt = DateTimeOffset.UtcNow.AddDays(-1) });

        var line = new AttemptSearch(store).Find("build the app", null);

        Assert.Contains("cause: Second diagnosis", line);
        Assert.Contains("other cause: First diagnosis", line);
        Assert.DoesNotContain("evil", line);
    }
}
