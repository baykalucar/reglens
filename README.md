# RegLens — Understand your registry

RegLens is a native Windows Registry explorer and editor with a structured, offline knowledge base. It looks and
works like Registry Editor, and explains what keys and values do, where that knowledge comes from and how far it can
be trusted. Editing is read-only by default and every change is previewed, backed up, verified and undoable.

RegLens is not a registry cleaner, optimizer or chatbot. It never changes the registry on its own, and it works fully
without a network connection.

## Features

- **Registry Editor layout**: menu bar, toolbar, address bar, key tree, value list and a docked Inspector; 64-bit and
  32-bit (WOW6432Node) views; light, dark and high-contrast themes; full keyboard navigation.
- **Inspector**: plain-language and technical explanations, supported values and the meaning of the current data,
  examples, sources, verification status and risk. Unknown entries stay unknown; documented parent keys are shown as
  clearly labelled context.
- **Offline knowledge base** (SQLite with full-text search): built-in curated knowledge, knowledge generated from the
  administrative templates (ADMX/ADML) installed on the computer, pattern-based knowledge for families of keys, and
  importable/exportable knowledge packages.
- **Safe editing** (Edit > Enable Editing): modify, create, rename and delete values and keys with a preview of the
  exact change, automatic backup, verification, Change History and undo that refuses to overwrite later changes.
  High-risk changes and key deletions require an explicit acknowledgement. Elevation is a separate, explicit
  "Restart as Administrator" action.
- **Smart .reg viewer**: opening a `.reg` file shows what each line would do to this computer, with risk and
  knowledge, without importing anything. Import is a separate, confirmed step; each change is backed up and undoable.
  Keys can be exported to `.reg` files.
- **Navigation**: address bar with subkey autocomplete (Up/Down to choose, Tab to complete, Enter to go), Back/Forward/Up,
  Favorites with folders (Favorites > Organize Favorites), recent locations, sortable value columns.
- **Find** (registry search) and **Knowledge Search** (search the knowledge base in your own words).
- **English and Turkish** user interface (Tools > Settings > Appearance > Language; follows Windows by default).
- **AI research on demand** (optional, off by default): "Research this entry" asks a configured provider
  (Anthropic, or any OpenAI-compatible endpoint including local models) about an entry. The exact request is shown
  first, personal identifiers are removed, and current value data is only sent if you include it. Answers are
  validated, stored as *AI Inferred* and reused. Tools > Report Undescribed Entries lists the keys and values under
  a key that have no description, exports the list as CSV, and researches only the entries you check; they never replace verified knowledge. API keys are kept in Windows
  Credential Manager.
- **Privacy**: no telemetry; logs never contain registry values, credentials or API keys.

## Requirements

- Windows 10 or Windows 11 (x64 or Arm64).
- To build: .NET 10 SDK.

## Build, test and run

```powershell
dotnet build RegLens.sln
dotnet test RegLens.sln
dotnet run --project src/RegLens.App
```

Command-line options:

| Option | Meaning |
|---|---|
| `--path=<key>` | Open the given key at startup, for example `--path=HKCU\Software` |
| `--data=<folder>` | Use a separate data folder (settings, databases, backups, logs) instead of `%LOCALAPPDATA%\RegLens` |
| `<file>.reg` | Open the file in the registry file viewer (never imports it) |

The UI workflow test is described in [docs/TESTING.md](docs/TESTING.md).

## Installer

```powershell
./tools/Build-Installer.ps1                  # artifacts/installer/RegLens-<version>-x64.msi
./tools/Build-Installer.ps1 -Platform arm64
```

The script publishes a self-contained build (no separate .NET installation needed) and builds an MSI with the WiX
Toolset 5 SDK (restored from NuGet). The MSI installs per machine into `Program Files\RegLens` and adds a Start menu
shortcut; RegLens itself always runs as the current user. The MSI is not signed; sign release builds with your
code-signing certificate (`signtool sign /fd SHA256 /tr <timestamp-url> /td SHA256 <msi>`). User data in
`%LOCALAPPDATA%\RegLens` is kept on uninstall.

## Keyboard

| Keys | Action |
|---|---|
| Ctrl+L, Alt+D | Address bar |
| F6 | Move between tree, value list and Inspector |
| F5 | Refresh |
| Enter, Del, F2 | Modify, delete, rename the selected value (Del and F2 also work on keys) |
| Ctrl+Z, Ctrl+H | Undo last change, Change History |
| Ctrl+F, Ctrl+Shift+F | Find, Knowledge Search |
| Ctrl+O | Open registry file |
| Ctrl+I | Show or hide the Inspector |

## Data locations

`%LOCALAPPDATA%\RegLens` contains `settings.json`, `knowledge.db` (replaceable knowledge), `userdata.db` (favorites,
history, change log, usage counters), `Backups` and `Logs`. API keys are stored only in Windows Credential Manager
(`RegLens/AI/<provider>`).

## Documentation

- [Product specification](docs/product/SPECIFICATION.md)
- [Architecture](docs/architecture/ARCHITECTURE.md) and [knowledge model](docs/architecture/KNOWLEDGE_MODEL.md)
- [Threat model](docs/security/THREAT_MODEL.md)
- [Testing](docs/TESTING.md), [implementation plan](docs/IMPLEMENTATION_PLAN.md)
- [Progress](docs/PROGRESS.md), [decisions](docs/DECISIONS.md), [known issues](docs/KNOWN_ISSUES.md)
