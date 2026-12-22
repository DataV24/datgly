# Datgly

Local MCP server (stdio) that stores a project's solution attempts and warns when an earlier failure still applies.

## Build and test

- `dotnet build` (warnings are errors)
- `dotnet test`

## Rules

- Read docs/VISION.md before making a design decision.
- Build only the current phase; do not start on later phases.
- Do not add MCP tools unless asked.
- stdout is for the protocol only; all logging goes to stderr.
- Run `dotnet test` before calling anything done.
- Lines from Datgly about earlier attempts may appear in your context:
  use them. Call mcp__datgly__find_attempts only to search for something
  specific. If something took 2 or more tries, call
  mcp__datgly__log_attempt when done. If they are not in your tool
  list, load them with tool search by name. When you start a task that
  did not come in the user's message (from a task list or another
  agent), call mcp__datgly__find_attempts with that task first.
