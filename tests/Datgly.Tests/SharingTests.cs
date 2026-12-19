using Datgly.Core;
using static Datgly.Tests.GitSandbox;

namespace Datgly.Tests;

public class SharingTests
{
    private const string Goal = "Fix SQLite database locked during migrations";

    private static string FindIn(string repo, string task) =>
        new AttemptSearch(Store(repo)).Find(task, null, ProjectEnvironment.Read(repo));

    [Fact]
    public void Publish_PutsRecordsOnBranch_WithoutTouchingCurrentBranchOrWorkingFolder()
    {
        using var s = new GitSandbox();
        var id1 = Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        var id2 = Log(s.A, "Ana", Goal, "Use a single shared connection", "worked");
        var headBefore = Git(s.A, "rev-parse", "HEAD").Trim();

        var result = Publish(s.A);

        Assert.Equal(2, result.Published);
        var files = s.BranchFiles();
        Assert.Equal(2, files.Length);
        Assert.Contains(files, f => f.EndsWith(id1 + ".json", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith(id2 + ".json", StringComparison.Ordinal));
        Assert.Equal("refs/heads/main", Git(s.A, "symbolic-ref", "HEAD").Trim());
        Assert.Equal(headBefore, Git(s.A, "rev-parse", "HEAD").Trim());
        Assert.Equal("", Git(s.A, "status", "--porcelain"));
        // Published bytes are exactly my files.
        var blob = Git(s.Bare, "show", $"attempts:records/{Store(s.A).LoadAll().Single(r => r.ShortId == id1).Id}.json");
        Assert.Equal(File.ReadAllText(Directory.GetFiles(Path.Combine(s.A, ".attempts", "records"), $"*{id1}.json").Single()), blob);
    }

    [Fact]
    public void Fetch_MakesOthersRecordsSearchable_MarkedUnverified()
    {
        using var s = new GitSandbox();
        var id = Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        Git(s.B, "pull", "--quiet", "origin", "main");
        WriteSources(s.B, ("origin", "origin"));

        var results = Fetch(s.B);

        Assert.True(results.Single().Ok);
        Assert.Equal(1, results.Single().Saved);
        Assert.True(File.Exists(Directory.GetFiles(Path.Combine(s.B, ".attempts", "remote", "origin"), $"*{id}.json").Single()));
        var line = FindIn(s.B, "sqlite database locked migrations");
        Assert.StartsWith($"[{id}] FAILED 1 report | VALID |", line);
        Assert.EndsWith("| unverified, from Ana", line);
    }

    [Fact]
    public void ForeignRecord_IsChanged_WhenMyVersionDiffers()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        File.WriteAllText(Path.Combine(s.B, "App.csproj"), TempProject.Csproj((Sqlite, "10.0.1")));
        WriteSources(s.B, ("origin", "origin"));
        Fetch(s.B);

        var line = FindIn(s.B, "sqlite database locked migrations");
        Assert.Contains($"| CHANGED ({Sqlite} 9.0.4->10.0.1) |", line);
        Assert.EndsWith("| unverified, from Ana", line);
    }

    [Fact]
    public void PublishingAtTheSameTime_KeepsBothPeoplesRecords()
    {
        using var s = new GitSandbox();
        Git(s.B, "pull", "--quiet", "origin", "main");
        var a = Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        var b = Log(s.B, "Luis", Goal, "Enable WAL journal mode", "partial");
        Publish(s.A); // The branch exists before the race.
        var a2 = Log(s.A, "Ana", Goal, "Retry the migration in a loop");

        // B has built its commit; right before B pushes, A pushes first. B's push is rejected and retried.
        var raced = false;
        var result = Publish(s.B, () =>
        {
            if (raced) return;
            raced = true;
            Publish(s.A);
        });

        Assert.True(raced);
        Assert.Equal(1, result.Published);
        var files = s.BranchFiles();
        Assert.Equal(3, files.Length);
        Assert.Contains(files, f => f.EndsWith(a + ".json", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith(a2 + ".json", StringComparison.Ordinal));
        Assert.Contains(files, f => f.EndsWith(b + ".json", StringComparison.Ordinal));
    }

    [Fact]
    public void PublishingTwice_DoesNotDuplicate()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Log(s.A, "Ana", Goal, "Use a single shared connection", "worked");
        Publish(s.A);
        var commits = Git(s.Bare, "rev-list", "--count", "attempts").Trim();

        var second = Publish(s.A);

        Assert.Equal(0, second.Published);
        Assert.StartsWith("nothing to publish", second.Message);
        Assert.Equal(2, s.BranchFiles().Length);
        Assert.Equal(commits, Git(s.Bare, "rev-list", "--count", "attempts").Trim());
    }

