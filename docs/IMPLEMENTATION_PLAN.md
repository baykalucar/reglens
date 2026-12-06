# Implementation plan

The roadmap follows section 26 of the [specification](product/SPECIFICATION.md). Current status is tracked in
[PROGRESS.md](PROGRESS.md), the next concrete steps in [NEXT_ACTIONS.md](NEXT_ACTIONS.md).

| Phase | Scope | Status |
|---|---|---|
| Foundation | Solution, project boundaries, central package management, test projects | Done |
| 1. Native Registry Explorer | Tree, value list, address bar, navigation history, favorites, 32/64-bit views, themes, keyboard, status bar | Done; navigation polish open (NEXT_ACTIONS 11) |
| 2. Local Registry Knowledge | Knowledge model, SQLite + FTS5, patterns, aliases, resolver, Inspector, seed packages | Done |
| 3. Documentation Intelligence | ADMX/ADML parsing, incremental background ingestion, template-derived knowledge | Done |
| 4. AI Enrichment | Provider abstraction (Anthropic, OpenAI-compatible), Credential Manager, previewed and redacted requests, validated and cached answers, limits | Done (live services untested, see KNOWN_ISSUES) |
| 5. Safe Registry Editing | Editors, preview, approval, backup, verify, history, undo, elevation by relaunch | Done |
| 6. Advanced Local Utilities | Find, Knowledge Search, .reg viewer/import/export, knowledge packages, Settings, installer | Done |
| 7. Future Platform Capabilities | Shared knowledge, sync, semantic search, snapshots/diff, monitoring, MCP server, enterprise | Not implemented by design |

## Order of work

1. Core domain and registry access with integration tests, so that the change pipeline is safe before any UI uses it.
2. Persistence and knowledge resolution with unit tests.
3. Explorer UI and Inspector (Phase 1-2), then template ingestion (Phase 3).
4. Editing UI on top of the tested change service (Phase 5), verified by the in-process UI harness.
5. Search, registry files, AI research, Settings and packages (Phases 4 and 6).
6. Packaging and documentation, then polish.

## Phase 7

Phase 7 items stay unimplemented. The existing seams that a later phase would use are the knowledge package format
(versioned manifest with integrity hash), `IKnowledgeRepository`, the `Remote` knowledge origin and the provenance
field; no network service, synchronization or monitoring infrastructure is present.
