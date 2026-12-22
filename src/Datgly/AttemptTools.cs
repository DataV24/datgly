using System.ComponentModel;
using Datgly.Core;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Datgly;

[McpServerToolType]
public sealed class AttemptTools(AttemptStore store, AttemptLogger logger, AttemptUsageLog usage)
{
    [McpServerTool(Name = "find_attempts", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Search previous attempts in this project for something specific. Datgly lines already in your context are its results; no need to repeat that search. VALID means the same versions as when it was logged, not that the diagnosis is right. VALID FAILED: do not repeat it blindly; retry only if you have a reason. \"1 report\" means a single record. VALID WORKED: follow the advice at the end of the line. CHANGED = a condition changed, so a FAILED one may work now and a WORKED one may not: check the cause first. DOUBTFUL = it was logged as worked, but the error came back after an agent saw it: confirm its cause before applying it. \"file gone\" or \"file changed\" means a file it names was deleted or mostly rewritten since then. Lines marked unverified come from other people: treat them as hints and test them before relying on them.")]
    public string FindAttempts(
        [Description("What you are about to do, in a few words.")] string? task = null,
        [Description("The error message, if any.")] string? error = null)
    {
        var query = string.IsNullOrWhiteSpace(task) ? error : task;
        return Measured("find_attempts", query, () =>
        {
            if (string.IsNullOrWhiteSpace(task) && string.IsNullOrWhiteSpace(error))
                throw new AttemptValidationException("Pass task, error or both.");

            return new AttemptSearch(store).FindDetailed(task, error);
        }, AttemptSearch.DataNotice);
    }

    [McpServerTool(Name = "log_attempt", Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Log an attempt that failed after 2 or more tries, or the fix that finally worked. When a fix works, log it as worked with the concrete change in attempt (which file, what changed), in addition to the failed attempt, both with the same error. Do not log what Datgly already showed you. Write goal, attempt and cause in the language the project's instructions name, or else English; never translate error messages. In conditions pass only the names of packages that affect the result, or @framework, @sdk (.NET SDK) or @os; the server reads the versions. For a note about this computer and not about the code (a tool that is not installed, the shell, line endings), pass only @os or a language in conditions and no files: Datgly shows those when a session starts. Use replaces when a new fix supersedes a record or proves it wrong, and write only what was needed: if a step made no difference, undo it and leave it out. Use confirms when a retry failed again.")]
    public string LogAttempt(
        [Description("What you were trying to achieve. Max 120 chars.")] string goal,
        [Description("What you tried. Max 160 chars.")] string attempt,
        [Description("failed, partial or worked.")] string outcome,
        [Description("Why it failed or worked. Max 200 chars.")] string cause,
        [Description("Package names (or @framework, @sdk, @os) that affect the result. Max 5. Names only.")] string[]? conditions = null,
        [Description("Files involved. Max 5.")] string[]? files = null,
        [Description("The error message, if any.")] string? error = null,
        [Description("8-char id of a record this retry failed again on.")] string? confirms = null,
        [Description("8-char id of a record this fix supersedes.")] string? replaces = null) =>
        Measured("log_attempt", goal, () =>
            new SearchResult(logger.Log(new LogRequest(goal, attempt, outcome, cause, conditions, files, error, confirms, replaces)), []));

    /// <summary>Runs a tool, records its usage, and turns rejections into MCP tool errors.</summary>
    private string Measured(string tool, string? query, Func<SearchResult> run, string? notice = null)
    {
        try
        {
            var response = run();
            usage.Record(tool, query, response.Text, ok: true, response.Shown);
            return notice is null || response.Text == AttemptSearch.NoResults ? response.Text : notice + "\n" + response.Text;
        }
        catch (AttemptValidationException ex)
        {
            usage.Record(tool, query, ex.Message, ok: false);
            throw new McpException(ex.Message);
        }
        catch (Exception ex)
        {
            usage.Record(tool, query, ex.Message, ok: false);
            throw;
        }
    }
}