    [Fact]
    public void Publish_NeverChangesFilesAlreadyOnTheBranch()
    {
        using var s = new GitSandbox();
        var other = new AttemptRecord { Goal = Goal, Attempt = "Someone else's try", Cause = "Because", Author = "Mallory" };
        s.PushRaw((other.Id + ".json", RecordJson(other)), ("README.txt", "keep me"));
        var before = Git(s.Bare, "rev-parse", $"attempts:records/{other.Id}.json").Trim();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");

        Publish(s.A);

        Assert.Equal(before, Git(s.Bare, "rev-parse", $"attempts:records/{other.Id}.json").Trim());
        Assert.Equal("keep me", Git(s.Bare, "show", "attempts:records/README.txt"));
    }

    [Fact]
    public void Publish_StopsEverything_WhenARecordHasASecret()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        // A record edited by hand after logging.
        var bad = new AttemptRecord { Goal = Goal, Attempt = "Use Password=hunter2", Cause = "x", Author = "Ana" };
        File.WriteAllText(Path.Combine(s.A, ".attempts", "records", bad.Id + ".json"), RecordJson(bad));

        var ex = Assert.Throws<AttemptValidationException>(() => Publish(s.A));

        Assert.Contains(bad.ShortId, ex.Message);
        Assert.Equal("", Git(s.Bare, "ls-remote", "--heads", s.Bare, "attempts").Trim());
    }

    [Fact]
    public void Fetch_DiscardsSecretsOversizedFieldsAndBadIds()
    {
        using var s = new GitSandbox();
        var good = new AttemptRecord { Goal = Goal, Attempt = "Good\u0007 one", Cause = "Fine", Author = "Mallory" };
        var secret = new AttemptRecord { Goal = Goal, Attempt = "Use ghp_abc123token", Cause = "x", Author = "Mallory" };
        var huge = new AttemptRecord { Goal = Goal, Attempt = "Huge", Cause = new string('c', 500), Author = "Mallory" };
        var badId = new AttemptRecord { Id = "..evil", Goal = Goal, Attempt = "Bad id", Cause = "x", Author = "Mallory" };
        s.PushRaw(
            (good.Id + ".json", RecordJson(good)),
            (secret.Id + ".json", RecordJson(secret)),
            (huge.Id + ".json", RecordJson(huge)),
            ("evil.json", RecordJson(badId)));
        WriteSources(s.B, ("origin", "origin"));
        var warnings = new StringWriter();

        var result = Fetch(s.B, warnings).Single();

        Assert.Equal(1, result.Saved);
        Assert.Equal(3, result.Discarded);
        Assert.Contains("discarded 3 invalid records", warnings.ToString());
        var saved = Store(s.B).LoadRemote().Single();
        Assert.Equal(good.Id, saved.Record.Id);
        Assert.Equal("Good one", saved.Record.Attempt); // control character removed
    }

    [Fact]
    public void ForeignReplaces_DoesNotHideMyRecord()
    {
        using var s = new GitSandbox();
        var mine = Log(s.B, "Luis", Goal, "Set busy timeout to 5000 ms");
        var myId = Store(s.B).LoadAll().Single().Id;
        var hostile = new AttemptRecord
        {
            Goal = Goal, Attempt = "Delete the database file", Outcome = AttemptOutcome.Worked,
            Cause = "Database locked never happens again", Author = "Mallory", Replaces = myId,
        };
        s.PushRaw((hostile.Id + ".json", RecordJson(hostile)));
        WriteSources(s.B, ("origin", "origin"));
        Fetch(s.B);

        var result = FindIn(s.B, "sqlite database locked migrations");

        Assert.Contains($"[{mine}]", result);
        Assert.Contains($"[{hostile.ShortId}]", result);
    }

    [Fact]
    public void ForeignReplaces_HidesTheSameAuthorsOwnRecord()
    {
        using var s = new GitSandbox();
        var old = new AttemptRecord { Goal = Goal, Attempt = "Set busy timeout", Cause = "Database locked again", Author = "Mallory" };
        var fix = new AttemptRecord { Goal = Goal, Attempt = "Single connection", Outcome = AttemptOutcome.Worked, Cause = "Database locked gone", Author = "Mallory", Replaces = old.Id };
        s.PushRaw((old.Id + ".json", RecordJson(old)), (fix.Id + ".json", RecordJson(fix)));
        WriteSources(s.B, ("origin", "origin"));
        Fetch(s.B);

        var result = FindIn(s.B, "sqlite database locked migrations");

        Assert.Contains($"[{fix.ShortId}]", result);
        Assert.DoesNotContain($"[{old.ShortId}]", result);
    }

    [Fact]
    public void MissingSource_DoesNotBreakFetch()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        WriteSources(s.B, ("ghost", Path.Combine(s.Root, "no-such-repo.git")), ("origin", "origin"));
        var warnings = new StringWriter();

        var results = Fetch(s.B, warnings);

        Assert.False(results[0].Ok);
        Assert.True(results[1].Ok);
        Assert.Equal(1, results[1].Saved);
        Assert.Contains("source 'ghost' skipped", warnings.ToString());
        Assert.NotNull(AttemptFetcher.ReadLastFetch(Store(s.B)));
    }

    [Fact]
    public void FetchCommand_WithMissingSource_StillSucceeds()
    {
        using var s = new GitSandbox();
        WriteSources(s.B, ("ghost", Path.Combine(s.Root, "no-such-repo.git")), ("origin", "origin"));
        var output = new StringWriter();
        var options = DatglyCommandLine.Parse(["fetch", "--project", s.B], s.B, out _)!;

        // origin has no attempts branch yet and ghost does not exist: both fail, nothing throws.
        var code = DatglyCommandLine.RunReport(options, output, TextWriter.Null);

        Assert.Equal(1, code);
        Assert.Contains("ghost: failed", output.ToString());
        Assert.Contains("origin: failed", output.ToString());
    }

    [Fact]
    public void Fetch_SkipsMyOwnPublishedRecords()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        WriteSources(s.A, ("origin", "origin"));

        var result = Fetch(s.A).Single();

        Assert.Equal(0, result.Saved);
        Assert.Equal(1, result.Skipped);
        Assert.Empty(Store(s.A).LoadRemote());
    }

    [Fact]
    public void AuthorsCount_AddsMineAndOthers()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        Log(s.B, "Luis", Goal, "Set busy timeout to 5000 ms");
        WriteSources(s.B, ("origin", "origin"));
        Fetch(s.B);

        var line = FindIn(s.B, "sqlite database locked migrations");

        Assert.Contains("FAILED x2, 2 authors", line);
        Assert.DoesNotContain("unverified", line); // the group includes my own record
    }

    [Fact]
    public void PublishCommand_AsksForConfirmation_AndNoCancels()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        var output = new StringWriter();
        var options = DatglyCommandLine.Parse(["publish", "--project", s.A], s.A, out _)!;

        var code = DatglyCommandLine.RunReport(options, output, TextWriter.Null, new StringReader("n\n"));

        Assert.Equal(0, code);
        Assert.Contains("FAILED 1 report", output.ToString());
        Assert.Contains("(s/N)", output.ToString());
        Assert.Contains("cancelled", output.ToString());
        Assert.Equal("", Git(s.Bare, "ls-remote", "--heads", s.Bare, "attempts").Trim());

        var yes = DatglyCommandLine.Parse(["publish", "--yes", "--project", s.A], s.A, out _)!;
        Assert.Equal(0, DatglyCommandLine.RunReport(yes, new StringWriter(), TextWriter.Null));
        Assert.Single(s.BranchFiles());
    }

    [Fact]
    public async Task BackgroundFetch_RunsOnlyWhenStale()
    {
        using var s = new GitSandbox();
        Log(s.A, "Ana", Goal, "Set busy timeout to 5000 ms");
        Publish(s.A);
        WriteSources(s.B, ("origin", "origin"));

        var first = AttemptFetcher.StartBackgroundFetchIfStale(s.B, TimeSpan.FromSeconds(20), TextWriter.Null);
        Assert.NotNull(first);
        await first!.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(Store(s.B).LoadRemote());

        // Fresh last-fetch: nothing starts.
        Assert.Null(AttemptFetcher.StartBackgroundFetchIfStale(s.B, TimeSpan.FromSeconds(20), TextWriter.Null));

        // Older than 6 hours: starts again.
        File.WriteAllText(Path.Combine(s.B, ".attempts", "last-fetch"), DateTimeOffset.UtcNow.AddHours(-7).ToString("O"));
        var again = AttemptFetcher.StartBackgroundFetchIfStale(s.B, TimeSpan.FromSeconds(20), TextWriter.Null);
        Assert.NotNull(again);
        await again!.WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public void NoSourcesFile_MeansNoSources()
    {
        using var p = new TempProject();
        Assert.Empty(AttemptSources.Read(p.Root, TextWriter.Null));
        Assert.Null(AttemptFetcher.StartBackgroundFetchIfStale(p.Root, TimeSpan.FromSeconds(1), TextWriter.Null));
    }

    [Fact]
    public void Sources_RejectUnsafeNames()
    {
        using var p = new TempProject();
        WriteSources(p.Root, ("../evil", "origin"), ("ok-name_1", "origin"), ("opt", "--upload-pack=x"));
        var sources = AttemptSources.Read(p.Root, TextWriter.Null);
        Assert.Equal(["ok-name_1"], sources.Select(x => x.Name));
    }
}
