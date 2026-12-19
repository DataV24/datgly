using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Datgly.Core;

namespace Datgly.Tests;

/// <summary>
/// Runs alone, after the parallel tests: on a 2-core CI runner the other tests would also be measured
/// by the 2-second limit below and would starve the hook's threads. The limit itself stays as it is.
/// </summary>
[CollectionDefinition(nameof(AttemptHookTests), DisableParallelization = true)]
public sealed class AttemptHookCollection;

[Collection(nameof(AttemptHookTests))]
public class AttemptHookTests
{
    private const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";
    private const string BuildError = "Exit code 1\nsrc/App/Program.cs(12,5): error CS0246: The type or namespace name 'Foo' could not be found";

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj((Sqlite, "9.0.4")));
        var store = new AttemptStore(p.Root);
        return (p, store, new AttemptLogger(store, _ => new SourceInfo("abc1234", "Ana"), "C:/nohome"));
    }

    private static AttemptHook Hook(string root, DateTimeOffset? now = null) =>
        new(root, TextWriter.Null, now is null ? null : () => now.Value, "C:/nohome");

    private static string Failure(string session, string error, string command = "dotnet build", string tool = "Bash") =>
        new JsonObject
        {
            ["session_id"] = session,
            ["hook_event_name"] = "PostToolUseFailure",
            ["tool_name"] = tool,
            ["tool_input"] = new JsonObject { ["command"] = command },
            ["error"] = error,
            ["is_interrupt"] = false,
        }.ToJsonString();

    private static string Stop(string session, bool active = false) =>
        new JsonObject { ["session_id"] = session, ["hook_event_name"] = "Stop", ["stop_hook_active"] = active }.ToJsonString();

    private static (int Code, string Stdout) RunProcessLike(string root, string input, TextWriter? warnings = null)
    {
        var stdout = new StringWriter();
        var code = AttemptHook.Run(root, new MemoryStream(Encoding.UTF8.GetBytes(input)), stdout, warnings ?? TextWriter.Null);
        return (code, stdout.ToString());
    }

    [Fact]
    public void Failure_WithKnownError_ReturnsAdditionalContextWithTheRecordLine()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var id = logger.Log(new LogRequest("Build the app", "Add using Foo.Core", "failed", "Foo lives in another assembly",
            [Sqlite], Error: "error CS0246: The type or namespace name 'Foo' could not be found"))[^8..];

        var (code, stdout) = RunProcessLike(p.Root, Failure("s1", BuildError));

        Assert.Equal(0, code);
        using var doc = JsonDocument.Parse(stdout);
        var output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("PostToolUseFailure", output.GetProperty("hookEventName").GetString());
        var lines = output.GetProperty("additionalContext").GetString()!.Split('\n');
        Assert.Equal(2, lines.Length);
        Assert.Equal(AttemptHook.ContextHeader, lines[0]);
        Assert.Equal($"[{id}] FAILED 1 report | VALID | Add using Foo.Core | cause: Foo lives in another assembly | goal: Build the app", lines[1]);
    }

    [Fact]
    public void Failure_WithoutRecords_PrintsNothing_ButSavesTheFailure()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p.Root);

        var (code, stdout) = RunProcessLike(p.Root, Failure("s1", BuildError));

        Assert.Equal(0, code);
        Assert.Equal("", stdout);
        var saved = JsonDocument.Parse(File.ReadAllLines(hook.FailuresPath).Single()).RootElement;
        Assert.Equal("s1", saved.GetProperty("sessionId").GetString());
        Assert.Equal("dotnet build", saved.GetProperty("command").GetString());
        Assert.Equal(ErrorSignature.Create(AttemptHook.ErrorExcerpt(BuildError)), saved.GetProperty("signature").GetString());
        Assert.StartsWith("src/App/Program.cs(12,5): error CS0246", saved.GetProperty("error").GetString());
    }

    [Fact]
    public void Failure_OfOtherTools_OrInterrupted_IsIgnored()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p.Root);

        Assert.Null(hook.Handle(Failure("s1", BuildError, tool: "Edit")));
        var interrupted = JsonNode.Parse(Failure("s1", BuildError))!;
        interrupted["is_interrupt"] = true;
        Assert.Null(hook.Handle(interrupted.ToJsonString()));
        Assert.False(File.Exists(hook.FailuresPath));
    }

    [Fact]
    public void Failure_HidesSecretCommands_TrimsTo120_AndDropsOldEntries()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var now = DateTimeOffset.UtcNow;
        Hook(p.Root, now.AddDays(-8)).Handle(Failure("old", BuildError));

        var hook = Hook(p.Root, now);
        hook.Handle(Failure("s1", BuildError, "curl -H \"Authorization: Bearer abc123\" https://x"));
        hook.Handle(Failure("s1", BuildError, "echo " + new string('x', 300)));

        var saved = File.ReadAllLines(hook.FailuresPath).Select(l => JsonDocument.Parse(l).RootElement).ToList();
        Assert.Equal(2, saved.Count);
        Assert.All(saved, s => Assert.Equal("s1", s.GetProperty("sessionId").GetString()));
        Assert.Equal(AttemptHook.Hidden, saved[0].GetProperty("command").GetString());
        Assert.Equal(AttemptHook.MaxCommand, saved[1].GetProperty("command").GetString()!.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{broken")]
    [InlineData("null")]
    [InlineData("[1, 2]")]
    [InlineData("{\"hook_event_name\":\"SessionStart\",\"session_id\":\"s1\"}")]
    [InlineData("{\"hook_event_name\":\"PostToolUseFailure\",\"tool_name\":\"Bash\"}")]
    [InlineData("{\"hook_event_name\":\"Stop\"}")]
    public void BrokenEmptyOrUnknownInput_PrintsNothing_AndExitsZero(string input)
    {
        using var p = new TempProject();
        var (code, stdout) = RunProcessLike(p.Root, input);
        Assert.Equal(0, code);
        Assert.Equal("", stdout);
    }

    [Fact]
    public void Stop_AfterTheSameErrorTwice_WithoutLog_AsksToContinueOnce()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p.Root);
        hook.Handle(Failure("s1", BuildError));
        hook.Handle(Failure("s1", BuildError, "dotnet build -c Release"));
        hook.Handle(Failure("s2", BuildError)); // another session does not count

        var answer = hook.Handle(Stop("s1"));

        Assert.NotNull(answer);
        using var doc = JsonDocument.Parse(answer);
        Assert.Equal("block", doc.RootElement.GetProperty("decision").GetString());
        Assert.Equal(
            "This session hit the same error 2 times (src/App/Program.cs(12,5): error CS0246: The type or namespace name 'Foo' could not be found). " +
            "If it took 2 or more tries to fix, call mcp__datgly__log_attempt now: log the failed attempt and, " +
            "if a fix worked, also log it as worked with the concrete change in attempt (which file, what changed). Otherwise finish.",
            doc.RootElement.GetProperty("reason").GetString());

        // Asked once: a later Stop in the same session stays quiet, and other sessions never had 2 failures.
        Assert.Null(hook.Handle(Stop("s1")));
        Assert.Null(hook.Handle(Stop("s2")));
    }

    [Fact]
    public void Stop_WithStopHookActive_AsksNothing()
    {
        var (p, _, _) = Setup();
        using var __ = p;
        var hook = Hook(p.Root);
        hook.Handle(Failure("s1", BuildError));
        hook.Handle(Failure("s1", BuildError));

        Assert.Null(hook.Handle(Stop("s1", active: true)));
    }

    [Fact]
    public void Stop_AfterLogAttempt_AsksNothing()
    {
        var (p, _, logger) = Setup();
        using var __ = p;
        var hook = Hook(p.Root, DateTimeOffset.UtcNow.AddMinutes(-1));
        hook.Handle(Failure("s1", BuildError));
        hook.Handle(Failure("s1", BuildError));
        logger.Log(new LogRequest("Build the app", "Reference Foo.Core project", "worked", "Foo lives in Foo.Core"));

        Assert.True(File.Exists(AttemptHook.LastLogPath(new AttemptStore(p.Root))));
        Assert.Null(hook.Handle(Stop("s1")));
    }

    [Fact]
    public void Hook_AnswersInUnderTwoSeconds_With1000Records()
    {
        var (p, store, _) = Setup();
        using var __ = p;
        for (var i = 0; i < 1000; i++)
        {
            store.Save(new AttemptRecord
            {
                Goal = $"Goal number {i} for the build",
                Attempt = $"Attempt {i}: change setting {i}",
                Outcome = i % 2 == 0 ? AttemptOutcome.Failed : AttemptOutcome.Worked,
                Cause = $"Cause {i} explained briefly",
                Conditions = new() { [Sqlite] = "9.0.4" },
                ErrorSignature = i == 500 ? ErrorSignature.Create(AttemptHook.ErrorExcerpt(BuildError)) : null,
            });
        }

        var warnings = new StringWriter();
        var watch = Stopwatch.StartNew();
        var (code, stdout) = RunProcessLike(p.Root, Failure("s1", BuildError), warnings);
        var (stopCode, _) = RunProcessLike(p.Root, Stop("s1"), warnings);
        watch.Stop();

        Assert.Equal(0, code);
        Assert.Equal(0, stopCode);
        Assert.True(stdout.Contains(AttemptHook.ContextHeader, StringComparison.Ordinal), $"no context; the hook said: {warnings}");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed.TotalMilliseconds} ms");
    }

    [Fact]
    public void ErrorExcerpt_SkipsExitCode_AndPrefersErrorLines()
    {
        Assert.Equal("boom", AttemptHook.ErrorExcerpt("Exit code 2\nboom"));
        Assert.Equal("x.cs(1,1): error CS1002: ; expected",
            AttemptHook.ErrorExcerpt("Exit code 1\nRestore complete\nx.cs(1,1): error CS1002: ; expected\nx.cs(1,1): error CS1002: ; expected\nTime Elapsed 00:00:01"));
    }
}
