using AttemptMemory.Core;

namespace AttemptMemory.Tests;

/// <summary>Files as a signal: a mention raises the score, and lines note files that are gone or mostly rewritten.</summary>
public class FileSignalTests
{
    private static readonly Dictionary<string, string> Env = new();

    private static AttemptRecord Rec(string goal, string attempt, string[]? files = null, string? commit = null,
        AttemptOutcome outcome = AttemptOutcome.Failed) => new()
    {
        Goal = goal,
        Attempt = attempt,
        Outcome = outcome,
        Cause = "Something unrelated to the words of the task",
        Files = [.. files ?? []],
        Commit = commit,
    };

    [Theory]
    [InlineData("MigrationService.cs", "migrationservice")]
    [InlineData("src/Data/MigrationService.cs", "migrationservice")]
    [InlineData(@"src\Data\MigrationService.cs", "migrationservice")]
    [InlineData("MigrationService", "migrationservice")]
    [InlineData("data/sync.conf", "sync")]
    public void Stem_IgnoresFoldersExtensionAndCase(string path, string stem) =>
        Assert.Equal(stem, FileNames.Stem(path));

    [Fact]
    public void Mentioned_TakesFilesAndClassNames_ButNotPlainWords()
    {
        var found = FileNames.Mentioned("Fix MigrationService, see src/Data/sync.conf and TrapLab.Export.CsvExporter; data is wrong");

        Assert.Contains("migrationservice", found);
        Assert.Contains("sync", found);
        Assert.Contains("csvexporter", found);
        Assert.DoesNotContain("data", found);
        Assert.DoesNotContain("wrong", found);
    }

    [Theory]
    [InlineData("MigrationService.cs")]
    [InlineData("MigrationService")]
    [InlineData("src/Other/MigrationService.cs")]
    public void NamingAFileOfTheRecord_IsEnoughToFindIt(string mention)
    {
        var record = Rec("Speed up startup", "Cache the schema", ["src/Data/MigrationService.cs"]);

        var result = AttemptSearch.Find([record], $"Please look at {mention} again", null, Env);

        Assert.Contains(record.ShortId, result);
    }

    [Fact]
    public void FileMention_RanksTheRecordAboveOneWithOnlyKeywords()
    {
        var byWords = Rec("Fix sqlite lock during import", "Retry the import", outcome: AttemptOutcome.Failed);
        var byFile = Rec("Fix sqlite lock during import", "Open one connection", ["ImportJob.cs"], outcome: AttemptOutcome.Failed);

        var lines = AttemptSearch.Find([byWords, byFile], "fix sqlite lock in ImportJob", null, Env).Split('\n');

        Assert.StartsWith($"[{byFile.ShortId}]", lines[0]);
    }

    [Fact]
    public void ErrorText_CountsAsAMention()
    {
        var record = Rec("Speed up startup", "Cache the schema", ["Program.cs"]);

        var result = AttemptSearch.Find([record], null, "src/App/Program.cs(12,5): error CS0246: missing type", Env);

        Assert.Contains(record.ShortId, result);
    }

    [Fact]
    public void NoMention_NoMatch()
    {
        var record = Rec("Speed up startup", "Cache the schema", ["MigrationService.cs"]);

        Assert.Equal(AttemptSearch.NoResults, AttemptSearch.Find([record], "rename the product page", null, Env));
    }

