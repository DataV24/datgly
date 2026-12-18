using System.Text.Json;
using System.Text.Json.Nodes;
using AttemptMemory.Core;

namespace AttemptMemory.Tests;

public class PromptHookTests
{
    private static string Prompt(string text) =>
        new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = "UserPromptSubmit", ["prompt"] = text }.ToJsonString();

    private static (TempProject Project, AttemptHook Hook) Setup()
    {
        var p = new TempProject();
        var store = new AttemptStore(p.Root);
        new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome")
            .Log(new LogRequest("Enable inventory sync", "Add Inventory to modules.txt", "worked", "Only listed modules compile"));
        return (p, new AttemptHook(p.Root, TextWriter.Null, homePath: "C:/nohome"));
    }

    [Fact]
    public void Prompt_WithAKnownTask_AddsTheLinesAsContext()
    {
        var (p, hook) = Setup();
        using var disposable = p;

        var answer = hook.Handle(Prompt("Please enable the inventory sync"));

        using var doc = JsonDocument.Parse(answer!);
        var output = doc.RootElement.GetProperty("hookSpecificOutput");
        Assert.Equal("UserPromptSubmit", output.GetProperty("hookEventName").GetString());
        var lines = output.GetProperty("additionalContext").GetString()!.Split('\n');
        Assert.Equal(AttemptHook.PromptHeader, lines[0]);
        Assert.Contains("WORKED x1", lines[1]);
        Assert.EndsWith(AttemptSearch.ApplyWorked, lines[1]);
    }

    [Theory]
    [InlineData("Rename the product list page")]
    [InlineData("")]
    public void Prompt_WithNothingKnown_PrintsNothing(string text)
    {
        var (p, hook) = Setup();
        using var disposable = p;

        Assert.Null(hook.Handle(Prompt(text)));
    }

    [Fact]
    public void Stats_CountsPromptHooks_WithAndWithoutResults()
    {
        var (p, hook) = Setup();
        using var disposable = p;
        hook.Handle(Prompt("Please enable the inventory sync"));
        hook.Handle(Prompt("Rename the product list page"));

        var stdout = new StringWriter();
        var options = AttemptCommandLine.Parse(["--stats", "--project", p.Root], p.Root, out var __)!;
        AttemptCommandLine.RunReport(options, stdout, TextWriter.Null);

        Assert.Contains("hook prompts seen: 2 (with results: 1)", stdout.ToString());
    }
}
