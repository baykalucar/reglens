# Progress

_Last updated: 2026-12-05_

## Environment

- Windows 11 Enterprise 10.0.26100 (x64), .NET SDK 10.0.401, git 2.40. NuGet reachable.
- 225 ADMX templates present in `C:\Windows\PolicyDefinitions` (en-US ADML available; UI culture en-GB).
- No Windows SDK packaging tools (makeappx/signtool) installed.

## Status by phase

| Phase | Status |
|---|---|
| Foundation (solution, projects, central package management) | Done |
| Core domain (paths, values, formatting, .reg parse/write, risk, redaction, verification) | Done, tested |
| Registry access (raw-type reader/writer, change service, backups, undo, search) | Done, integration-tested |
| Persistence (SQLite, migrations, FTS5, knowledge + user data repositories, corruption recovery) | Done, tested |
| Knowledge (patterns, aliases, resolver, packages, 5 seed packages / 109 entries) | Done, tested |
| Phase 1 UI (native WPF explorer: tree, values, Inspector, navigation, favorites, themes) | Done; polish items in NEXT_ACTIONS |
| Phase 3 ADMX/ADML ingestion | Done: 225 templates, 8,606 records in 3-4 s; unchanged re-check 0.3 s |
| Phase 4 AI enrichment | Not started |
| Phase 5 editing UI | Back end done; UI not started |
| Phase 6 utilities (.reg viewer, favorites, search UI, installer) | Not started |

## Test results

- `dotnet test RegLens.sln`: 153 passed (141 unit, 12 registry integration), 0 failed.

## Verification of the UI

The application was launched with an isolated data folder (`--data=<folder>`) and driven through UI Automation:
startup navigation (`--path=`), tree expansion, value listing with Registry Editor formatting, `(Default)` row,
knowledge resolution (pattern match for a service's `Start` value, current data matched to its documented
meaning), access-denied keys, and the status bar (knowledge counts, read-only mode, 64-bit view).
Pixel-level review is pending (see KNOWN_ISSUES).
