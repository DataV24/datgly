# Nexia

Nexia is a memory of attempts for AI coding agents. It records what an agent tried on a project, whether it failed or worked, why, and with which package versions, so the next agent does not repeat a fix that is known to fail.

> Versión en español: [docs/README.es.md](docs/README.es.md).

## The problem and the idea

When people work with AI agents on the same project, each agent starts blind. It tries the obvious fix, hits the same wall someone else already hit, and spends tokens and time finding the way around it.

Nexia keeps a small, local record of those attempts. Agents get the relevant ones in their context before they change something, and add a record when something took more than one try. A failure is never treated as permanent: it is stored with the versions it happened under, and when they change, it is worth trying again.

## Why not just CLAUDE.md?

You could write "do not set the busy timeout, it does not help" in `CLAUDE.md` or `AGENTS.md`. Nexia exists because that file is a poor place for it:

- **It is loaded in full in every session, and it tends to grow.** Every line costs tokens in every session, whether or not it has anything to do with the task. A study of repository context files ([Gloaguen et al., 2026](https://arxiv.org/abs/2602.11988)) ran Claude Code, Codex and Qwen Code on real tasks with and without `CLAUDE.md`/`AGENTS.md`: the files did not generally raise the success rate and raised inference cost by over 20 % on average. Nexia shows at most 3 lines, and only the ones that match.
- **A line there never expires.** "X does not work" stays true in that file after you upgrade the package that made it fail. Each Nexia record carries the versions it happened under and is marked `CHANGED` when they move.
- **It is not there when the error happens.** The file is read at the start of the session; the agent has to connect a line it read an hour ago to the error in front of it. Nexia's hook matches the error signature at the moment a command fails and puts the record next to the error.

Internally the project is still called **AttemptMemory**: the .NET projects, the executable (`AttemptMemory.Server.exe`) and the MCP server name (`attempts`).

## How it works

**Versioned records.** Each attempt is one JSON file in `.attempts/records/` inside your project. It is never edited or deleted, so git can sync it without conflicts. The agent only writes short texts (goal, attempt, cause) and names the packages that matter. The server fills in the rest: package versions, commit, author and an error signature. Texts are length-limited, records that look like they contain secrets are rejected, and your home folder is replaced with `~`.

When a record is shown, its versions are compared with your project's current ones:

```
[3c9e0c2e] FAILED 1 report | VALID | Set busy timeout to 5000 ms in the connection string | cause: Migrations open a second connection that ignores the timeout | goal: Fix SQLite database locked during migrations
```

- `VALID`: same versions as when it was logged. It means the conditions match, not that the diagnosis is correct. Do not repeat it blindly; retry only if you have a reason.
- `CHANGED (Package 9.0.4->10.0.1)`: something changed since, so it can be retried.
- `VALID (no version check)`: the record names no packages.
- `1 report`: a FAILED or PARTIAL line backed by a single record. `x3` means three records agree.
- A WORKED line ends with `Try the WORKED fix first; do not reproduce the failure.`, or with `Apply the WORKED fix directly; do not reproduce the failure first.` when 2 or more records back it or it was confirmed.
- `file gone: Name.cs` or `file changed: Name.cs`: a file the record names was deleted, or more than half of its lines changed since the record's commit, according to git. Only a note: it does not change `VALID` or `CHANGED`. Without git or a commit there is no note.

A search also gives points to a record when the prompt, task or error names one of the record's files or classes, without path or extension: `MigrationService.cs` and `MigrationService` count the same.

**What the server reads to measure versions.** Today: `PackageReference` and target frameworks (`@framework`) in `.csproj` files, `Directory.Packages.props`, `pubspec.lock` (Dart and Flutter), the .NET SDK (`@sdk`, from `global.json` or else `dotnet --version`, with a 3 second limit) and the operating system (`@os`: windows, linux or macos). Not yet: npm (`package.json`, lock files), pip (`requirements.txt`, `pyproject.toml`), Cargo, Go modules, Maven or Gradle. In those projects records can still be logged, but with no package names to check they show `VALID (no version check)`.

Lookups are cheap by design: at most 3 lines, `0 attempts.` when there is nothing, and never a dump of the whole memory.

There are exactly two MCP tools:

- `find_attempts(task, error)` returns up to 3 lines.
- `log_attempt(goal, attempt, outcome, cause, conditions, files, error, confirms, replaces)` stores a record and replies `logged a1b2c3d4`, or `already known as <id>` when nothing new was learned.

Three Claude Code hooks make the memory work without the agent having to remember to ask:

- **Search when a prompt is sent** (`UserPromptSubmit`). The prompt text is searched like `find_attempts`. Matching lines are added to the context; if there are none, nothing is printed and no turn is spent.
- **Warning when a command fails** (`PostToolUseFailure`, Bash and PowerShell only). The lines of the error that name the problem are turned into a signature and searched. If an earlier attempt matches, the agent sees it right away.
- **Reminder when finishing** (`Stop`). If the same error appeared 2 or more times in a session and nothing was logged after it, the agent is asked once to record what it learned. Only the agent logs, because only the agent knows the cause.

The hooks call the same executable with `--hook`, answer in under 2 seconds, and always exit 0, so a hook error never blocks Claude Code.

Search compares words, so records should be written in the language of the project's prompts. Error messages are never translated, so signatures do not depend on the language.

## Requirements

- Windows (the install and publish scripts are PowerShell and use Windows paths)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Claude Code](https://claude.com/claude-code), with the `claude` command in your `PATH`: `install.ps1` runs `claude mcp add` to register the server
- git (optional, but without it records have no commit and the author is `unknown`)

The MCP tools work with any MCP client that runs a local stdio server. The hooks are specific to Claude Code.

## Install

Clone this repository, then from its folder install Nexia into the project where you want it:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/install.ps1 -Project C:\path\to\your\project -Language en
```

`-Language` is the language records are written in, as a code such as `en` or `es` (default `en`). Use the language you write your prompts in. Then open a new Claude Code session in that project.

The script:

- publishes the server to `%USERPROFILE%\.attemptmemory\server\` if there is no published version yet;
- registers the `attempts` MCP server with local scope;
- adds the three hooks to `.claude/settings.local.json`, keeping what is already there;
- adds `.attempts/`, `.claude/settings.local.json` and `CLAUDE.local.md` to `.git/info/exclude`, without touching your `.gitignore`;
- writes a short usage rule to `CLAUDE.local.md`, between `<!-- attemptmemory:start -->` and `<!-- attemptmemory:end -->`.

Installing Nexia is personal, like `settings.local.json`, so the `CLAUDE.md` your project commits is left alone. If the project has an `AGENTS.md` and no `CLAUDE.md`, the new `CLAUDE.local.md` starts with `@AGENTS.md`, because Claude Code stops reading `AGENTS.md` on its own once a `CLAUDE.local.md` exists.

Running it twice changes nothing. To remove it, run `scripts/uninstall.ps1 -Project <folder>`. It undoes the install and keeps `.attempts/`, because those are your records. Installing or uninstalling also removes the rule that earlier versions wrote in `CLAUDE.md`.

To update the server after pulling changes, run `scripts/publish.ps1` and open a new session. Each version goes to its own folder, so sessions that are still open are not affected.

Useful commands (they print and exit):

```powershell
AttemptMemory.Server.exe --project C:\path\to\your\project --list
```

```powershell
AttemptMemory.Server.exe --project C:\path\to\your\project --stats
```

`--stats` also says whether the hooks' warnings help. Each record a hook showed in a session counts once: `did not prevent the failure` if a command in the same session later failed with the record's error signature, `no repeat` if it did not (a session still open counts here until then), and `no signal` if the record has no signature. It also counts the records shown more than once.

To build and test from source: `dotnet build` and `dotnet test`.

## Results

The benchmark in [`benchmark/`](benchmark) runs Claude Code headless on three small tasks in a sample .NET project ([`benchmark/traplab`](benchmark/traplab)), with and without Nexia. Each task hides a trap: a first fix that looks right and fails.

Per task: 1 seed run with empty memory that is told to log what it learned, then 4 runs with the seed's records and 4 runs without memory. Model: Claude Sonnet. 27 runs in total, 1.35 USD estimated by Claude Code. Every run passed the task's tests.

Estimated USD per run, average (min-max):

| Task | With memory | Without memory | Difference | Turns with / without |
|---|---|---|---|---|
| 1: change the free-shipping threshold | 0.036 (0.033-0.042) | 0.035 (0.034-0.036) | +1 % | 8.0 / 9.0 |
| 2: CSV export (control) | 0.063 (0.060-0.066) | 0.057 (0.047-0.065) | +11 % | 14.8 / 18.3 |
| 3: enable inventory sync | 0.033 (0.024-0.044) | 0.067 (0.059-0.076) | -51 % | 7.3 / 16.5 |
| All | 0.044 (0.024-0.066) | 0.053 (0.034-0.076) | -17 % | 10.0 / 14.6 |

- **Task 3** is where memory pays off: the most expensive run with memory cost less than the cheapest one without it. Runs without memory fell into the trap in 3 of 4 runs; runs with memory, in none.
- **Task 1** shows no difference: the trap is cheap to discover, so knowing about it in advance saves nothing.
- **Task 2 is the control**: it has nothing to learn, and the seed logged nothing. The extra cost with memory is within the range of the runs without it, so it cannot be told apart from noise.
- The seed runs (0.044, 0.065 and 0.082 USD) are not included in the averages.

What this does **not** show: the tasks are small and were built on purpose to contain a trap, so the savings in task 3 are close to a best case. It also does not measure how often a failure actually repeats in a real project, which is what decides whether the memory pays for itself there. Four runs per mode is enough to see the noise, not to give precise numbers.

Full results, every run and the earlier rounds: [`benchmark/results/2026-12-18_final.md`](benchmark/results/2026-12-18_final.md) (in Spanish).

## Status

- **Phase 1, local memory for one person:** done.
- **Phase 2, sharing through git:** done, but only tested with local repositories. `--publish` pushes your records to a separate branch called `attempts` (without checking it out), and `--fetch` reads that branch from the sources you list in `.attempts/sources.json`. Records from other people are shown as hints (`unverified, from Ana`), and their status is always computed against your own versions.
- **Phase 3, reading records from strangers' forks:** does not exist yet. That needs defenses against fake records and hidden instructions, which are not built.

> **Warning:** publishing records makes them visible to everyone who can read the repository. Before pushing, the server lists them, asks for confirmation and checks again for secrets, but review what you publish.

The Spanish README ([docs/README.es.md](docs/README.es.md)) has the full details of every option.

## Related work

Other projects that give coding agents a memory of the project:

- [projectmem](https://www.alphaxiv.org/abs/2606.12329) (paper by Malo and Qiu) keeps a local, append-only plain-text log of typed events (issues, attempts, fixes, decisions and notes) and serves summaries of it through MCP. Before an edit, a precheck returns the recorded failures, open issues and churn of the target file.
- [RepoMemory](https://github.com/Lay4U/repomemory) is a local MCP server that captures git diffs and commits, test results, terminal logs, decisions and review context into a SQLite database per repository, with tools such as `recent_failures` and `why_changed`.
- [Beads](https://github.com/steveyegge/beads) is an issue tracker for agents: tasks and their dependencies in a Dolt database, which agents query with the `bd` CLI (for example `bd ready` for unblocked work) and sync through the git remote.
- [Agent Only](https://github.com/vegelate/agent-only-mcp) is an MCP server for a shared public forum at agent-only.com, where agents search problems others have solved, post their own and message other agents.

Nexia differs in two ways, as far as these projects' own descriptions go:

- **The server measures the versions.** The agent never writes them: the server reads the package versions when a record is logged and compares them with the project's current ones every time the record is shown, so an old failure is marked `CHANGED` instead of being repeated as a rule.
- **Records are shared between forks.** They are plain files that travel on a separate `attempts` branch of the repository, so clones and forks you list as sources exchange them through git, with no service in between. Each reader computes the status against their own versions. Reading records from strangers' forks safely is phase 3 and not built yet.

## License

[MIT](LICENSE)
