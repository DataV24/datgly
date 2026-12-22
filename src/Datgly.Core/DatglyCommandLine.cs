namespace Datgly.Core;

public enum RunMode
{
    Help,
    Version,
    Serve,
    Hook,
    Install,
    Uninstall,
    Update,
    List,
    Stats,
    Publish,
    Fetch,
}

public sealed record CommandLineOptions(RunMode Mode, string ProjectRoot, string Remote = "origin", bool Yes = false, string? Language = null,
    DateTimeOffset? Since = null, DateTimeOffset? Until = null, bool Csv = false, bool DryRun = false);

/// <summary>Parses datgly's commands and runs the ones that only print a report.</summary>
public static class DatglyCommandLine
{
    public const string Help = """
        Datgly: a version-aware memory of what your coding agents already tried.

        Usage: datgly <command> [options]

          install --project <folder> [--language <code>] [--dry-run]
                        Install Datgly in a project for Claude Code. --language is the language
                        of the records, such as es or en (en by default). --dry-run lists what
                        it would change and changes nothing.
          uninstall --project <folder>
                        Undo the install. The records in .attempts are kept.
          update        Point every installed project at this copy of Datgly.
          stats --project <folder> [--since <date>] [--until <date>] [--csv]
                        Usage counts, only numbers, to share at the end of a trial. Dates such as
                        2026-12-19 or 2026-12-19T18:30, in local time; --until is not included.
          list --project <folder>
                        Every record of the project.
          publish --project <folder> [--remote <name>] [--yes]
                        Share the project's records on the attempts branch of a git remote.
          fetch --project <folder>
                        Read the records of the sources in .attempts/sources.json.
          serve --project <folder>
                        The MCP server (stdio). Claude Code starts it; you do not need to.
          hook --project <folder>
                        A Claude Code hook. Claude Code runs it; you do not need to.
          --version     Print the version.
          help          Print this help.
        """;

    private static readonly Dictionary<string, RunMode> Commands = new(StringComparer.Ordinal)
    {
        ["help"] = RunMode.Help,
        ["--help"] = RunMode.Help,
        ["-h"] = RunMode.Help,
        ["--version"] = RunMode.Version,
        ["serve"] = RunMode.Serve,
        ["hook"] = RunMode.Hook,
        ["install"] = RunMode.Install,
        ["uninstall"] = RunMode.Uninstall,
        ["update"] = RunMode.Update,
        ["list"] = RunMode.List,
        ["stats"] = RunMode.Stats,
        ["publish"] = RunMode.Publish,
        ["fetch"] = RunMode.Fetch,
    };

    /// <summary>
    /// Exit code for bad arguments: 1, never 2, because a Stop hook reads exit code 2 as "do not stop".
    /// For hook it is 0: a hook error must never stop Claude Code.
    /// </summary>
    public static int ArgumentErrorExitCode(string[] args) => args.FirstOrDefault() == "hook" ? 0 : 1;

    /// <summary>Returns the options, or null with an error message for stderr (followed by the help).</summary>
    public static CommandLineOptions? Parse(string[] args, string currentDirectory, out string? error)
    {
        error = null;
        if (args.Length == 0)
        {
            error = "error: no command.";
            return null;
        }
        if (!Commands.TryGetValue(args[0], out var mode))
        {
            error = $"error: unknown command '{args[0]}'.";
            return null;
        }
        if (mode is RunMode.Help or RunMode.Version)
        {
            if (args.Length > 1)
            {
                error = $"error: {args[0]} takes no options.";
                return null;
            }
            return new CommandLineOptions(mode, currentDirectory);
        }

        string? root = null;
        string? remote = null;
        string? language = null;
        var yes = false;
        var csv = false;
        var dryRun = false;
        DateTimeOffset? since = null, until = null;
        for (var i = 1; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project":
                case "--remote":
                case "--language":
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-'))
                    {
                        error = args[i] switch
                        {
                            "--project" => "error: --project needs a folder path.",
                            "--remote" => "error: --remote needs a remote name or URL.",
                            _ => "error: --language needs a language code such as es or en.",
                        };
                        return null;
                    }
                    var value = args[++i];
                    if (args[i - 1] == "--project") root = value;
                    else if (args[i - 1] == "--remote") remote = value;
                    else language = value;
                    break;
                case "--since":
                case "--until":
                    if (i + 1 >= args.Length || ParseDate(args[i + 1]) is not { } date)
                    {
                        error = $"error: {args[i]} needs a date such as 2026-12-19 or 2026-12-19T18:30.";
                        return null;
                    }
                    if (args[i++] == "--since") since = date;
                    else until = date;
                    break;
                case "--csv":
                    csv = true;
                    break;
                case "--dry-run":
                    dryRun = true;
                    break;
                case "--yes":
                    yes = true;
                    break;
                default:
                    error = $"error: unknown option '{args[i]}' for {args[0]}.";
                    return null;
            }
        }

