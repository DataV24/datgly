using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Datgly.Core.Install;

/// <summary>The hooks in .claude/settings.local.json and the server entry in .mcp.json.</summary>
public static class Settings
{
    public const string ServerName = "datgly";
    public const string WindowsExeName = "datgly.exe";
    public const string UnixExeName = "datgly";
    /// <summary>The name of the program on this system: datgly.exe on Windows, datgly on Linux.</summary>
    public static string ExeName => OperatingSystem.IsWindows() ? WindowsExeName : UnixExeName;
    public const string LegacyServerName = "attempts";
    public const string LegacyExeName = "AttemptMemory.Server.exe";
    public static readonly string[] HookEvents = ["SessionStart", "SubagentStart", "UserPromptSubmit", "PostToolUseFailure", "Stop"];

    /// <summary>The events that versions up to 0.3.1 did not have: update adds them to a project installed before.</summary>
    private static readonly string[] NewHookEvents = ["SessionStart", "SubagentStart"];

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        NewLine = "\n",
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Reads a JSON object file; a missing or empty file is an empty object.</summary>
    public static JsonObject Read(string path)
    {
        var text = File.Exists(path) ? File.ReadAllText(path) : "";
        if (text.Trim().Length == 0) return [];
        JsonNode? node;
        try { node = JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }); }
        catch (JsonException ex) { throw new InstallException($"{path} is not valid JSON: {ex.Message}"); }
        if (node is not JsonObject obj) throw new InstallException($"{path} does not hold a JSON object.");
        if (obj["hooks"] is { } hooks && hooks is not JsonObject)
            throw new InstallException($"{path} has a 'hooks' value that is not an object.");
        return obj;
    }

    public static string ToText(JsonNode node) => node.ToJsonString(Pretty) + "\n";

    public static byte[] ToBytes(JsonNode node) => TrackedFiles.Utf8.GetBytes(ToText(node));

    /// <summary>True if the file already holds what this object would write, whatever its format.</summary>
    public static bool SameAs(string path, JsonObject settings)
    {
        if (!File.Exists(path)) return false;
        try { return ToText(Read(path)) == ToText(settings); }
        catch (InstallException) { return false; }
    }

    /// <summary>True if the file name of the command is exactly datgly.exe or datgly, whatever the system.</summary>
    public static bool IsDatglyCommand(string? command)
    {
        if (command is null) return false;
        var path = command.Trim('"');
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        return PathComparison.Same(name, WindowsExeName) || PathComparison.Same(name, UnixExeName);
    }

    public static bool IsLegacyExe(string? command) =>
        command is not null && command.Trim('"').EndsWith(LegacyExeName, StringComparison.OrdinalIgnoreCase);

    private static string? CommandOf(JsonNode? hook) =>
        hook?["command"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static List<string> ArgsOf(JsonNode? hook) =>
        hook?["args"] is JsonArray a ? a.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToList() : [];

    public static bool IsOurHook(JsonNode? hook) =>
        IsDatglyCommand(CommandOf(hook)) && ArgsOf(hook).FirstOrDefault() == "hook";

    public static bool IsLegacyHook(JsonNode? hook) =>
        IsLegacyExe(CommandOf(hook)) && ArgsOf(hook).Contains("--hook");

    private static IEnumerable<JsonNode?> AllHooks(JsonObject settings) =>
        settings["hooks"] is JsonObject hooks
            ? HookEvents.SelectMany(e => hooks[e] is JsonArray groups ? groups : [])
                .SelectMany(g => g?["hooks"] is JsonArray list ? list : [])
            : [];

    public static bool HasOurHooks(JsonObject settings) => AllHooks(settings).Any(IsOurHook);

    /// <summary>True if the only hooks missing are the ones an earlier version did not have, not ones the user took out.</summary>
    public static bool LacksOnlyNewHooks(JsonObject settings)
    {
        var missing = HookEvents.Where(e => settings["hooks"]?[e] is not JsonArray groups
            || !groups.SelectMany(g => g?["hooks"] is JsonArray list ? list : []).Any(IsOurHook)).ToList();
        return missing.Count > 0 && missing.All(NewHookEvents.Contains);
    }

    public static bool HasLegacyHooks(JsonObject settings) => AllHooks(settings).Any(IsLegacyHook);

    private static JsonArray HookArgs(string directory) => ["hook", "--project", directory];

    /// <summary>Adds the hooks, or points them at the new .exe in place if they are already there.</summary>
    public static void AddOurHooks(JsonObject settings, string exe, string directory)
    {
        if (settings["hooks"] is not JsonObject hooks)
        {
            hooks = [];
            settings["hooks"] = hooks;
        }
        foreach (var name in HookEvents)
        {
            var found = false;
            if (hooks[name] is JsonArray groups)
            {
                foreach (var hook in groups.SelectMany(g => g?["hooks"] is JsonArray list ? list : []).Where(IsOurHook))
                {
                    hook!["command"] = exe;
                    hook["args"] = HookArgs(directory);
                    found = true;
                }
            }
            if (found) continue;
            var entry = new JsonObject { ["type"] = "command", ["command"] = exe, ["args"] = HookArgs(directory), ["timeout"] = 5 };
            var group = name == "PostToolUseFailure"
                ? new JsonObject { ["matcher"] = "Bash|PowerShell", ["hooks"] = new JsonArray(entry) }
                : new JsonObject { ["hooks"] = new JsonArray(entry) };
            if (hooks[name] is JsonArray existing) existing.Add(group);
            else hooks[name] = new JsonArray(group);
        }
    }

    /// <summary>Removes the hooks that match, and only the containers that this leaves empty.</summary>
    public static bool RemoveHooks(JsonObject settings, Func<JsonNode?, bool> isOurs)
    {
        if (settings["hooks"] is not JsonObject hooks) return false;
        var removed = false;
        foreach (var name in HookEvents)
        {
            if (hooks[name] is not JsonArray groups) continue;
            foreach (var group in groups.ToList())
            {
                if (group?["hooks"] is not JsonArray list) continue;
                var ours = list.Where(isOurs).ToList();
                if (ours.Count == 0) continue;
                removed = true;
                if (ours.Count == list.Count) groups.Remove(group);
                else foreach (var hook in ours) list.Remove(hook);
            }
            if (groups.Count == 0) hooks.Remove(name);
        }
        if (removed && hooks.Count == 0) settings.Remove("hooks");
        return removed;
    }

    /// <summary>Approves the "datgly" server of .mcp.json, so Claude Code does not ask.</summary>
    public static void ApproveMcpJsonServer(JsonObject settings)
    {
        if (settings["enabledMcpjsonServers"] is not JsonArray list)
        {
            list = [];
            settings["enabledMcpjsonServers"] = list;
        }
        if (!list.Any(n => n?.GetValue<string>() == ServerName)) list.Add(ServerName);
    }

    public static bool RemoveMcpJsonApproval(JsonObject settings)
    {
        if (settings["enabledMcpjsonServers"] is not JsonArray list) return false;
        var ours = list.Where(n => n is JsonValue v && v.TryGetValue<string>(out var s) && s == ServerName).ToList();
        foreach (var n in ours) list.Remove(n);
        if (list.Count == 0) settings.Remove("enabledMcpjsonServers");
        return ours.Count > 0;
    }

    // ---------- .mcp.json ----------

    /// <summary>The command of the "datgly" server in .mcp.json, or null.</summary>
    public static string? McpJsonCommand(JsonObject mcp) =>
        mcp["mcpServers"]?[ServerName] is JsonObject server ? CommandOf(server) ?? "" : null;

    public static void SetMcpJsonServer(JsonObject mcp, string exe, string directory)
    {
        if (mcp["mcpServers"] is not JsonObject servers)
        {
            servers = [];
            mcp["mcpServers"] = servers;
        }
        servers[ServerName] = new JsonObject
        {
            ["type"] = "stdio",
            ["command"] = exe,
            ["args"] = new JsonArray("serve", "--project", directory),
        };
    }

    public static bool RemoveMcpJsonServer(JsonObject mcp)
    {
        if (mcp["mcpServers"] is not JsonObject servers || !IsDatglyCommand(McpJsonCommand(mcp))) return false;
        servers.Remove(ServerName);
        if (servers.Count == 0) mcp.Remove("mcpServers");
        return true;
    }
}
