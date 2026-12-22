using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Datgly.Core;

/// <summary>
/// One line of .attempts/session-failures.jsonl. The signature is null when the output did not name the error;
/// <paramref name="Generic"/> is true when it comes from codes alone (see <see cref="ErrorFingerprint"/>).
/// <paramref name="Output"/> has the lines that name the error or, if there are none, the start of the output, to find out
/// what the reader missed. <paramref name="Agent"/> is null for the main agent.
/// </summary>
public sealed record SessionFailure(string SessionId, DateTimeOffset Time, string? Signature, string Command, string Error, bool Generic = false,
    string? Output = null, string? Agent = null);

/// <summary>One line of .attempts/session-reminders.jsonl: a Stop reminder already given for a signature.</summary>
public sealed record SessionReminder(string SessionId, DateTimeOffset Time, string Signature);

/// <summary>
/// Handles Claude Code hook events (--hook). Reads the hook JSON, never starts MCP, never logs attempts.
/// A hook error must never stop Claude Code: every failure goes to stderr, stdout stays empty and the exit code is 0.
/// </summary>
public sealed class AttemptHook
{
    public const string FailureTool = "hook-failure";
    public const string StopTool = "hook-stop";
    public const string PromptTool = "hook-prompt";
    public const string PromptHeader = "Datgly found previous attempts for this task " + AttemptSearch.DataNotice + ":";
    public const string StartTool = "hook-start";
    public const string StartHeader = "Datgly notes about this computer and setup " + AttemptSearch.DataNotice + ":";
    public const int MaxPromptLogged = 120;
    public const string ContextHeader = "Datgly found previous attempts for this error " + AttemptSearch.DataNotice + ":";
    public const string Hidden = "[hidden]";
    public const string NoClearError = "[no clear error]";
    public const string OnlyWarnings = "[only warnings]";
    public const int MaxCommand = 120;
    public const int MaxErrorLine = 100;
    public const int MaxOutput = 500;
    /// <summary>A message about work that just ended often comes with the note about it: showing that note back is an echo.</summary>
    public static readonly TimeSpan EchoWindow = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan KeepFailures = TimeSpan.FromDays(7);
    /// <summary>For the version commands and, at the same time, for looking through the folders: Claude Code waits for the hook.</summary>
    public static readonly TimeSpan VersionLimit = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(1500);

    private static readonly HashSet<string> ShellTools = new(StringComparer.Ordinal) { "Bash", "PowerShell" };
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly AttemptStore _store;
    private readonly AttemptUsageLog _usage;
    private readonly TextWriter _warnings;
    private readonly Func<DateTimeOffset> _now;
    private readonly string _homePath;

    public AttemptHook(string projectRoot, TextWriter? warnings = null, Func<DateTimeOffset>? now = null, string? homePath = null)
    {
        _warnings = warnings ?? Console.Error;
        _store = new AttemptStore(projectRoot, _warnings);
        _homePath = homePath ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _usage = new AttemptUsageLog(projectRoot, _warnings, _homePath);
        _now = now ?? (() => DateTimeOffset.UtcNow);
        FailuresPath = Path.Combine(_store.AttemptsDirectory, "session-failures.jsonl");
        RemindersPath = Path.Combine(_store.AttemptsDirectory, "session-reminders.jsonl");
    }

    public string FailuresPath { get; }
    public string RemindersPath { get; }

    /// <summary>Reads the hook JSON from <paramref name="input"/>, writes the answer (if any) to <paramref name="output"/>. Always returns 0.</summary>
    public static int Run(string projectRoot, Stream input, TextWriter output, TextWriter warnings)
    {
        try
        {
            // A thread of its own, not the thread pool: when the pool is busy (many tests at once on a slow
            // machine) a pool task may not even start within the timeout, and the input is lost.
            string? json = null;
            Exception? readError = null;
            var reader = new Thread(() =>
            {
                try
                {
                    using var streamReader = new StreamReader(input, new UTF8Encoding(false));
                    json = streamReader.ReadToEnd();
                }
                catch (Exception ex)
                {
                    readError = ex;
                }
            })
            { IsBackground = true, Name = "datgly hook stdin" };
            reader.Start();
            if (!reader.Join(ReadTimeout))
            {
                warnings.WriteLine("datgly hook: no input within 1.5 seconds; ignored.");
                return 0;
            }
            if (readError is not null)
                throw readError;
            var answer = new AttemptHook(projectRoot, warnings).Handle(json);
            if (answer is not null)
            {
                output.Write(answer);
                output.Flush();
            }
        }
        catch (Exception ex)
        {
            warnings.WriteLine($"datgly hook: {ex.GetType().Name}: {ex.Message}");
        }
        return 0;
    }

