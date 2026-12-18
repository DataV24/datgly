using System.Text.Json;
using AttemptMemory.Core;

namespace AttemptMemory.Tests;

/// <summary>A bare repo plus clones A and B, all in a temp folder. Identities are set only in these repos' local config.</summary>
public sealed class GitSandbox : IDisposable
{
    public const string Sqlite = "Microsoft.EntityFrameworkCore.Sqlite";

    public GitSandbox()
    {
        Root = Path.Combine(Path.GetTempPath(), "attemptmemory-git", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        Bare = Path.Combine(Root, "remote.git");
        Git(Root, "init", "--bare", "-b", "main", Bare);

        A = Path.Combine(Root, "A");
        Git(Root, "clone", "--quiet", Bare, A);
        Configure(A, "Ana");
        File.WriteAllText(Path.Combine(A, "App.csproj"), TempProject.Csproj((Sqlite, "9.0.4")));
        Git(A, "add", "App.csproj");
        Git(A, "commit", "--quiet", "-m", "Initial commit");
        Git(A, "push", "--quiet", "origin", "main");

        B = Path.Combine(Root, "B");
        Git(Root, "clone", "--quiet", Bare, B);
        Configure(B, "Luis");
    }

    public string Root { get; }
    public string Bare { get; }
    public string A { get; }
    public string B { get; }

    public static string Git(string dir, params string[] args)
    {
        var r = new GitRunner(dir).Run(args);
        if (!r.Ok)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {r.Error}");
        return r.Output;
    }

    private static void Configure(string repo, string name)
    {
        Git(repo, "config", "user.name", name);
        Git(repo, "config", "user.email", $"{name.ToLowerInvariant()}@example.test");
        Git(repo, "config", "core.autocrlf", "false");
        // As the README says: keep .attempts/ out of git status.
        File.AppendAllText(Path.Combine(repo, ".git", "info", "exclude"), "\n.attempts/\n");
    }

    public static AttemptStore Store(string repo) => new(repo, TextWriter.Null);

    public static AttemptLogger Logger(string repo, string author) =>
        new(Store(repo), _ => new SourceInfo("abc1234", author), "C:/nohome");

    public static string Log(string repo, string author, string goal, string attempt, string outcome = "failed",
        string cause = "Writer contention on the database file", string? replaces = null) =>
        Logger(repo, author).Log(new LogRequest(goal, attempt, outcome, cause, [Sqlite], null, null, null, replaces))["logged ".Length..];

    public static PublishResult Publish(string repo, Action? beforePush = null)
    {
        var publisher = new AttemptPublisher(Store(repo), new GitRunner(repo), TextWriter.Null) { BeforePush = beforePush };
        return publisher.Publish("origin", _ => true, ProjectEnvironment.Read(repo));
    }

    public static void WriteSources(string repo, params (string Name, string Remote)[] sources)
    {
        Directory.CreateDirectory(Path.Combine(repo, ".attempts"));
        File.WriteAllText(Path.Combine(repo, ".attempts", "sources.json"),
            JsonSerializer.Serialize(sources.Select(s => new { name = s.Name, remote = s.Remote })));
    }

    public static List<SourceFetchResult> Fetch(string repo, TextWriter? warnings = null) =>
        new AttemptFetcher(Store(repo), new GitRunner(repo), warnings ?? TextWriter.Null)
            .FetchAll(AttemptSources.Read(repo, TextWriter.Null));

    /// <summary>File names under records/ on the bare repo's attempts branch.</summary>
    public string[] BranchFiles() =>
        Git(Bare, "ls-tree", "--name-only", "attempts", "records/")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Pushes arbitrary files to the attempts branch from a third clone, as a careless or hostile person could.</summary>
    public void PushRaw(params (string FileName, string Content)[] files)
    {
        var m = Path.Combine(Root, "M" + Guid.NewGuid().ToString("N")[..6]);
        Git(Root, "clone", "--quiet", Bare, m);
        Configure(m, "Mallory");
        var hasBranch = Git(m, "ls-remote", "--heads", "origin", "attempts").Trim().Length > 0;
        if (hasBranch)
            Git(m, "checkout", "--quiet", "-b", "attempts", "origin/attempts");
        else
            Git(m, "checkout", "--quiet", "--orphan", "attempts");
        Directory.CreateDirectory(Path.Combine(m, "records"));
        foreach (var (name, content) in files)
            File.WriteAllText(Path.Combine(m, "records", name), content);
        Git(m, "add", "records");
        Git(m, "commit", "--quiet", "-m", "raw records");
        Git(m, "push", "--quiet", "origin", "attempts");
    }

    public static string RecordJson(AttemptRecord r) => JsonSerializer.Serialize(r, AttemptStore.JsonOptions);

    public void Dispose()
    {
        try
        {
            // git marks object files read-only, which blocks Directory.Delete on Windows.
            foreach (var f in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(Root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
