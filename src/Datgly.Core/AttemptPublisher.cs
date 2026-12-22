namespace Datgly.Core;

public sealed record PublishResult(int Published, string Message);

/// <summary>
/// Publishes my records to the "attempts" branch of a remote using git plumbing only:
/// no checkout, the current branch and the working folder are never touched.
/// Files already on the branch are never changed or deleted.
/// </summary>
public sealed class AttemptPublisher(AttemptStore store, GitRunner git, TextWriter output)
{
    public const string Branch = "attempts";
    public const string LocalRef = "refs/heads/" + Branch;
    // Outside refs/attempts/ so it can never clash with a source name.
    private const string FetchRef = "refs/attempts-publish/tip";

    /// <summary>Test hook: runs right before each push.</summary>
    public Action? BeforePush { get; set; }

    /// <param name="remote">A git remote name or URL.</param>
    /// <param name="confirm">Called with the pending records; return false to cancel. Not called when nothing is pending.</param>
    public PublishResult Publish(string remote, Func<IReadOnlyList<AttemptRecord>, bool> confirm, IReadOnlyDictionary<string, string> environment)
    {
        if (string.IsNullOrWhiteSpace(remote) || remote.TrimStart().StartsWith('-'))
            throw new AttemptValidationException($"invalid remote '{remote}'.");

        var head = git.Run("symbolic-ref", "-q", "HEAD");
        if (head.Ok && head.Output.Trim() == LocalRef)
            throw new AttemptValidationException($"the '{Branch}' branch is checked out; switch to another branch first.");

        var confirmed = false;
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            // a) Current tip of the remote branch, if it exists.
            var tip = FetchTip(remote);

            // b) My records not yet on the branch.
            var onBranch = tip is null ? [] : ListRecordFiles(tip);
            var pending = store.LoadAll()
                .Where(r => !onBranch.Contains(r.Id + ".json"))
                .OrderBy(r => r.CreatedAt)
                .ToList();
            if (pending.Count == 0)
                return new PublishResult(0, "nothing to publish: every record is already on the attempts branch.");

            // c) Show and confirm (only once, even if we retry).
            if (!confirmed)
            {
                output.WriteLine(AttemptReport.List(pending, environment));
                foreach (var r in pending)
                    if (SecretFilter.FindSensitive(r) is { Count: > 0 } found)
                        output.WriteLine($"check before publishing: [{r.ShortId}] {string.Join(", ", found)}");
                if (!confirm(pending))
                    return new PublishResult(0, "cancelled: nothing was published.");
                confirmed = true;
            }

            // d) Secret filter again, stricter (entropy too): one bad record stops everything.
            foreach (var r in pending)
            {
                try
                {
                    SecretFilter.CheckForPublish(r);
                }
                catch (AttemptValidationException ex)
                {
                    throw new AttemptValidationException($"record {r.ShortId} was not published: {ex.Message} Nothing was published.");
                }
            }

            // e) New commit on top of the tip; update the local attempts ref.
            var commit = BuildCommit(tip, pending);
            git.RunOrThrow(["update-ref", LocalRef, commit]);

            // f) Push. If someone pushed first, fetch again and rebuild once.
            BeforePush?.Invoke();
            var push = git.Run("push", "--quiet", remote, $"{LocalRef}:{LocalRef}");
            if (push.Ok)
                return new PublishResult(pending.Count, $"published {pending.Count} {(pending.Count == 1 ? "record" : "records")} to {remote} {Branch}.");

            var rejected = push.Error.Contains("rejected", StringComparison.OrdinalIgnoreCase)
                || push.Error.Contains("fetch first", StringComparison.OrdinalIgnoreCase)
                || push.Error.Contains("non-fast-forward", StringComparison.OrdinalIgnoreCase);
            if (!rejected || attempt == 2)
                throw new GitException($"push to {remote} failed: {GitRunner.FirstLine(push.Error)}");
        }
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>Fetches the remote attempts branch. Returns its commit, or null if the branch does not exist yet.</summary>
    private string? FetchTip(string remote)
    {
        var heads = git.Run("ls-remote", "--heads", remote, LocalRef);
        if (!heads.Ok)
            throw new GitException($"cannot reach {remote}: {GitRunner.FirstLine(heads.Error)}");
        if (string.IsNullOrWhiteSpace(heads.Output))
            return null;

        git.RunOrThrow(["fetch", "--quiet", "--no-tags", remote, $"+{LocalRef}:{FetchRef}"]);
        return git.RunOrThrow(["rev-parse", "--verify", FetchRef + "^{commit}"]).Trim();
    }

    private HashSet<string> ListRecordFiles(string tip)
    {
        var names = git.RunOrThrow(["ls-tree", "--name-only", tip, "records/"]);
        return names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => n.StartsWith("records/", StringComparison.Ordinal) ? n["records/".Length..] : n)
            .ToHashSet(StringComparer.Ordinal);
    }

    private string BuildCommit(string? tip, List<AttemptRecord> pending)
    {
        // Blobs straight from my files, byte for byte (no line-ending filters).
        var paths = pending.Select(r => store.RecordPath(r.Id)).ToList();
        var blobs = git.RunOrThrow(["hash-object", "-w", "--no-filters", "--stdin-paths"], string.Join('\n', paths) + "\n")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (blobs.Length != pending.Count)
            throw new GitException("hash-object returned an unexpected number of objects.");

        // records/ subtree: everything already there, plus the new files. Existing entries are copied as they are.
        var entries = new List<string>();
        if (tip is not null && git.Run("rev-parse", "--verify", "-q", tip + ":records").Ok)
            entries.AddRange(git.RunOrThrow(["ls-tree", tip + ":records"]).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        for (var i = 0; i < pending.Count; i++)
            entries.Add($"100644 blob {blobs[i]}\t{pending[i].Id}.json");
        var recordsTree = git.RunOrThrow(["mktree"], string.Join('\n', entries) + "\n").Trim();

        // Root tree: keep every other top-level entry, replace records/.
        var root = new List<string>();
        if (tip is not null)
            root.AddRange(git.RunOrThrow(["ls-tree", tip]).Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Where(l => !l.EndsWith("\trecords", StringComparison.Ordinal)));
        root.Add($"040000 tree {recordsTree}\trecords");
        var rootTree = git.RunOrThrow(["mktree"], string.Join('\n', root) + "\n").Trim();

        var message = $"Add {pending.Count} attempt {(pending.Count == 1 ? "record" : "records")}";
        var args = new List<string> { "commit-tree", rootTree, "-m", message };
        if (tip is not null)
            args.AddRange(["-p", tip]);
        return git.RunOrThrow(args).Trim();
    }
}
