using AttemptMemory.Core;
using AttemptMemory.Server;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// stdout carries only the MCP protocol. Everything else goes to stderr.
var root = Directory.GetCurrentDirectory();
var projectIndex = Array.IndexOf(args, "--project");
if (projectIndex >= 0)
{
    if (projectIndex + 1 >= args.Length || string.IsNullOrWhiteSpace(args[projectIndex + 1]))
    {
        Console.Error.WriteLine("error: --project needs a folder path.");
        return 2;
    }
    root = args[projectIndex + 1];
}

if (!Directory.Exists(root))
{
    Console.Error.WriteLine($"error: project folder not found: {root}");
    return 2;
}
root = Path.GetFullPath(root);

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

builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithTools<AttemptTools>();

await builder.Build().RunAsync();
return 0;
