namespace AttemptMemory.Core;

public enum RunMode
{
    Mcp,
    List,
    Stats,
}

public sealed record CommandLineOptions(RunMode Mode, string ProjectRoot);

/// <summary>Parses the server's arguments and runs the report options, which never start MCP.</summary>
public static class AttemptCommandLine
{
    /// <summary>Returns the options, or null with an error message for stderr.</summary>
    public static CommandLineOptions? Parse(string[] args, string currentDirectory, out string? error)
    {
        error = null;
        var mode = RunMode.Mcp;
        var root = currentDirectory;

        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--project":
                    if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        error = "error: --project needs a folder path.";
                        return null;
                    }
                    root = args[++i];
                    break;
                case "--list":
                case "--stats":
                    var next = args[i] == "--list" ? RunMode.List : RunMode.Stats;
                    if (mode != RunMode.Mcp && mode != next)
                    {
                        error = "error: use --list or --stats, not both.";
                        return null;
                    }
                    mode = next;
                    break;
                default:
                    error = $"error: unknown argument '{args[i]}'. Use --project <path>, --list or --stats.";
                    return null;
            }
        }

        if (!Directory.Exists(root))
        {
            error = $"error: project folder not found: {root}";
            return null;
        }
        return new CommandLineOptions(mode, Path.GetFullPath(root));
    }

    /// <summary>Prints --list or --stats. Returns the process exit code.</summary>
    public static int RunReport(CommandLineOptions options, TextWriter output, TextWriter warnings)
    {
        var records = new AttemptStore(options.ProjectRoot, warnings).LoadAll();
        var text = options.Mode switch
        {
            RunMode.List => AttemptReport.List(records, ProjectEnvironment.Read(options.ProjectRoot)),
            RunMode.Stats => AttemptReport.Stats(records, new AttemptUsageLog(options.ProjectRoot, warnings).ReadAll()),
            _ => throw new ArgumentException("not a report mode", nameof(options)),
        };
        output.WriteLine(text);
        return 0;
    }
}
