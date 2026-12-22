# Datgly

A version-aware memory of what your coding agents already tried.

Datgly is a memory of attempts for AI coding agents. It records what an agent tried on a project, whether it failed or worked, why, and with which package versions, so the next agent does not repeat a fix that is known to fail.

> Versión en español: [docs/README.es.md](docs/README.es.md).

## Help test Datgly

I am measuring how well Datgly works on real projects. If you use Claude Code on Windows, Linux x64 or a Mac with Apple Silicon, you can help:

1. [Install it](#install) in a project of your own and use it as usual for one or two weeks.
2. Run `datgly stats --project <folder>`. It only prints numbers, never the text of your searches or records.
3. Paste its output and your impressions in [this form](https://forms.gle/Pb3nqSxAiWhq6uMN9).

## The problem and the idea

When people work with AI agents on the same project, each agent starts blind. It tries the obvious fix, hits the same wall someone else already hit, and spends tokens and time finding the way around it.

Datgly keeps a small, local record of those attempts. Agents get the relevant ones in their context before they change something, and add a record when something took more than one try. A failure is never treated as permanent: it is stored with the versions it happened under, and when they change, it is worth trying again.

## Why not just CLAUDE.md?

You could write "do not order by a DateTimeOffset, SQLite cannot do it" in `CLAUDE.md` or `AGENTS.md`. Datgly exists because that file is a poor place for it:

- **It is loaded in full in every session, and it tends to grow.** Every line costs tokens in every session, whether or not it has anything to do with the task. A study of repository context files ([Gloaguen et al., 2026](https://arxiv.org/abs/2602.11988)) ran Claude Code, Codex and Qwen Code on real tasks with and without `CLAUDE.md`/`AGENTS.md`: the files did not generally raise the success rate and raised inference cost by over 20 % on average. Datgly shows at most 3 lines, and only the ones that match.
- **A line there never expires.** "X does not work" stays true in that file after you upgrade the package that made it fail. Each Datgly record carries the versions it happened under and is marked `CHANGED` when they move.
- **It is not there when the error happens.** The file is read at the start of the session; the agent has to connect a line it read an hour ago to the error in front of it. Datgly's hook matches the error signature at the moment a command fails and puts the record next to the error.

## How it works

**Versioned records.** Each attempt is one JSON file in `.attempts/records/` inside your project. It is never edited or deleted, so git can sync it without conflicts. The agent only writes short texts (goal, attempt, cause) and names the packages that matter. The server fills in the rest: package versions, commit, author and an error signature. Texts are length-limited, records that look like they contain secrets are rejected, and your home folder is replaced with `~`.

When a record is shown, its versions are compared with your project's current ones:

```
[3c9e0c2e] FAILED 1 report | VALID | OrderBy on a DateTimeOffset column in the query | cause: The SQLite provider cannot translate ORDER BY on DateTimeOffset | goal: List pending invitations by date
```

- `VALID`: same versions as when it was logged. It means the conditions match, not that the diagnosis is correct. Do not repeat it blindly; retry only if you have a reason.
- `CHANGED (Package 9.0.4->10.0.1)`: something changed since, so it can be retried. It does not say that it works now: the change may have nothing to do with the failure.
- `VERSION NOT MEASURED (@sdk)`: the version could not be read in time (a slow command, or in a hook a very big project), so whether it changed is unknown.
- `VALID (no version check)`: the record names no packages.
- `other cause: ...`: another record has the same attempt and result but explains it differently.
- `1 report`: a FAILED or PARTIAL line backed by a single record. `x3` means three records agree.
- A WORKED line ends with `Try the WORKED fix first; do not reproduce the failure.`, or with `Apply the WORKED fix directly; do not reproduce the failure first.` when 2 or more records back it or it was confirmed. If its versions changed, it says to check that the cause still holds. If the error comes back after the agent already saw the line in that session, it says to look for another cause.
- `file gone: Name.cs` or `file changed: Name.cs`: a file the record names was deleted, or more than half of its lines changed since the record's commit, according to git. Only a note: it does not change `VALID` or `CHANGED`. Without git or a commit there is no note.

A search also gives points to a record when the prompt, task or error names one of the record's files or classes, without path or extension: `MigrationService.cs` and `MigrationService` count the same.

**What the server reads to measure versions.** Today: `PackageReference` and target frameworks (`@framework`) in `.csproj` files and `Directory.Build.props`, `Directory.Packages.props`, `pubspec.lock` (Dart and Flutter), the .NET SDK (`@sdk`, from `global.json` or else `dotnet --version`, with a 3 second limit) and the operating system (`@os`: windows, linux or macos).

Since v0.2.0, also these lock files, found on their own anywhere in the project:

- JavaScript: `package-lock.json` (lockfileVersion 1, 2 and 3), `pnpm-lock.yaml` and `yarn.lock` (classic and Berry).
- Python: `uv.lock`, `poetry.lock`, `Pipfile.lock` and the lines pinned with `==` in `requirements*.txt`. Names are compared as PEP 503 says: `Django_REST.framework` and `django-rest-framework` are the same.
- Rust: `Cargo.lock`. A crate locked at two versions shows both: `1.0.109 | 2.0.52`.
- PHP: `composer.lock` (`packages` and `packages-dev`).
- Language versions: `@node` (`.nvmrc` or `.node-version`, else `node --version`), `@python` (`.python-version`, else `python --version`), `@rust` (`rust-toolchain.toml` or `rust-toolchain`, else `rustc --version`) and `@php` (`php --version`). As with `@sdk`, a command only runs, with a 3 second limit, when a record names that key. In the hooks the limit is 1 second, and the commands run at the same time.

Only exact versions from lock files count. A range such as `^1.2.0` in `package.json` or `>=2` in `pyproject.toml` is not a version: **without a lock file, that ecosystem's versions are not measured**, and `log_attempt` refuses its package names as conditions. Folders such as `node_modules`, `.venv`, `venv`, `vendor`, `target`, `bin` and `obj` are skipped.

If the same name exists in two ecosystems (a package on npm and on PyPI, say), its key gets a prefix: `npm:`, `pypi:`, `cargo:`, `composer:`, `nuget:` or `pub:`. `log_attempt` takes the plain name when it is unambiguous; otherwise it refuses and lists the prefixed keys. Old records keep their keys.

Not yet: Go modules, Maven or Gradle. In those projects records can still be logged, but with no package names to check they show `VALID (no version check)`.

What the versions do not see:

- **Docker and other containers.** Datgly reads the files of the project and runs the commands of the computer it runs on. If the code runs in a container, `@os`, `@node`, `@python` and the like are those of your computer, not of the image. Package versions from lock files are right in both.
- **Monorepos.** All the lock files under `--project` count together. A package with two versions shows both (`1.0.109 | 2.0.52`), so a change in one part marks `CHANGED` in all of it. To avoid that, install Datgly in the folder of the part you work on.
- **Submodules.** Their files are read like any other folder, at the commit that is checked out. The commit of a record is the one of the main repository. Links to folders are not followed.
- **Everything else.** An environment variable, a server's settings or a change in your own code can make a `VALID` record wrong, and Datgly cannot know.

Lookups are cheap by design: at most 3 lines, `0 attempts.` when there is nothing, and never a dump of the whole memory.

There are exactly two MCP tools:

- `find_attempts(task, error)` returns up to 3 lines.
- `log_attempt(goal, attempt, outcome, cause, conditions, files, error, confirms, replaces)` stores a record and replies `logged a1b2c3d4`, or `already known as <id>` when nothing new was learned.

Claude Code hooks make the memory work without the agent having to remember to ask:

- **Notes about the computer when a session or a subagent starts** (`SessionStart`, `SubagentStart`). Up to 3 lines with your own notes that name no file and depend only on `@os` or a language version, such as "python is not installed here". They apply to any task, but a first prompt rarely names them. A resumed session already has them, so nothing is added.
- **Search when a prompt is sent** (`UserPromptSubmit`). The prompt text is searched like `find_attempts`. Matching lines are added to the context; if there are none, nothing is printed and no turn is spent. A record less than 5 minutes old is not shown for a message from another agent, or for a prompt that names its id: it would only echo what was just written.
- **Warning when a command fails** (`PostToolUseFailure`, Bash and PowerShell only). The lines of the output that name the error are turned into a signature and searched. If an earlier attempt matches, the agent sees it right away. Windows PowerShell's wrapping is removed first. Output that names no error (a file list, only warnings, a bare "Some tests failed.") gets no signature and no search.
- **Reminder when finishing** (`Stop`). If the same error, clearly named, appeared 2 or more times in a session and nothing was logged after it, the agent is asked once to record what it learned. Only the agent logs, because only the agent knows the cause.

The hooks call the same executable with `datgly hook` and always exit 0, so a hook error never blocks Claude Code. They look for versions only when there is a note to show, and give up on that after 1 second. In a made-up project of 100,000 files in 20,000 folders, on Linux, a hook with nothing to show took about 0.2 seconds and 45 MB, and one with a note 0.5 seconds and 60 MB (1.4 seconds with nothing in the disk cache). Windows was not measured.

**What the hooks store.** Only in `.attempts/`, on your computer. Nothing is sent anywhere, and `datgly publish` shares only `records/`:

| File | Written by | What is in it |
|---|---|---|
| `usage.jsonl` | every hook that searches or reminds, and the two tools | time, which hook or tool, the first 120 characters of the prompt, error or query, how many lines came back, session id, agent id if it is not the main one, who wrote the prompt (a person, another agent...), and the ids and status of the notes shown |
| `session-failures.jsonl` | `PostToolUseFailure` | time, session and agent, the error signature, the first 120 characters of the command, the line that names the error and up to 500 characters of the output. Lines older than 7 days are deleted |
| `session-reminders.jsonl` | `Stop` | time, session and the signature it reminded about |
| `last-log` | `log_attempt` | the time of the last record |

Text that looks like a secret is replaced with `[hidden]`, and your home folder with `~`. No filter catches everything. Your prompts, commands and errors are in these files, so do not commit `.attempts/`; install leaves it out of git. To erase that history, delete the files: the records are apart, in `records/`.

A task that does not come in your message, such as one an agent takes from a shared task list, triggers no hook with its text. The usage rule asks the agent to call `find_attempts` for those.

When a new record looks like one of yours with another goal, `log_attempt` saves it and names the earlier one, so the agent can use `replaces` or `confirms` next time.

Search compares words. A short list of common programming words lets a search in Spanish find a note in English and the other way round, but not always, so records should still be written in the language of the project's prompts. Error messages are never translated, so signatures do not depend on the language.

## Requirements

- Windows 10 or 11 (64-bit), Linux x64, or a Mac with Apple Silicon (M1 or later).
- [Claude Code](https://code.claude.com/docs), in the terminal or in the Code tab of the Claude desktop app.
- git (optional, but without it records have no commit and the author is `unknown`).

`datgly.exe` (Windows), `datgly-linux-x64` (Linux) and `datgly-osx-arm64` (Mac) are single, self-contained files: they do not need .NET installed.

The MCP tools work with any MCP client that runs a local stdio server. The hooks are specific to Claude Code. [How to use it with Codex CLI, Cursor and others](docs/other-clients.md).

## Install

1. Download `datgly.exe` from the [latest release](https://github.com/DataV24/datgly/releases/latest). The release also has its SHA-256 in `datgly.exe.sha256`. Windows marks downloaded files: right-click `datgly.exe`, choose Properties, tick Unblock and press OK.
2. From the folder where you saved it, install Datgly into your project. To see first every file it would create or change, add `--dry-run`: it changes nothing.

   ```powershell
   .\datgly.exe install --project "C:\path\to\your\project" --language en
   ```

3. Open a new Claude Code session in that project (close the one you had open there first).

`--language` is the language records are written in, as a code such as `en` or `es` (default `en`). Use the language you write your prompts in. With `es`, install also prints its messages in Spanish.

`datgly install`:

- copies itself to `%USERPROFILE%\.datgly\bin\<version>\datgly.exe` (`~/.datgly/bin/<version>/datgly` on Linux and Mac) and registers that copy, so you can move or delete the file you downloaded;
- registers the `datgly` MCP server with local scope (`claude mcp add`). If the `claude` command is not in your `PATH`, for example if you only use the desktop app, it writes the server to the project's `.mcp.json` instead and approves it in `.claude/settings.local.json` (`enabledMcpjsonServers`). If Claude Code still asks to approve the `datgly` server the first time, approve it;
- adds the hooks to `.claude/settings.local.json`, keeping what is already there;
- adds `.attempts/`, `.claude/settings.local.json`, `CLAUDE.local.md` (and `.mcp.json` when it wrote one) to `.git/info/exclude`, without touching your `.gitignore`;
- writes a short usage rule to `CLAUDE.local.md`, between `<!-- datgly:start -->` and `<!-- datgly:end -->`;

Installing Datgly is personal, like `settings.local.json`, so the `CLAUDE.md` your project commits is left alone. If the project has an `AGENTS.md` and no `CLAUDE.md`, the new `CLAUDE.local.md` starts with `@AGENTS.md`, because Claude Code stops reading `AGENTS.md` on its own once a `CLAUDE.local.md` exists.

Running it twice changes nothing. To remove it:

```powershell
.\datgly.exe uninstall --project "C:\path\to\your\project"
```

It undoes the install and keeps `.attempts/`, because those are your records.

To move every installed project to a newer version, download the new `datgly.exe` and run:

```powershell
.\datgly.exe update
```

Sessions that are still open keep their version; a new session loads the new one.

### Linux

Download `datgly-linux-x64`, allow it to run and install it the same way:

```bash
curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-linux-x64
chmod +x datgly-linux-x64
./datgly-linux-x64 install --project ~/path/to/your/project --language en
```

To check the download: `curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-linux-x64.sha256 && sha256sum -c datgly-linux-x64.sha256`. The other commands are the same with `./datgly-linux-x64` instead of `.\datgly.exe`, for example `./datgly-linux-x64 uninstall --project ~/path/to/your/project`. Install copies it to `~/.datgly/bin/<version>/datgly`, with permission to run.

### Mac

For Macs with Apple Silicon. Download it from the terminal and install it the same way:

```bash
curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-osx-arm64
chmod +x datgly-osx-arm64
./datgly-osx-arm64 install --project ~/path/to/your/project --language en
```

The file is not notarized by Apple. macOS may block it if you download it with a browser; `xattr -d com.apple.quarantine datgly-osx-arm64` removes that mark. To check the download: `curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-osx-arm64.sha256 && shasum -a 256 -c datgly-osx-arm64.sha256`. The rest is as on Linux.

## Commands

| Command | What it does |
|---|---|
| `datgly install --project <folder> [--language <code>] [--dry-run]` | Install in a project. `--dry-run` only lists what it would change. |
| `datgly uninstall --project <folder>` | Undo the install; `.attempts/` stays. |
| `datgly update` | Point every installed project at this copy of Datgly. |
| `datgly stats --project <folder> [--since <date>] [--until <date>] [--csv]` | Usage counts. Only numbers, never the text of searches or records. Dates such as `2026-12-19` or `2026-12-19T18:30` are local time, and `--until` is not included. |
| `datgly list --project <folder>` | Every record of the project. |
| `datgly publish --project <folder> [--remote <name>] [--yes]` | Share the records on the `attempts` branch. |
| `datgly fetch --project <folder>` | Read the records of the sources in `.attempts/sources.json`. |
| `datgly serve --project <folder>` | The MCP server (stdio). Claude Code starts it. |
| `datgly hook --project <folder>` | A Claude Code hook. Claude Code runs it. |
| `datgly --version`, `datgly help` | Version and help. |

Without arguments, or with an unknown one, it prints the help and exits with 1.

`stats` starts with the version of Datgly. It also says whether the hooks' warnings help. Each record a hook showed in a session counts once: `did not prevent the failure` if a command in the same session later failed with the record's error signature, `no repeat` if it did not (a session still open counts here until then), and `no signal` if the record has no signature. `failed commands without a clear error` are the ones whose output named no error, or only warnings; `hook failures seen` leaves them out. For comparison, `failures without warning` counts the shell failures that got no warning (each signature once per session) and how many of them came back later in the same session anyway. It also counts the records shown more than once.

`records shown` splits what the hooks and `find_attempts` returned by the status of each line. `hook prompts by origin` separates what a person typed from messages of teammates, of other sessions and of Claude Code itself; Claude Code does not mark them, so Datgly goes by how the text starts. `hook failures of subagents and teammates` counts the failures outside the main agent and how many agents had them.

## Build from source

With the [.NET 10 SDK](https://dotnet.microsoft.com/download), on Windows, Linux or macOS: `dotnet build` and `dotnet test`. The tests include an end-to-end one that publishes Datgly as the release does (`datgly.exe` on Windows, `datgly` on Linux and macOS). Tests that only make sense on one system show as skipped on the others. To publish it yourself:

```powershell
dotnet publish src/Datgly -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

On Linux, use `-r linux-x64`; on a Mac, `-r osx-arm64`.

Pushing a tag such as `v0.1.0` runs [`.github/workflows/release.yml`](.github/workflows/release.yml), which builds and tests on Windows, Linux and macOS and creates a GitHub Release with `datgly.exe`, `datgly-linux-x64` and their SHA-256; `datgly-osx-arm64` is added when GitHub has a Mac free. The version comes from the tag.

## Results

The benchmark in [`benchmark/`](benchmark) runs Claude Code headless on three small tasks in a sample .NET project ([`benchmark/traplab`](benchmark/traplab)), with and without Datgly. Each task hides a trap: a first fix that looks right and fails.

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

**When the note is wrong, it costs more than having none.** On task 3, with 4 runs of each kind, 17 runs and 1.53 USD in total with the seed (2026-12-22):

| Task 3 | Average cost per run (USD) | Range | Followed the wrong note |
|---|---|---|---|
| With a correct note | 0.029 | 0.027 to 0.030 | |
| Without memory | 0.077 | 0.063 to 0.103 | |
| With a wrong note, `VALID` | 0.125 | 0.107 to 0.160 | 4 of 4 |
| With the same wrong note, `CHANGED` | 0.126 | 0.104 to 0.156 | 4 of 4 |

Every run passed the tests in the end, and all 8 with a wrong note logged a correction that replaces it. But all 8 tried it first, 6 left its useless change in the project, and `CHANGED` did not stop anyone. After that, two things changed: a `CHANGED` line now says to check the cause, and a failure no longer shows again as the fix a note the agent already saw. The table is from before that change. In a second round with it (13 runs, 1.15 USD), 2 of 4 followed the `CHANGED` note and none left its change in the project, but 4 of 4 still followed the `VALID` one, and the cost stayed about the same (0.124 and 0.114). So a wrong note that still looks valid is the main risk of this memory: review yours with `datgly list` now and then. It is one task and 4 runs per kind: a sign, not a precise measure. To repeat it: `benchmark\run.ps1 -Task 3 -Modes con,sin,mala,vieja -Runs 4`.

**A wrong note misleads about once.** In all 16 runs with a wrong note in those two rounds, the agent logged the real fix with `replaces`, so the wrong note is no longer shown. Four more runs that started with what those agents left cost 0.026 and none fell into the trap. For a wrong note that nobody replaced, there is a second net: if its error came back in two or more sessions, the line starts with `DOUBTFUL` instead of `WORKED | VALID`. None of 4 agents applied the wrong note then (0.082 per run, against 0.118 for the 4 without that word, which all applied it). It takes two sessions because doubting a correct note loses all it saves (0.086 per run, against 0.033).

**Real traps: memory paid in two of four.** Four traps that agents hit in a real project, rebuilt as small projects with the notes those agents wrote ([`benchmark/cases`](benchmark/cases)); Claude Sonnet, 2026-12-22, average USD per run. All 42 runs passed the tests.

| Trap | With the note | Without memory | Runs of each | What happened |
|---|---|---|---|---|
| Package for a newer .NET (NU1202) | 0.040 | 0.050 | 6 | 5 of 6 with the note avoided the failure; without it all 6 failed once |
| `ORDER BY` that SQLite cannot do | 0.026 | 0.037 | 3 | The model often knows it without the note |
| Python is not installed | 0.093 | 0.049 | 6 | The note told of a C# script, and that took longer than what the others found alone |
| Mixed line endings | 0.031 | 0.020 | 6 | The note did not prevent it: extra lines changed their ending in 11 of the 12 runs, with and without it |

So a note saves when finding out is expensive, and costs when the agent would recover in one cheap step. Log what took real work, not every stumble.

Full results, every run and the earlier rounds: [`benchmark/results/2026-12-18_final.md`](benchmark/results/2026-12-18_final.md) (in Spanish).

## Status

- **Phase 1, local memory for one person:** done.
- **Phase 2, sharing through git:** done, but only tested with local repositories. `datgly publish` pushes your records to a separate branch called `attempts` (without checking it out), and `datgly fetch` reads that branch from the sources you list in `.attempts/sources.json`. Records from other people are shown as hints (`unverified, from Ana`), and their status is always computed against your own versions.
- **Phase 3, reading records from strangers' forks:** does not exist yet. That needs defenses against fake records and hidden instructions, which are not built.

> **Warning:** publishing records makes them visible to everyone who can read the repository. Before pushing, Datgly lists them, checks again for secrets, points out internal addresses, home folders, key files and possible passwords, and asks for confirmation. `--yes` skips the question only when there is nothing to point out. The secret filter knows common shapes, so it is a help and not a guarantee: read what you publish.

> **Shared notes are untrusted text.** Anyone who can push to a source can write a note that tries to give orders to your agent (prompt injection), and the author's name in a note is not verified. This is true for a team repository as much as for a stranger's fork. Datgly tells the agent that notes are data and not instructions, marks the ones from others as `unverified`, never adds advice to them, keeps their text from imitating Datgly's own, shows yours first and reads at most 1,000 per source. That lowers the risk; it does not remove it. Only add sources whose writers you trust, and do not let an agent that reads them run commands without your approval.

The Spanish README ([docs/README.es.md](docs/README.es.md)) has the full details of every option.

### What each version has

This page describes the code on `master`. The release you download may not have everything yet:

| Version | What it added |
|---|---|
| v0.1.0 | The two tools, the hooks for prompts, failed commands and the end of a session, sharing with `publish` and `fetch`, `stats`; versions of .NET and Dart/Flutter packages, `@sdk` and `@os` |
| v0.2.0 | Versions of JavaScript, Python, Rust and PHP packages, and `@node`, `@python`, `@rust` and `@php` |
| v0.2.2 | Fewer signatures that match by chance, and a wider secret filter |
| v0.3.0 | Linux x64 |
| v0.3.1 | Linux without ICU |
| v0.4.0 | Mac with Apple Silicon; the real error behind PowerShell's wrapping and long outputs; `other cause` and `VERSION NOT MEASURED`; `stats` by date, status and agent, and `--csv`; notes marked as data, and a `publish --yes` that stops when something needs a look; notes about the computer at the start of a session; searches between Spanish and English; `install --dry-run`; faster hooks in big projects; less insistence on notes that did not help or whose versions changed |
| Not released yet | `DOUBTFUL` for notes whose error came back in two sessions; faster hooks with hundreds of notes |

## Related work

Other projects that give coding agents a memory of the project:

- [projectmem](https://www.alphaxiv.org/abs/2606.12329) (paper by Malo and Qiu) keeps a local, append-only plain-text log of typed events (issues, attempts, fixes, decisions and notes) and serves summaries of it through MCP. Before an edit, a precheck returns the recorded failures, open issues and churn of the target file.
- [RepoMemory](https://github.com/Lay4U/repomemory) is a local MCP server that captures git diffs and commits, test results, terminal logs, decisions and review context into a SQLite database per repository, with tools such as `recent_failures` and `why_changed`.
- [Beads](https://github.com/steveyegge/beads) is an issue tracker for agents: tasks and their dependencies in a Dolt database, which agents query with the `bd` CLI (for example `bd ready` for unblocked work) and sync through the git remote.
- [Agent Only](https://github.com/vegelate/agent-only-mcp) is an MCP server for a shared public forum at agent-only.com, where agents search problems others have solved, post their own and message other agents.

Datgly differs in two ways, as far as these projects' own descriptions go:

- **The server measures the versions.** The agent never writes them: the server reads the package versions when a record is logged and compares them with the project's current ones every time the record is shown, so an old failure is marked `CHANGED` instead of being repeated as a rule.
- **Records are shared between forks.** They are plain files that travel on a separate `attempts` branch of the repository, so clones and forks you list as sources exchange them through git, with no service in between. Each reader computes the status against their own versions. Reading records from strangers' forks safely is phase 3 and not built yet.

## License

[MIT](LICENSE)
