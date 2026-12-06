# Testing

All tests run on the developer machine without network access (except NuGet restore) and never modify system
configuration. Registry tests write only under `HKEY_CURRENT_USER\Software\RegLensTests\<guid>` and remove that key
afterwards.

## Automated tests

```powershell
dotnet build RegLens.sln
dotnet test RegLens.sln
```

| Project | Scope |
|---|---|
| `tests/RegLens.Tests` | Unit tests without registry access. Core: paths, value data and formatting, value editing and parsing, `.reg` parsing and writing, risk classification, redaction, verification rules. Knowledge: patterns, aliases, resolver ranking and parent context, value interpretation, constraints, packages (integrity, rejection, conflicts), `.reg` analysis. Documentation: ADMX/ADML parsing and incremental ingestion from generated templates. Persistence: migrations, FTS search, revisions, corruption recovery, user data. AI: request building and redaction, response schema and parser (URL filtering, status, rejection of invalid answers), limits, deduplication, both providers against HTTP stubs. |
| `tests/RegLens.Integration.Tests` | Real Win32 registry reads and writes through `RegistryChangeService` under the test key: every value type round trip, create/rename/delete of values and keys, backups, verification, undo, undo conflicts after concurrent changes, permissions restored by undo of a key deletion, read-only refusal, search. Each test asserts its key is inside the test namespace before writing. |

Current result: 258 tests (244 unit, 14 integration), all passing. Tests use the English resources whatever the
language of the computer (`TestCulture` module initializers); `LocalizationTests` checks the resource files of every
project from source, and `ResearchTests` checks that prompts stay English when the interface is Turkish.

## UI workflow harness

`tests/UiHarness/WorkflowHarness.cs` is a .NET file-based app that hosts the real RegLens application in-process and
drives commands, dialogs and bindings (menus cannot be opened in a non-interactive session). It answers native
message boxes automatically and fails when an unexpected dialog appears. A handler that opens further modal dialogs
must first `await` (leaving the timer tick that answers dialogs), or the nested dialog is never answered.

```powershell
dotnet build tests/UiHarness/WorkflowHarness.cs
# Empty data folder with settings.json:
# {"RegLens":{"Security":{"StartWithEditingEnabled":true},"Knowledge":{"IngestTemplatesAutomatically":false}}}
<harness exe> --data=<folder> --path=HKCU\Software\RegLensTests\<new guid> --log=<log file>
```

The log lists `PASS`/`FAIL` lines and ends with `ALL PASSED`. Coverage (87 checks): value editing for every editor
and validation, hexadecimal/decimal switching, preview cancel, new/rename/delete of values and keys, acknowledgement
for key deletion, subtree backup and undo, undo refusal after a concurrent change, change history, read-only
enforcement, Find, the undescribed entries report (listing, request preview without data, CSV, Go to), Knowledge Search, the registry file viewer and import, Credential Manager round trip with a
temporary `RegLens/Test/<guid>` target, AI research against a loopback stub provider (request preview, send, stored
as AI Inferred and shown in the Inspector), Settings (validation, deleting AI knowledge, text size applied and saved, persistence), and navigation
(column sort indicators and their accessible state, address bar suggestions for subkeys and root keys, Organize
Favorites move/rename/open and the folder submenus of the Favorites menu, a key with 1,001 subkeys listed by name with expanders corrected in the background, and accessible expander names).

## Installer

```powershell
./tools/Build-Installer.ps1
```

Build-time ICE validation runs on every MSI build. The package contents can be inspected read-only with the
`WindowsInstaller.Installer` COM object (file count, shortcut, `ALLUSERS`, platform). Installing the MSI changes the
machine and is a manual step.

## Manual checks

These cannot be automated in the non-interactive development session and must be done on a desktop:

- Menus, context menus and their keyboard accelerators.
- Visual review of light, dark and high-contrast themes at 100 %, 150 % and 200 % scaling.
- Common file and folder dialogs (open/export registry file, package import/export, data folders).
- "Restart as Administrator" (UAC prompt).
- AI research against a live provider (Tools > AI Provider Settings > Test Connection first).
- MSI install, upgrade and uninstall on a clean machine.