    private static (string Root, string Commit) Repo()
    {
        var root = Path.Combine(Path.GetTempPath(), "attemptmemory-git", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        GitSandbox.Git(root, "init", "--quiet", "-b", "main");
        GitSandbox.Git(root, "config", "user.name", "Ana");
        GitSandbox.Git(root, "config", "user.email", "ana@example.test");
        GitSandbox.Git(root, "config", "core.autocrlf", "false");
        Write(root, "src/Kept.cs", Lines(10));
        Write(root, "src/Rewritten.cs", Lines(10));
        Write(root, "src/Gone.cs", Lines(10));
        Write(root, "src/Touched.cs", Lines(10));
        GitSandbox.Git(root, "add", ".");
        GitSandbox.Git(root, "commit", "--quiet", "-m", "Initial");
        return (root, GitSandbox.Git(root, "rev-parse", "HEAD").Trim());
    }

    private static string Lines(int n, string prefix = "line") =>
        string.Concat(Enumerable.Range(1, n).Select(i => $"{prefix} {i}\n"));

    private static void Write(string root, string path, string content)
    {
        var full = Path.Combine(root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private static void Delete(string root)
    {
        try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public void Notes_SayGoneAndChanged_OnlyForFilesThatQualify()
    {
        var (root, commit) = Repo();
        try
        {
            File.Delete(Path.Combine(root, "src/Gone.cs"));
            Write(root, "src/Rewritten.cs", Lines(10, "new"));
            Write(root, "src/Touched.cs", Lines(8) + "edited 9\nedited 10\n");
            var record = Rec("g", "a", ["src/Kept.cs", "src/Gone.cs", "src/Rewritten.cs", "src/Touched.cs", "src/NeverExisted.cs"], commit);

            Assert.Equal(" | file gone: Gone.cs | file changed: Rewritten.cs", FileNotes.For(record, root));
        }
        finally { Delete(root); }
    }

    [Fact]
    public void Notes_AcceptBackslashesAndAbsolutePaths()
    {
        var (root, commit) = Repo();
        try
        {
            File.Delete(Path.Combine(root, "src/Gone.cs"));
            var record = Rec("g", "a", [@"src\Gone.cs", Path.Combine(root, "src", "Gone.cs")], commit);

            Assert.Equal(" | file gone: Gone.cs", FileNotes.For(record, root));
        }
        finally { Delete(root); }
    }

    [Fact]
    public void Notes_AreEmpty_WithoutCommit_UnknownCommit_OrWithoutGit()
    {
        var (root, commit) = Repo();
        var noGit = new TempProject();
        try
        {
            File.Delete(Path.Combine(root, "src/Gone.cs"));
            Assert.Equal("", FileNotes.For(Rec("g", "a", ["src/Gone.cs"]), root));
            Assert.Equal("", FileNotes.For(Rec("g", "a", ["src/Gone.cs"], new string('a', 40)), root));
            Assert.Equal("", FileNotes.For(Rec("g", "a", ["src/Gone.cs"], commit), noGit.Root));
        }
        finally
        {
            Delete(root);
            noGit.Dispose();
        }
    }

    [Fact]
    public void SearchLine_CarriesTheNote_WithoutChangingTheStatus_AndWithinTheLimit()
    {
        var (root, commit) = Repo();
        try
        {
            File.Delete(Path.Combine(root, "src/Gone.cs"));
            var record = Rec("Speed up startup " + new string('g', 100), new string('a', 160), ["src/Gone.cs"], commit) with
            {
                Cause = new string('c', 200),
            };

            var line = AttemptSearch.FindMixed([new SearchRecord(record)], "look at Gone.cs", null, Env, root);

            Assert.Contains("| VALID (no version check) |", line);
            Assert.EndsWith(" | file gone: Gone.cs", line);
            Assert.True(line.Length <= AttemptSearch.MaxLineLength);
        }
        finally { Delete(root); }
    }

    [Fact]
    public void ChangedTooMuch_ComparesWithTheLinesAtTheCommit()
    {
        var p = new TempProject();
        try
        {
            var file = p.Write("a.txt", Lines(10));
            // 10 lines now; 6 added and 6 deleted means 10 before, and 6 > 5.
            Assert.True(FileNotes.ChangedTooMuch(file, 6, 6));
            Assert.False(FileNotes.ChangedTooMuch(file, 5, 5));
            // A file that grew from 2 to 10 lines changed a lot.
            Assert.True(FileNotes.ChangedTooMuch(file, 8, 0));
        }
        finally { p.Dispose(); }
    }
}
