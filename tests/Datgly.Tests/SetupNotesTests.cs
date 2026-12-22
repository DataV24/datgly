using System.Text.Json.Nodes;
using Datgly.Core;
using Datgly.Core.Install;

namespace Datgly.Tests;

/// <summary>Notes about the computer when a session starts, and the warning about a note that looks like another.</summary>
public class SetupNotesTests
{
    private static readonly LogRequest NoPython = new("Generate test vectors with a script", "Run python in Bash", "failed",
        "Python is not installed, only the Microsoft Store alias", ["@os"]);

    private static (TempProject Project, AttemptStore Store, AttemptLogger Logger) Setup()
    {
        var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        var store = new AttemptStore(p.Root);
        return (p, store, new AttemptLogger(store, _ => new SourceInfo(null, "Ana"), "C:/nohome"));
    }

    private static string? Start(TempProject p, string name = "SessionStart", string? source = "startup", string? agent = null)
    {
        var json = new JsonObject { ["session_id"] = "s1", ["hook_event_name"] = name };
        if (source is not null) json["source"] = source;
        if (agent is not null) (json["agent_id"], json["agent_type"]) = (agent, "general-purpose");
        var answer = new AttemptHook(p.Root, TextWriter.Null, homePath: "C:/nohome").Handle(json.ToJsonString());
        if (answer is null) return null;
        var output = JsonNode.Parse(answer)!["hookSpecificOutput"]!;
        Assert.Equal(name, output["hookEventName"]!.GetValue<string>());
        return output["additionalContext"]!.GetValue<string>();
    }

    [Fact]
    public void SessionStart_ShowsOnlyNotesAboutTheComputer()
    {
        var (p, _, logger) = Setup();
        using var _p = p;
        logger.Log(NoPython);
        logger.Log(new LogRequest("Write logs to a file", "Use the File sink", "failed", "Package missing", ["Serilog"]));
        logger.Log(new LogRequest("Edit the sync code", "Use sed", "failed", "It rewrote the file", ["@os"], ["App.csproj"]));

        var text = Start(p)!;

        Assert.StartsWith(AttemptHook.StartHeader, text);
        Assert.Contains("Run python in Bash", text);
        Assert.DoesNotContain("File sink", text);
        Assert.DoesNotContain("Use sed", text);
    }

    [Theory]
    [InlineData("startup", true)]
    [InlineData("clear", true)]
    [InlineData("compact", true)]
    [InlineData("resume", false)]
    [InlineData("fork", false)]
    public void SessionStart_DoesNotRepeatWhatTheTranscriptHas(string source, bool shows)
    {
        var (p, _, logger) = Setup();
        using var _p = p;
        logger.Log(NoPython);
        Assert.Equal(shows, Start(p, source: source) is not null);
    }

    [Fact]
    public void SubagentStart_ShowsThem_AndStatsCountsBoth()
    {
        var (p, _, logger) = Setup();
        using var _p = p;
        logger.Log(NoPython);
        Assert.NotNull(Start(p));
        Assert.Contains("Run python", Start(p, "SubagentStart", null, "a1"));

        var usage = new AttemptUsageLog(p.Root, TextWriter.Null).ReadAll().Where(u => u.Tool == AttemptHook.StartTool).ToList();
        Assert.Equal([null, "a1"], usage.Select(u => u.Agent is null ? null : "a1"));
        Assert.All(usage, u => Assert.Equal(1, u.Results));
    }

    [Fact]
    public void SessionStart_WithNothingToShow_SaysNothing()
    {
        var (p, store, logger) = Setup();
        using var _p = p;
        Assert.Null(Start(p));
        logger.Log(NoPython);
        var note = store.LoadAll().Single();
        // Logged on another system: it no longer applies here.
        File.Delete(Directory.GetFiles(store.AttemptsDirectory, "*.json", SearchOption.AllDirectories).Single(f => f.Contains(note.Id)));
        store.Save(note with { Conditions = new(StringComparer.OrdinalIgnoreCase) { ["@os"] = "another" } });
        Assert.Null(Start(p));
    }

    // Two agents of the test project wrote these about the same thing, 20 minutes apart.
    private static readonly LogRequest SedNote = new("Editar archivos de src/Sync con sed en Git Bash sin cambiar los fines de línea",
        "Tras sed -i, contar CR/LF contra HEAD con tr y restaurar con dos2unix", "worked",
        "En HEAD son LF aunque git ls-files --eol diga i/mixed; unix2dos dejó el diff reescrito entero", ["@os"]);

    private static readonly LogRequest ScriptNote = new("Editar archivos de app/ con un script sin reescribir todos los finales de línea",
        "Alinear con git show HEAD y conservar el fin de cada línea", "worked",
        "El índice tiene finales mezclados (i/mixed); uniformar a CRLF marca el archivo entero como cambiado en git diff", ["@os"]);

    [Fact]
    public void Log_NamesTheRecordThatLooksLikeIt()
    {
        var (p, store, logger) = Setup();
        using var _p = p;
        logger.Log(SedNote);
        var first = store.LoadAll().Single();

        var answer = logger.Log(ScriptNote);

        Assert.StartsWith("logged ", answer);
        Assert.Contains($"similar to [{first.ShortId}]", answer);
        Assert.Equal(2, store.LoadAll().Count);
    }

    [Fact]
    public void Log_DoesNotNameUnrelatedRecords_NorTheFixOfTheSameThing()
    {
        var (p, store, logger) = Setup();
        using var _p = p;
        logger.Log(SedNote);
        Assert.DoesNotContain("similar", logger.Log(NoPython));
        Assert.DoesNotContain("similar", logger.Log(ScriptNote with { Outcome = "failed" }));
        var first = store.LoadAll().Single(r => r.Attempt == SedNote.Attempt);
        Assert.DoesNotContain("similar", logger.Log(ScriptNote with { Replaces = first.ShortId }));
    }

    [Fact]
    public void Update_AddsTheNewHooks_ToAProjectInstalledByAnEarlierVersion()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("earlier", git: true);
        Assert.Equal(0, s.Install(p));
        var path = Path.Combine(p, ".claude", "settings.local.json");
        var settings = Settings.Read(path);
        settings["hooks"]!.AsObject().Remove("SessionStart");
        settings["hooks"]!.AsObject().Remove("SubagentStart");
        File.WriteAllBytes(path, Settings.ToBytes(settings));

        Assert.Equal(0, s.Update(s.Exe));

        Assert.All(Settings.HookEvents, e => Assert.Single(Settings.Read(path)["hooks"]![e]!.AsArray()));
    }

    [Fact]
    public void Update_DoesNotPutBackAHookTheUserTookOut()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("less", git: true);
        Assert.Equal(0, s.Install(p));
        var path = Path.Combine(p, ".claude", "settings.local.json");
        var settings = Settings.Read(path);
        settings["hooks"]!.AsObject().Remove("Stop");
        File.WriteAllBytes(path, Settings.ToBytes(settings));

        s.Update(s.Exe);

        Assert.Null(Settings.Read(path)["hooks"]!["Stop"]);
    }
}
