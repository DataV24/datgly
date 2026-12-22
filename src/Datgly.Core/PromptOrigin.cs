using System.Text.RegularExpressions;

namespace Datgly.Core;

/// <summary>
/// Who wrote a prompt. Claude Code also runs the UserPromptSubmit hook for messages that no person typed, and the hook
/// input does not say so (anthropics/claude-code#94675): only the tag or the sentence it starts with tells them apart.
/// Anything not recognized counts as a person.
/// </summary>
public static partial class PromptOrigin
{
    public const string Person = "person";
    public const string Teammate = "teammate";
    public const string Session = "session";
    public const string System = "system";

    public static IReadOnlyList<string> All { get; } = [Person, Teammate, Session, System];

    private const string FromSession = @"^\s*(?:Another Claude session sent a message:\s*)?";

    [GeneratedRegex(FromSession + "<(?:teammate|agent)-message[ >]")]
    private static partial Regex TeammateMessage();

    [GeneratedRegex(FromSession + "<(?:cross-session-message|coordinator-relay|relay|wake|channel)[ >]|^\\s*Another Claude session sent a message:")]
    private static partial Regex SessionMessage();

    [GeneratedRegex(@"^\s*(?:<(?:task-notification|local-command-\w+|bash-stdout|bash-stderr|mcp-polling-update|system-reminder|system-note)[ >]|Stop hook feedback:|This session is being continued from a previous conversation|\[Request interrupted by user|Base directory for this skill:)")]
    private static partial Regex SystemMessage();

    /// <param name="prompt">The prompt, or its start as usage.jsonl keeps it.</param>
    /// <param name="agent">The agent_id of the hook input: only a teammate or a subagent has one.</param>
    public static string Of(string? prompt, string? agent = null)
    {
        var text = prompt ?? "";
        return SystemMessage().IsMatch(text) ? System
            : TeammateMessage().IsMatch(text) || !string.IsNullOrEmpty(agent) ? Teammate
            : SessionMessage().IsMatch(text) ? Session
            : Person;
    }
}
