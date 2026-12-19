using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Datgly.Core;

/// <summary>One line of .attempts/session-failures.jsonl.</summary>
public sealed record SessionFailure(string SessionId, DateTimeOffset Time, string Signature, string Command, string Error);

/// <summary>One line of .attempts/session-reminders.jsonl: a Stop reminder already given for a signature.</summary>
public sealed record SessionReminder(string SessionId, DateTimeOffset Time, string Signature);

/// <summary>
/// Handles Claude Code hook events (--hook). Reads the hook JSON, never starts MCP, never logs attempts.
/// A hook error must never stop Claude Code: every failure goes to stderr, stdout stays empty and the exit code is 0.
/// </summary>
public sealed partial class AttemptHook
{
    public const string FailureTool = "hook-failure";
    public const string StopTool = "hook-stop";
    public const string PromptTool = "hook-prompt";
    public const string PromptHeader = "Datgly found previous attempts for this task:";
    public const int MaxPromptLogged = 120;
    public const string ContextHeader = "Datgly found previous attempts for this error:";
    public const string Hidden = "[hidden]";
    public const int MaxCommand = 120;
    public const int MaxErrorLine = 100;
    public const int MaxExcerptLines = 5;
    public static readonly TimeSpan KeepFailures = TimeSpan.FromDays(7);
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(1500);

    private static readonly HashSet<string> ShellTools = new(StringComparer.Ordinal) { "Bash", "PowerShell" };
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    // "Exit code 1" says nothing about the error.
    [GeneratedRegex(@"^\s*exit code\s+-?\d+\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ExitCodeLine();

    [GeneratedRegex(@"error|exception|failed|fatal|not found|denied", RegexOptions.IgnoreCase)]
    private static partial Regex ErrorWord();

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

        var excerpt = ErrorExcerpt(Text(input, "error"));
        if (excerpt.Length == 0)
            return null;

        var signature = ErrorSignature.Create(excerpt);
        var sessionId = Text(input, "session_id") ?? "";
        var command = (input["tool_input"] as JsonObject) is { } toolInput ? Text(toolInput, "command") : null;
        SaveFailure(new SessionFailure(sessionId, _now(), signature, Clean(command, MaxCommand), Clean(FirstLine(excerpt), MaxErrorLine)));

        var found = Search(null, excerpt);
        _usage.Record(FailureTool, FirstLine(excerpt), found.Text, ok: true, sessionId, signature, found.Shown);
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

        var found = Search(prompt, null);
        _usage.Record(PromptTool, Clean(prompt, MaxPromptLogged), found.Text, ok: true, Text(input, "session_id"), null, found.Shown);
        return found.Text == AttemptSearch.NoResults ? null : Context("UserPromptSubmit", PromptHeader, found.Text);
    }

    private SearchResult Search(string? task, string? error)
    {
        var all = _store.LoadForSearch();
        var environment = ProjectEnvironment.ReadFor(_store.ProjectRoot, all.Select(r => r.Record));
        return AttemptSearch.FindDetailed(all, task, error, environment, _store.ProjectRoot);
    }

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
        var known = KnownSignatures();

        var repeated = ReadLines<SessionFailure>(FailuresPath)
            .Where(f => f.SessionId == sessionId)
            .GroupBy(f => f.Signature, StringComparer.Ordinal)
            .Where(g => g.Count() >= 2 && !reminded.Contains(g.Key) && !known.Contains(g.Key))
            .Select(g => (Count: g.Count(), Last: g.MaxBy(f => f.Time)!))
            .Where(g => lastLog is null || lastLog <= g.Last.Time)
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.Last.Time)
            .FirstOrDefault();
        if (repeated.Last is null)
            return null;

        var reason = $"This session hit the same error {repeated.Count} times ({repeated.Last.Error}). " +
            "If it took 2 or more tries to fix, call mcp__datgly__log_attempt now: log the failed attempt and, " +
            "if a fix worked, also log it as worked with the concrete change in attempt (which file, what changed). Otherwise finish.";
        AppendLine(RemindersPath, new SessionReminder(sessionId, _now(), repeated.Last.Signature));
        _usage.Record(StopTool, repeated.Last.Error, reason, ok: true);

        return new JsonObject { ["decision"] = "block", ["reason"] = reason }.ToJsonString();
    }

    /// <summary>Error signatures that have a WORKED record of mine at the current versions.</summary>
    private HashSet<string> KnownSignatures()
    {
        var mine = _store.LoadAll();
        var environment = ProjectEnvironment.ReadFor(_store.ProjectRoot, mine);
        return AttemptSearch.Current(mine)
            .Where(r => r.Outcome == AttemptOutcome.Worked
                && ConditionChecker.Evaluate(r.Conditions, environment).Status != ConditionStatus.Changed)
            .Select(r => r.ErrorSignature)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// The lines that name the error: lines with words such as error or failed (up to 5, duplicates removed),
    /// or else the first 5 non-empty lines. "Exit code N" lines are skipped. A long build log would otherwise
    /// make the signature unstable and the keyword search match almost anything.
    /// </summary>
    public static string ErrorExcerpt(string? error)
    {
        var lines = (error ?? "")
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !ExitCodeLine().IsMatch(l))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var errorLines = lines.Where(l => ErrorWord().IsMatch(l)).ToList();
        return string.Join('\n', (errorLines.Count > 0 ? errorLines : lines).Take(MaxExcerptLines));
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

    private static string FirstLine(string text) => text.Split('\n')[0];

    private static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
}
