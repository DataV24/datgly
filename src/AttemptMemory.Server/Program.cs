using AttemptMemory.Core;
using AttemptMemory.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// In MCP mode stdout carries only the protocol. Everything else goes to stderr.
var options = AttemptCommandLine.Parse(args, Directory.GetCurrentDirectory(), out var error);
if (options is null)
{
    Console.Error.WriteLine(error);
    // A hook must never stop Claude Code, so --hook exits 0 even on bad arguments.
    return args.Contains("--hook") ? 0 : 2;
}

// --hook reads one Claude Code hook event from stdin, answers on stdout (or not at all) and exits 0.
if (options.Mode == RunMode.Hook)
    return AttemptHook.Run(options.ProjectRoot, Console.OpenStandardInput(), Console.Out, Console.Error);

// --list and --stats print a report and exit without starting MCP.
if (options.Mode != RunMode.Mcp)
    return AttemptCommandLine.RunReport(options, Console.Out, Console.Error);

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
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<AttemptTools>();

await builder.Build().RunAsync();
return 0;
