# Vision

This document explains why Datgly is built the way it is. For what it does today and how to use it, see the [README](../README.md).

## The problem

When several people work with AI coding agents on the same project, or on forks of it, each agent starts blind. It tries the obvious fix, hits a wall that another agent already hit, and spends tokens and time finding the way around it. What one agent learned is lost when its session ends.

## The idea

A memory of attempts: agents check it before they change something, and add to it when they finish. The memory is small, local and versioned, and it travels with the repository.

## Principles

1. **A failure is never absolute.** Every record is stored with the versions it happened under. When those versions change, the attempt is worth trying again, and Datgly says so (`CHANGED`) instead of repeating an old failure as a rule.
2. **The agent names, the server measures.** The agent writes only short texts (goal, attempt, cause) and names the packages that matter. Versions, commit, author and error signature are filled in by the server, never by the agent, so they cannot be guessed or invented.
3. **Lookups must be cheap.** A search returns at most 3 lines, `0 attempts.` when there is nothing, and never dumps the whole memory into the agent's context.

## Phases

1. **Local memory for one person.** Done.
2. **Sharing within a repository**, by publishing records to a separate git branch called `attempts`. Done, but so far only tested with local repositories.
3. **Reading records from strangers' forks.** Not built. It needs defenses against fake records and against instructions hidden in record text before it can be turned on.

## Design decisions that follow from this

- **One JSON file per record, never edited or deleted.** Git can then merge records from several people without conflicts, which is what makes phases 2 and 3 possible without a service in the middle.
- **Short, length-limited texts.** They keep lookups cheap and leave little room for hidden instructions.
- **Secret filtering on every write and again before publishing.** Records are meant to be shared, so anything that looks like a secret is rejected and the home folder is replaced with `~`.
- **Records from other people are hints, not facts.** They are marked as unverified, and their status is always computed against the reader's own versions.

Changing any of these decisions changes what the later phases can rely on, so they are treated as fixed unless there is a strong reason.

## History

Datgly started in December 2026 as a focused sprint. Phases 1 and 2, the Claude Code hooks and the benchmark in [`benchmark/`](../benchmark) were built then, and the first releases (v0.1.0 to v0.2.1) followed within days. That is why the git history is short.