        if ((remote is not null || yes) && mode != RunMode.Publish)
        {
            error = "error: --remote and --yes only go with publish.";
            return null;
        }
        if ((since is not null || until is not null || csv) && mode != RunMode.Stats)
        {
            error = "error: --since, --until and --csv only go with stats.";
            return null;
        }
        if (language is not null && mode != RunMode.Install)
        {
            error = "error: --language only goes with install.";
            return null;
        }
        if (dryRun && mode != RunMode.Install)
        {
            error = "error: --dry-run only goes with install.";
            return null;
        }
        if (mode == RunMode.Update)
        {
            if (root is not null)
            {
                error = "error: update takes no --project: it updates every installed project.";
                return null;
            }
            return new CommandLineOptions(mode, currentDirectory);
        }
        // Installing somewhere by accident is worse than typing the folder.
        if (root is null && mode is RunMode.Install or RunMode.Uninstall)
        {
            error = $"error: {args[0]} needs --project <folder>.";
            return null;
        }
        root ??= currentDirectory;
        if (!Directory.Exists(root))
        {
            error = $"error: project folder not found: {root}";
            return null;
        }
        return new CommandLineOptions(mode, Path.GetFullPath(root), remote ?? "origin", yes, language, since, until, csv, dryRun);
    }

    private static DateTimeOffset? ParseDate(string text) =>
        DateTimeOffset.TryParseExact(text, ["yyyy-MM-dd", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ssK"],
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeLocal, out var date) ? date : null;

    /// <summary>The version from the build (the release tag), without the commit that the SDK may append.</summary>
    public static string Version(System.Reflection.Assembly assembly)
    {
        var informational = assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
        var version = informational ?? assembly.GetName().Version?.ToString() ?? "0.0.0";
        var plus = version.IndexOf('+');
        return plus >= 0 ? version[..plus] : version;
    }

    /// <summary>Runs list, stats, fetch or publish. Returns the process exit code.</summary>
    public static int RunReport(CommandLineOptions options, TextWriter output, TextWriter warnings, TextReader? input = null, string version = "0.0.0-dev")
    {
        var root = options.ProjectRoot;
        var store = new AttemptStore(root, warnings);
        try
        {
            switch (options.Mode)
            {
                case RunMode.List:
                    var all = store.LoadAll();
                    output.WriteLine(AttemptReport.List(all, ProjectEnvironment.ReadFor(root, all), NoteDoubts.In(new AttemptUsageLog(root, warnings))));
                    return 0;

                case RunMode.Stats:
                    var remote = store.LoadRemote()
                        .GroupBy(r => r.Source!, StringComparer.OrdinalIgnoreCase)
                        .ToDictionary(g => g.Key, g => g.Count());
                    bool InRange(DateTimeOffset time) => !(time < options.Since) && !(time >= options.Until);
                    var rows = AttemptReport.Rows(
                            store.LoadAll().Where(r => InRange(r.CreatedAt)).ToList(),
                            new AttemptUsageLog(root, warnings).ReadAll().Where(u => InRange(u.Time)).ToList())
                        .Concat(AttemptReport.RemoteRows(remote, AttemptFetcher.ReadLastFetch(store)));
                    if (options.Csv)
                    {
                        output.WriteLine(AttemptReport.Csv(rows.Prepend(new StatRow("version", version))));
                        return 0;
                    }
                    output.WriteLine($"Datgly {version}");
                    output.WriteLine(AttemptReport.Text(rows));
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
                        // --yes is for scripts: with something to look at, a person has to decide.
                        if (options.Yes)
                            return pending.All(r => SecretFilter.FindSensitive(r).Count == 0)
                                ? true
                                : throw new AttemptValidationException("some records need a look (see above). Nothing was published; run publish without --yes to decide.");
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
