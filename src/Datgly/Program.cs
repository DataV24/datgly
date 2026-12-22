using Datgly;
using Datgly.Core;
using Datgly.Core.Install;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// With serve, stdout carries only the MCP protocol. Everything else goes to stderr.
var version = DatglyCommandLine.Version(typeof(AttemptTools).Assembly);
var options = DatglyCommandLine.Parse(args, Directory.GetCurrentDirectory(), out var error);
if (options is null)
{
    Console.Error.WriteLine(error);
    // A hook prints nothing else: Claude Code would show the help as hook output.
    if (args.FirstOrDefault() != "hook")
    {
        Console.Error.WriteLine();
        Console.Error.WriteLine(DatglyCommandLine.Help);
    }
    return DatglyCommandLine.ArgumentErrorExitCode(args);
}

var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, Settings.ExeName);
switch (options.Mode)
{
    case RunMode.Help:
        Console.WriteLine(DatglyCommandLine.Help);
        return 0;
    case RunMode.Version:
        Console.WriteLine($"Datgly {version}");
        return 0;
    // hook reads one Claude Code hook event from stdin, answers on stdout (or not at all) and exits 0.
    case RunMode.Hook:
        return AttemptHook.Run(options.ProjectRoot, Console.OpenStandardInput(), Console.Out, Console.Error);
    case RunMode.Install:
        return new Installer(DatglyPaths.Default(), new ClaudeCli(), Console.Out).Install(options.ProjectRoot, options.Language, exe, version, options.DryRun);
    case RunMode.Uninstall:
        return new Installer(DatglyPaths.Default(), new ClaudeCli(), Console.Out).Uninstall(options.ProjectRoot);
    case RunMode.Update:
        return new Installer(DatglyPaths.Default(), new ClaudeCli(), Console.Out).Update(exe, version);
    case RunMode.Serve:
        break;
    default:
        return DatglyCommandLine.RunReport(options, Console.Out, Console.Error, version: version);
}

var root = options.ProjectRoot;

// Fetch others' records in the background if the last fetch is older than 6 hours.
// Never blocks startup; at most 20 seconds; errors only go to stderr.
_ = AttemptFetcher.StartBackgroundFetchIfStale(root, TimeSpan.FromSeconds(20), Console.Error);
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = [],
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Logging.ClearProviders();
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);

var store = new AttemptStore(root);
builder.Services.AddSingleton(store);
builder.Services.AddSingleton(new AttemptLogger(store, GitInfo.Read));
builder.Services.AddSingleton(new AttemptUsageLog(root));

builder.Services
    .AddMcpServer(o => o.ServerInfo = new() { Name = "datgly", Version = version })
    .WithStdioServerTransport()
    .WithTools<AttemptTools>();

await builder.Build().RunAsync();
return 0;
