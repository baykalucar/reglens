# RegLens architecture

RegLens is a .NET 10 WPF desktop application with hand-written MVVM, Microsoft.Extensions dependency injection,
logging and configuration, and two SQLite databases. This document describes the structure as built; decisions and
their reasons are in [DECISIONS.md](../DECISIONS.md).

## Projects and dependencies

```text
RegLens.App ──► RegLens.Registry ─────┐
     │      ──► RegLens.Knowledge ────┤
     │      ──► RegLens.Documentation ┼──► RegLens.Core
     │      ──► RegLens.AI ───────────┤
     │      ──► RegLens.Persistence ──┘
```

| Project | Contents |
|---|---|
| **RegLens.Core** | Domain model with no I/O: `RegistryPath`, `RegistryValueData`, value types and formatting, value editing and parsing, `.reg` parser and writer, `RiskClassifier`, `SensitiveDataRedactor`, knowledge records, `VerificationRules`, and the interfaces other projects implement (`IRegistryReader`, `IRegistryWriter`, `IKnowledgeRepository`, `IUserDataRepository`, `IKnowledgeResolver`, `IAiProvider`, `ICredentialStore`). |
| **RegLens.Registry** | Win32 registry access through `advapi32` (`WindowsRegistryReader`, `WindowsRegistryWriter`, safe handles, `RegRenameKey`), `RegistryChangeService` (the only caller of `IRegistryWriter`), `RegistryBackupStore`, `AccessModeState`, `RegistrySearchService`, `WindowsVersionProvider`. |
| **RegLens.Knowledge** | `KnowledgePattern` (path patterns with parameters and macros), path aliases, `KnowledgeResolver`, `KnowledgeRecordValidator`, knowledge packages, embedded seed packages, value interpretation, `ValueConstraintChecker`, `RegFileAnalyzer`. |
| **RegLens.Documentation** | ADMX/ADML parsing (`AdmxParser`), conversion to knowledge records (`AdmxKnowledgeGenerator`) and incremental ingestion (`AdmxIngestionService`). |
| **RegLens.AI** | Provider implementations (`AnthropicProvider` with the official SDK, `OpenAICompatibleProvider` over `HttpClient`), `ResearchRequestBuilder`, versioned response schema and parser, `KnowledgeEnrichmentService`. It references only Core and therefore cannot reach the registry. |
| **RegLens.Persistence** | `SqliteDatabase` base (WAL, migrations, recovery of unreadable databases), `KnowledgeRepository` (knowledge.db, FTS5 search, revisions, ingestion records, packages), `UserDataRepository` (userdata.db). |
| **RegLens.App** | Composition root (`App.xaml.cs`), views, view models, dialogs, themes, settings, logging, Credential Manager store. |

## Runtime structure

- **Startup** (`App.xaml.cs`): parse `--data`, `--path` and an optional `.reg` file; load settings
  (`appsettings.json` defaults layered with the user's `settings.json`); create the file logger; build the service
  provider; initialize and migrate both databases; install built-in seed packages if missing; prune old backups;
  show the main window in read-only mode; optionally start background ADMX ingestion.
- **Browsing**: `RegistryBrowser` reads keys and values on background threads; `MainViewModel` keeps navigation
  history, selection, the value list and the Inspector. Knowledge for the key and every listed value is resolved
  locally in the background (`IKnowledgeResolver`), never through AI.
- **Inspector**: `InspectorViewModel` is an immutable projection of a `KnowledgeResolutionResult` plus the current
  data. Switching tabs only changes which part is shown.
- **Editing**: dialogs build a `RegistryOperation`; `RegistryChangeService.Prepare` reads the current state,
  classifies risk and produces a `ChangePreview`; the preview dialog requires approval (and acknowledgement for
  high-risk changes and key deletions); `Apply` checks editing mode, detects concurrent changes, saves a complete
  backup (refusing otherwise), applies, verifies by reading back and records the change in userdata.db. `Undo`
  restores from the backup and refuses when the entry changed afterwards.
- **Registry files**: `RegFileParser` (Core) parses; `RegFileAnalyzer` simulates the file against the current
  registry in order; import re-analyzes and then applies each operation through the change service with a shared
  batch id.
- **Knowledge ingestion**: `TemplateIngestionRunner` runs `AdmxIngestionService` in the background with progress
  and cancellation; only changed template files are re-read (hash and timestamp per file).
- **AI research**: only from "Research this entry". `ResearchViewModel` builds a `ResearchPlan` (redacted request
  shown to the user), and `KnowledgeEnrichmentService` checks limits, deduplicates, calls the provider, validates
  the answer and stores it as AI Inferred knowledge. Keys come from `WindowsCredentialStore` at send time.

## Storage

| Store | Contents | Notes |
|---|---|---|
| `knowledge.db` | Knowledge entries (JSON record plus indexed columns), sources, supported values, examples, revisions, ingestion records, installed packages, contentless FTS5 index | Replaceable: can be deleted and rebuilt from seed packages and templates; AI and imported knowledge would be lost. Never contains registry data from this machine. |
| `userdata.db` | Favorites, browsing history, change history, preferences, usage counters | Personal; never part of a knowledge package. |
| `settings.json` | User settings | API keys are never stored here. |
| `Backups\yyyy-MM-dd\*.json` (+ `.reg` for keys) | Exact pre-change state of each change | Pruned after the configured retention. |
| `Logs\*.log` | Operations and errors | No registry values, credentials or keys. |
| Windows Credential Manager | AI API keys (`RegLens/AI/<provider>`) | Per user. |

## Threading

Registry reads, knowledge resolution, search, ingestion, analysis and AI calls run on the thread pool; view models
marshal results to the UI thread and discard results that belong to a previous selection. SQLite connections are
opened per operation (WAL mode allows concurrent reads during ingestion).

## Testing

See [TESTING.md](../TESTING.md): unit tests (Core, Knowledge, Documentation, Persistence, AI), registry integration
tests limited to `HKCU\Software\RegLensTests\<guid>`, and an in-process UI workflow harness.
