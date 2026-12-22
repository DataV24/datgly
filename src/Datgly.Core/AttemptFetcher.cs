using System.Globalization;

namespace Datgly.Core;

public sealed record SourceFetchResult(string Source, bool Ok, int Saved, int Discarded, int Skipped, string? Error);

/// <summary>
/// Fetches the attempts branch of each source into refs/attempts/&lt;name&gt; and copies valid records
/// to .attempts/remote/&lt;name&gt;. Reads git objects directly: no checkout. A failing source never stops the others.
/// </summary>
public sealed class AttemptFetcher(AttemptStore store, GitRunner git, TextWriter warnings)
{
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(6);

    /// <summary>Records kept per source. Reading each one starts git, and a source could flood the search.</summary>
    public const int DefaultMaxPerSource = 1000;

    public int MaxPerSource { get; init; } = DefaultMaxPerSource;

    public string LastFetchPath => Path.Combine(store.AttemptsDirectory, "last-fetch");

    public List<SourceFetchResult> FetchAll(IReadOnlyList<AttemptSource> sources, CancellationToken cancellation = default)
    {
        var results = new List<SourceFetchResult>();
        foreach (var source in sources)
        {
            cancellation.ThrowIfCancellationRequested();
            SourceFetchResult result;
            try
            {
                result = FetchSource(source, cancellation);
            }
            catch (Exception ex) when (ex is GitException or IOException or UnauthorizedAccessException)
            {
                result = new SourceFetchResult(source.Name, false, 0, 0, 0, ex.Message);
            }

            if (!result.Ok)
                warnings.WriteLine($"warning: source '{source.Name}' skipped: {result.Error}");
            else if (result.Discarded > 0)
                warnings.WriteLine($"warning: source '{source.Name}': discarded {result.Discarded} invalid {(result.Discarded == 1 ? "record" : "records")}.");
            results.Add(result);
        }

        WriteLastFetch(DateTimeOffset.UtcNow);
        return results;
    }

    private SourceFetchResult FetchSource(AttemptSource source, CancellationToken cancellation)
    {
        var localRef = $"refs/attempts/{source.Name}";
        var fetch = git.Run(["fetch", "--quiet", "--no-tags", source.Remote, $"+refs/heads/{AttemptPublisher.Branch}:{localRef}"], cancellation: cancellation);
        if (!fetch.Ok)
            return new SourceFetchResult(source.Name, false, 0, 0, 0, GitRunner.FirstLine(fetch.Error));

        // "<mode> blob <sha> <size>\trecords/<file>"
        var listing = git.RunOrThrow(["ls-tree", "-r", "-l", localRef, "records/"], cancellation: cancellation);
        var mine = store.LoadAll().Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);

        int saved = 0, discarded = 0, skipped = 0, over = 0;
        var kept = store.CountRemote(source.Name);
        // Ids start with the time, so the end of the list has the newest.
        foreach (var line in listing.Split('\n', StringSplitOptions.RemoveEmptyEntries).Reverse())
        {
            cancellation.ThrowIfCancellationRequested();
            var tab = line.IndexOf('\t');
            if (tab < 0) continue;
            var meta = line[..tab].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var path = line[(tab + 1)..];
            var fileName = path.StartsWith("records/", StringComparison.Ordinal) ? path["records/".Length..] : path;
            var id = fileName.EndsWith(".json", StringComparison.Ordinal) ? fileName[..^5] : fileName;

            if (meta.Length < 4 || meta[1] != "blob" || fileName.Contains('/'))
            {
                discarded++;
                continue;
            }
            // Mine, or already fetched (records never change): nothing to read.
            if (mine.Contains(id) || store.HasRemote(source.Name, id))
            {
                skipped++;
                continue;
            }
            if (kept >= MaxPerSource)
            {
                over++;
                continue;
            }
            if (!long.TryParse(meta[3], NumberStyles.None, CultureInfo.InvariantCulture, out var size) || size > ForeignRecordValidator.MaxBytes)
            {
                discarded++;
                continue;
            }

            var json = git.RunOrThrow(["cat-file", "blob", meta[2]], cancellation: cancellation);
            var record = ForeignRecordValidator.Validate(json, fileName, out _);
            if (record is null)
            {
                discarded++;
                continue;
            }
            if (store.SaveRemote(source.Name, record))
            {
                saved++;
                kept++;
            }
            else
                skipped++;
        }
        if (over > 0)
            warnings.WriteLine($"warning: source '{source.Name}' has more than {MaxPerSource} records; {over} were not read.");
        return new SourceFetchResult(source.Name, true, saved, discarded + over, skipped, null);
    }

    public DateTimeOffset? ReadLastFetch() => ReadLastFetch(store);

    public static DateTimeOffset? ReadLastFetch(AttemptStore store)
    {
        var path = Path.Combine(store.AttemptsDirectory, "last-fetch");
        try
        {
            return File.Exists(path) && DateTimeOffset.TryParse(File.ReadAllText(path).Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    public bool IsStale(DateTimeOffset now) => ReadLastFetch() is not { } last || now - last > StaleAfter;

    private void WriteLastFetch(DateTimeOffset time)
    {
        try
        {
            Directory.CreateDirectory(store.AttemptsDirectory);
            File.WriteAllText(LastFetchPath, time.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            warnings.WriteLine($"warning: could not write last-fetch: {ex.Message}");
        }
    }

    /// <summary>Startup fetch: runs in the background when the last fetch is stale, with a time limit. Errors only go to stderr.</summary>
    public static Task? StartBackgroundFetchIfStale(string projectRoot, TimeSpan limit, TextWriter warnings)
    {
        var sources = AttemptSources.Read(projectRoot, warnings);
        if (sources.Count == 0)
            return null;
        var store = new AttemptStore(projectRoot, warnings);
        var fetcher = new AttemptFetcher(store, new GitRunner(projectRoot, limit), warnings);
        if (!fetcher.IsStale(DateTimeOffset.UtcNow))
            return null;

        return Task.Run(() =>
        {
            using var cts = new CancellationTokenSource(limit);
            try
            {
                fetcher.FetchAll(sources, cts.Token);
            }
            catch (OperationCanceledException)
            {
                warnings.WriteLine($"warning: background fetch stopped after {limit.TotalSeconds:0}s.");
            }
            catch (Exception ex)
            {
                warnings.WriteLine($"warning: background fetch failed: {ex.Message}");
            }
        });
    }
}