    /// <summary>Returns the JSON to print on stdout, or null to print nothing. Never throws.</summary>
    public string? Handle(string? json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                _warnings.WriteLine("datgly hook: empty input; ignored.");
                return null;
            }
            if (JsonNode.Parse(json) is not JsonObject input)
            {
                _warnings.WriteLine("datgly hook: input is not a JSON object; ignored.");
                return null;
            }

            return Text(input, "hook_event_name") switch
            {
                "PostToolUseFailure" => OnFailure(input),
                "Stop" => OnStop(input),
                "UserPromptSubmit" => OnPrompt(input),
                "SessionStart" or "SubagentStart" => OnStart(input),
                var other => Ignore($"datgly hook: event '{other}' is not handled; ignored."),
            };
        }
        catch (Exception ex)
        {
            _warnings.WriteLine($"datgly hook: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private string? Ignore(string message)
    {
        _warnings.WriteLine(message);
        return null;
    }

    private string? OnFailure(JsonObject input)
    {
        if (!ShellTools.Contains(Text(input, "tool_name") ?? ""))
            return null;
        if (input["is_interrupt"] is JsonValue v && v.TryGetValue<bool>(out var interrupted) && interrupted)
            return null;

        var output = Text(input, "error");
        var reading = ErrorReader.Read(output);
        if (reading.Clarity == ErrorClarity.Empty)
            return null;

        // Without a clear error there is nothing to compare: a signature or a search would match by chance.
        var fingerprint = reading.Clarity == ErrorClarity.Clear ? ErrorSignature.Analyze(reading.Excerpt) : null;
        var error = reading.Clarity switch
        {
            ErrorClarity.NoError => NoClearError,
            ErrorClarity.OnlyWarnings => OnlyWarnings,
            _ => reading.FirstLine,
        };
        var sessionId = Text(input, "session_id") ?? "";
        var agent = Agent(input);
        var command = (input["tool_input"] as JsonObject) is { } toolInput ? Text(toolInput, "command") : null;
        SaveFailure(new SessionFailure(sessionId, _now(), fingerprint?.Signature, Clean(command, MaxCommand), Clean(error, MaxErrorLine), fingerprint?.IsGeneric ?? false,
            Clean(reading.Excerpt.Length > 0 ? reading.Excerpt : output, MaxOutput), agent));

        var found = fingerprint is null ? new SearchResult(AttemptSearch.NoResults, []) : Search(sessionId, null, reading.Excerpt, alreadyShown: ShownTo(sessionId, agent));
        _usage.Record(FailureTool, error, found.Text, ok: true, new HookSource(sessionId, agent), fingerprint?.Signature, found.Shown);
        if (found.Text == AttemptSearch.NoResults)
            return null;

        return Context("PostToolUseFailure", ContextHeader, found.Text);
    }

    /// <summary>Searches with the prompt as the task. Adds nothing to the context unless something is found.</summary>
    private string? OnPrompt(JsonObject input)
    {
        var prompt = Text(input, "prompt");
        if (string.IsNullOrWhiteSpace(prompt))
            return null;

        var agent = Agent(input);
        var origin = PromptOrigin.Of(prompt, agent);
        var recent = _now() - EchoWindow;
        var found = Search(Text(input, "session_id"), prompt, null, r => !r.IsForeign && r.Record.CreatedAt > recent
            && (origin != PromptOrigin.Person || prompt.Contains(r.Record.ShortId, StringComparison.OrdinalIgnoreCase)));
        _usage.Record(PromptTool, Clean(prompt, MaxPromptLogged), found.Text, ok: true, new HookSource(Text(input, "session_id"), agent, origin), null, found.Shown);
        return found.Text == AttemptSearch.NoResults ? null : Context("UserPromptSubmit", PromptHeader, found.Text);
    }

    /// <summary>
    /// Notes about the computer (a missing tool, line endings) apply to any task, but the first prompt rarely names them.
    /// A resumed or forked session already has them in its transcript. A subagent starts with an empty context.
    /// </summary>
    private string? OnStart(JsonObject input)
    {
        var name = Text(input, "hook_event_name")!;
        if (Text(input, "source") is "resume" or "fork")
            return null;

        var notes = AttemptSearch.Current(_store.LoadAll()).Where(r => r.IsAboutTheSetup).ToList();
        var found = notes.Count == 0
            ? new SearchResult(AttemptSearch.NoResults, [])
            : AttemptSearch.Setup(notes, ProjectEnvironment.ReadFor(_store.ProjectRoot, notes, VersionLimit));
        _usage.Record(StartTool, name, found.Text, ok: true, new HookSource(Text(input, "session_id"), Agent(input)), null, found.Shown);
        return found.Text == AttemptSearch.NoResults ? null : Context(name, StartHeader, found.Text);
    }

    /// <summary>Whether this agent already saw a record in this session. The usage log is read only if a WORKED line is found.</summary>
    private Func<AttemptRecord, bool> ShownTo(string sessionId, string? agent)
    {
        var ids = new Lazy<HashSet<string>>(() => _usage.ReadAll()
            .Where(u => sessionId.Length > 0 && u.Session == sessionId && u.Agent == agent)
            .SelectMany(u => u.Shown ?? [])
            .Select(s => s.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));
        return r => ids.Value.Contains(r.Id);
    }

    private SearchResult Search(string? session, string? task, string? error, Func<SearchRecord, bool>? hide = null, Func<AttemptRecord, bool>? alreadyShown = null)
    {
        var all = _store.LoadForSearch();
        return AttemptSearch.FindDetailed(all, task, error, shown => ProjectEnvironment.ReadFor(_store.ProjectRoot, shown, VersionLimit), _store.ProjectRoot, hide, alreadyShown,
            NoteDoubts.In(_usage, session));
    }

    /// <summary>agent_id comes only from a subagent or an in-process teammate. A teammate in its own pane has its own session.</summary>
    private string? Agent(JsonObject input) => Text(input, "agent_id") is { Length: > 0 } id ? Clean(id, MaxErrorLine) : null;

    private static string Context(string eventName, string header, string found) => new JsonObject
    {
        ["hookSpecificOutput"] = new JsonObject
        {
            ["hookEventName"] = eventName,
            ["additionalContext"] = header + "\n" + found,
        },
    }.ToJsonString();

    private string? OnStop(JsonObject input)
    {
        if (input["stop_hook_active"] is JsonValue v && v.TryGetValue<bool>(out var active) && active)
            return null;

        var sessionId = Text(input, "session_id");
        if (string.IsNullOrEmpty(sessionId))
            return null;

        var reminded = ReadLines<SessionReminder>(RemindersPath)
            .Where(r => r.SessionId == sessionId)
            .Select(r => r.Signature)
            .ToHashSet(StringComparer.Ordinal);
        var lastLog = ReadLastLog(_store);

        var candidates = ReadLines<SessionFailure>(FailuresPath)
            .Where(f => f.SessionId == sessionId && f.Signature is not null && !reminded.Contains(f.Signature))
            // Two unrelated errors can share a generic signature (CS1002 in two files), so the file and the text must repeat too.
            .GroupBy(f => (f.Signature, Text: f.Generic ? ErrorSignature.StripLineNumbers(f.Error) : ""))
            .Where(g => g.Count() >= 2)
            .Select(g => (Count: g.Count(), Last: g.MaxBy(f => f.Time)!))
            .Where(g => lastLog is null || lastLog <= g.Last.Time)
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Last.Time)
            .ToList();
        // Most sessions end without a repeated error, and those need no versions.
        if (candidates.Count == 0)
            return null;
        var known = KnownSignatures(candidates.Select(c => c.Last.Signature!).ToHashSet(StringComparer.Ordinal), sessionId);
        var repeated = candidates.FirstOrDefault(c => !known.Contains(c.Last.Signature!));
        if (repeated.Last is null)
            return null;

        var reason = $"This session hit the same error {repeated.Count} times ({repeated.Last.Error}). " +
            "If it took 2 or more tries to fix, call mcp__datgly__log_attempt now: log the failed attempt and, " +
            "if a fix worked, also log it as worked with the concrete change in attempt (which file, what changed). Otherwise finish.";
        AppendLine(RemindersPath, new SessionReminder(sessionId, _now(), repeated.Last.Signature!));
        _usage.Record(StopTool, repeated.Last.Error, reason, ok: true, new HookSource(sessionId), repeated.Last.Signature, null);

        return new JsonObject { ["decision"] = "block", ["reason"] = reason }.ToJsonString();
    }

    /// <summary>The error signatures, of these, that have a WORKED record of mine at the current versions and not in doubt.</summary>
    private HashSet<string> KnownSignatures(HashSet<string> signatures, string session)
    {
        var mine = AttemptSearch.Current(_store.LoadAll())
            .Where(r => r.Outcome == AttemptOutcome.Worked && r.ErrorSignature is { } s && signatures.Contains(s))
            .ToList();
        var environment = ProjectEnvironment.ReadFor(_store.ProjectRoot, mine, VersionLimit);
        var doubted = NoteDoubts.In(_usage, session);
        return mine
            .Where(r => !doubted(r))
            .Where(r => ConditionChecker.Evaluate(r.Conditions, environment).Status != ConditionStatus.Changed)
            .Select(r => r.ErrorSignature)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Time of the last successful log_attempt, from .attempts/last-log.</summary>
    public static DateTimeOffset? ReadLastLog(AttemptStore store)
    {
        try
        {
            var path = LastLogPath(store);
            if (!File.Exists(path))
                return null;
            return DateTimeOffset.TryParse(File.ReadAllText(path).Trim(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
                ? t
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes the time of a log_attempt to .attempts/last-log. Failures only warn.</summary>
    public static void WriteLastLog(AttemptStore store, DateTimeOffset time, TextWriter? warnings = null)
    {
        try
        {
            Directory.CreateDirectory(store.AttemptsDirectory);
            File.WriteAllText(LastLogPath(store), time.UtcDateTime.ToString("o", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            (warnings ?? Console.Error).WriteLine($"warning: could not write last-log: {ex.Message}");
        }
    }

    public static string LastLogPath(AttemptStore store) => Path.Combine(store.AttemptsDirectory, "last-log");

    private void SaveFailure(SessionFailure failure)
    {
        try
        {
            var limit = _now() - KeepFailures;
            var existing = ReadLines<SessionFailure>(FailuresPath);
            if (existing.Any(f => f.Time < limit))
            {
                var kept = existing.Where(f => f.Time >= limit).Append(failure).Select(f => JsonSerializer.Serialize(f, JsonOptions) + "\n");
                File.WriteAllText(FailuresPath, string.Concat(kept));
            }
            else
            {
                AppendLine(FailuresPath, failure);
            }

            // Reminders are only useful within a session; drop the old ones with the failures.
            var reminders = ReadLines<SessionReminder>(RemindersPath);
            if (reminders.Any(r => r.Time < limit))
                File.WriteAllText(RemindersPath, string.Concat(reminders.Where(r => r.Time >= limit).Select(r => JsonSerializer.Serialize(r, JsonOptions) + "\n")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _warnings.WriteLine($"datgly hook: could not save the failure: {ex.Message}");
        }
    }

    private static void AppendLine<T>(string path, T entry)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.AppendAllText(path, JsonSerializer.Serialize(entry, JsonOptions) + "\n");
    }

    private List<T> ReadLines<T>(string path)
    {
        var result = new List<T>();
        if (!File.Exists(path))
            return result;
        foreach (var line in File.ReadLines(path))
        {
            if (string.IsNullOrWhiteSpace(line))
                continue;
            try
            {
                if (JsonSerializer.Deserialize<T>(line, JsonOptions) is { } entry)
                    result.Add(entry);
            }
            catch (JsonException)
            {
                _warnings.WriteLine($"datgly hook: skipped a damaged line in {Path.GetFileName(path)}.");
            }
        }
        return result;
    }

    /// <summary>One line, the home folder as ~, cut to <paramref name="max"/>; "[hidden]" if it looks like a secret.</summary>
    private string Clean(string? text, int max)
    {
        var flat = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (SecretFilter.ContainsSecret(flat))
            return Hidden;
        if (!string.IsNullOrWhiteSpace(_homePath))
            flat = SecretFilter.RedactHome(flat, _homePath);
        return flat.Length <= max ? flat : flat[..max];
    }

    private static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
