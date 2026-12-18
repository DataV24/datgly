namespace AttemptMemory.Core;

public enum RunMode
{
    Mcp,
    List,
    Stats,
    Publish,
    Fetch,
    Hook,
}

public sealed record CommandLineOptions(RunMode Mode, string ProjectRoot, string Remote = "origin", bool Yes = false);

/// <summary>Parses the server's arguments and runs the command-line options, which never start MCP.</summary>
public static class AttemptCommandLine
{
    private const string Usage = "Use --project <path>, --list, --stats, --fetch, --hook or --publish [--remote <name>] [--yes].";

    /// <summary>
    /// Exit code for bad arguments: 1, never 2, because a Stop hook reads exit code 2 as "do not stop".
    /// With --hook it is 0: a hook error must never stop Claude Code.
    /// </summary>
    public static int ArgumentErrorExitCode(string[] args) => args.Contains("--hook") ? 0 : 1;

    /// <summary>Returns the options, or null with an error message for stderr.</summary>
    public static CommandLineOptions? Parse(string[] args, string currentDirectory, out string? error)
    {
        error = null;
        var mode = RunMode.Mcp;
        var root = currentDirectory;
        string? remote = null;
        var yes = false;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project":
                case "--remote":
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-'))
                    {
                        error = args[i] == "--project" ? "error: --project needs a folder path." : "error: --remote needs a remote name or URL.";
                        return null;
                    }
                    if (args[i] == "--project") root = args[++i];
                    else remote = args[++i];
                    break;
                case "--yes":
                    yes = true;
                    break;
                case "--list":
                case "--stats":
                case "--publish":
                case "--fetch":
                case "--hook":
                    var next = args[i] switch
                    {
                        "--list" => RunMode.List,
                        "--stats" => RunMode.Stats,
                        "--publish" => RunMode.Publish,
                        "--hook" => RunMode.Hook,
                        _ => RunMode.Fetch,
                    };
                    if (mode != RunMode.Mcp && mode != next)
                    {
                        error = "error: use only one of --list, --stats, --fetch, --hook or --publish.";
                        return null;
                    }
                    mode = next;
                    break;
                default:
                    error = $"error: unknown argument '{args[i]}'. {Usage}";
                    return null;
            }
        }

        if ((remote is not null || yes) && mode != RunMode.Publish)
        {
            error = "error: --remote and --yes only go with --publish.";
            return null;
        }
        if (!Directory.Exists(root))
        {
            error = $"error: project folder not found: {root}";
            return null;
        }
        return new CommandLineOptions(mode, Path.GetFullPath(root), remote ?? "origin", yes);
    }

    /// <summary>Runs --list, --stats, --fetch or --publish. Returns the process exit code.</summary>
    public static int RunReport(CommandLineOptions options, TextWriter output, TextWriter warnings, TextReader? input = null)
    {
        var root = options.ProjectRoot;
        var store = new AttemptStore(root, warnings);
        try
        {
            switch (options.Mode)
            {
                case RunMode.List:
                    var all = store.LoadAll();
                    output.WriteLine(AttemptReport.List(all, ProjectEnvironment.ReadFor(root, all)));
                    return 0;

                case RunMode.Stats:
                    var remote = store.LoadRemote()
                        .GroupBy(r => r.Source!, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.Count());
                    output.WriteLine(AttemptReport.Stats(store.LoadAll(), new AttemptUsageLog(root, warnings).ReadAll(),
                        remote, AttemptFetcher.ReadLastFetch(store)));
                    return 0;

                case RunMode.Fetch:
                    var sources = AttemptSources.Read(root, warnings);
                    if (sources.Count == 0)
                    {
                        output.WriteLine("no sources: add them to .attempts/sources.json.");
                        return 0;
                    }
                    var results = new AttemptFetcher(store, new GitRunner(root), warnings).FetchAll(sources);
                    foreach (var r in results)
                        output.WriteLine(r.Ok
                            ? $"{r.Source}: {r.Saved} new, {r.Skipped} already here, {r.Discarded} discarded"
                            : $"{r.Source}: failed ({r.Error})");
                    return results.Any(r => r.Ok) ? 0 : 1;

                case RunMode.Publish:
                    var publisher = new AttemptPublisher(store, new GitRunner(root), output);
                    var result = publisher.Publish(options.Remote, pending =>
                    {
                        if (options.Yes) return true;
                        output.Write($"Publish {pending.Count} {(pending.Count == 1 ? "record" : "records")} to {options.Remote}? Anyone who can read that repository will see them. (s/N) ");
                        output.Flush();
                        var answer = (input ?? Console.In).ReadLine()?.Trim().ToLowerInvariant();
                        return answer is "s" or "si" or "sí" or "y" or "yes";
                    }, ProjectEnvironment.Read(root));
                    output.WriteLine(result.Message);
                    return 0;

                default:
                    throw new ArgumentException("not a command-line mode", nameof(options));
            }
        }
        catch (Exception ex) when (ex is AttemptValidationException or GitException)
        {
            warnings.WriteLine("error: " + ex.Message);
            return 1;
        }
    }
}
