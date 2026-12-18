using AttemptMemory.Core;

namespace AttemptMemory.Tests;

public class AttemptStoreTests
{
    private static AttemptRecord Rec(string id) => new()
    {
        Id = id, Goal = "goal", Attempt = "attempt", Cause = "cause", Outcome = AttemptOutcome.Failed,
    };

    [Fact]
    public void SavesIndentedJson_OneFilePerRecord()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        var r = Rec(Guid.CreateVersion7().ToString("N"));
        store.Save(r);

        var path = Path.Combine(p.Root, ".attempts", "records", r.Id + ".json");
        Assert.True(File.Exists(path));
        Assert.Contains("\n  \"goal\": \"goal\"", File.ReadAllText(path).ReplaceLineEndings("\n"));
        Assert.Contains("\"outcome\": \"failed\"", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(store.RecordsDirectory));
        Assert.Equal(r with { }, store.LoadAll().Single() with { Conditions = r.Conditions, Files = r.Files });
    }

    [Fact]
    public void NeverOverwritesARecord()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        var r = Rec(Guid.CreateVersion7().ToString("N"));
        store.Save(r);
        Assert.Throws<InvalidOperationException>(() => store.Save(r with { Goal = "changed" }));
        Assert.Equal("goal", store.LoadAll().Single().Goal);
    }

    [Fact]
    public void DamagedJson_IsSkipped_WithWarningOnStderr()
    {
        using var p = new TempProject();
        var warnings = new StringWriter();
        var store = new AttemptStore(p.Root, warnings);
        store.Save(Rec(Guid.CreateVersion7().ToString("N")));
        p.Write(".attempts/records/broken.json", "{ \"id\": \"abc\", \"goal\": ");

        var all = store.LoadAll();

        Assert.Single(all);
        Assert.Contains("skipped damaged record broken.json", warnings.ToString());
    }

    [Fact]
    public void ResolveShortId_FindsTheRecord()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        var r = Rec(Guid.CreateVersion7().ToString("N"));
        store.Save(r);
        Assert.Equal(r.Id, store.ResolveShortId(r.ShortId));
        Assert.Equal(r.Id, store.ResolveShortId($"[{r.ShortId}]"));
    }

    [Fact]
    public void ResolveShortId_Ambiguous_Throws()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        store.Save(Rec("aaaaaaaaaaaaaaaaaaaaaaaa12345678"));
        store.Save(Rec("bbbbbbbbbbbbbbbbbbbbbbbb12345678"));

        var ex = Assert.Throws<AttemptValidationException>(() => store.ResolveShortId("12345678"));
        Assert.Contains("matches 2 records", ex.Message);
    }

    [Fact]
    public void ResolveShortId_Unknown_Throws()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        var ex = Assert.Throws<AttemptValidationException>(() => store.ResolveShortId("deadbeef"));
        Assert.Contains("no record matches", ex.Message);
    }
}
