# Cases from a real project

Four traps that agents hit in a real project (.NET, EF Core and SQLite, on Windows), each rebuilt as a small project. `notes/` has what the agents of that project logged, with these changes: file names fit the small project, `efcore` names `@framework` because the package is not there yet, and the two of `endings` name `@os`, as Datgly asks for since v0.4.0 (without it they match no prompt here).

| Task | Folder | Trap |
|---|---|---|
| 4 | `efcore` | `dotnet add package` takes a version for a newer .NET (NU1202) |
| 5 | `orderby` | SQLite cannot sort by a `DateTimeOffset` in the query |
| 6 | `python` | Python is not installed, only the Microsoft Store alias |
| 7 | `endings` | Files with mixed line endings: an edit can rewrite lines that did not change |

`run.ps1 -Task 4,5,6,7 -Modes con,sin` runs them. Task 6 only makes sense where Python is missing.
