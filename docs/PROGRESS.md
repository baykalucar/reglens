# Progress

_Last updated: 2026-12-06_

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
| Phase 1 UI (native WPF explorer: tree, values, Inspector, navigation, favorites, themes) | Done, including address bar autocomplete, Favorites folders with Organize Favorites, sort indicators |
| Phase 3 ADMX/ADML ingestion | Done: 225 templates, 8,606 records in 3-4 s; unchanged re-check 0.3 s |
| Phase 4 AI enrichment | Done: Anthropic (official SDK) and OpenAI-compatible providers, Credential Manager keys, previewed and redacted requests, schema-validated answers stored as AI Inferred, limits, deduplication, reuse |
| Phase 5 editing UI | Done: editors, preview, approval, undo, history, elevation restart; verified by UI harness |
| Phase 6 utilities (.reg viewer, favorites, search UI, installer) | Done: Find, Knowledge Search, .reg viewer/import/export, packages, Settings |
| Packaging | Done: self-contained publish profiles (x64, Arm64); WiX 5 MSI via `tools/Build-Installer.ps1` (ICE-validated, unsigned) |
| Undescribed entries report | Done: Tools > Report Undescribed Entries lists keys and values without knowledge under the selected key (depth and value options, CSV export); checked entries are researched one previewed request each after approval (D34). Live provider run not yet exercised |
| Localization | Done: English and Turkish for all user-facing text (app and libraries), language setting applied at startup; Turkish layouts not yet reviewed visually |
| Documentation | README, ARCHITECTURE, KNOWLEDGE_MODEL, THREAT_MODEL, TESTING, IMPLEMENTATION_PLAN written |

## Test results

- `dotnet test RegLens.sln`: 258 passed (244 unit, 14 registry integration), 0 failed.
- `tests/UiHarness/WorkflowHarness.cs`: 86 checks of the editing, undo, history, Find, undescribed entries report, Knowledge Search, registry file, AI research, Settings and navigation (sort indicators, address suggestions, Organize Favorites, large-key listing, expander names) workflows in the real application, all passed.

## Verification of the UI

The application was launched with an isolated data folder (`--data=<folder>`) and driven through UI Automation:
startup navigation (`--path=`), tree expansion, value listing with Registry Editor formatting, `(Default)` row,
knowledge resolution (pattern match for a service's `Start` value, current data matched to its documented
meaning), access-denied keys, and the status bar (knowledge counts, read-only mode, 64-bit view).
Pixel-level review is pending (see KNOWN_ISSUES).

Editing and search are verified by `tests/UiHarness/WorkflowHarness.cs`, which hosts the real application in-process (menus cannot
be opened in the non-interactive session) and exercises commands, dialogs, bindings and the change service under
`HKCU\Software\RegLensTests\<guid>`: DWORD/QWORD/string/multi-string editing and validation, hexadecimal/decimal
switching, preview cancel, new/rename/delete of values and keys, acknowledgement for key deletion, subtree backup and
undo, undo refusal after a concurrent change, change history, read-only enforcement, Find (key names, path fragments, data,
go to value) and Knowledge Search (natural-language query, go to entry, unknown stays unknown), and the registry file viewer
(effects against the current state, no change on open, malformed files refused, confirmed import with acknowledgement).
Export uses the common Save dialog, which the harness does not drive; the writer and snapshots are covered by tests.
