# Next Actions (prioritized)

Update this list as work completes. The first unchecked item is the next task.

1. [x] WPF application shell: composition root (DI, configuration, logging), themes (light/dark/high contrast),
       main window layout (menu, toolbar, address bar, tree, value list, Inspector, status bar), persisted window state.
2. [x] Registry tree (lazy loading, stock icons, access-denied indicators, keyboard, context menu) and value list
       (sorting, optional columns, copy).
3. [x] Registry Inspector (Overview, Examples, Technical, Sources) bound to the knowledge resolver.
4. [x] ADMX/ADML ingestion (RegLens.Documentation) as a cancellable background task with progress.
5. [x] Editing: Enable Editing toggle, edit dialogs (string, DWORD/QWORD with knowledge options, multi-string,
       binary), new/rename/delete key and value, change preview dialog, undo, change history window,
       Restart as Administrator.
6. [x] Find (registry search) window and Knowledge Search window.
7. [x] Smart .reg file viewer with preview-before-apply import; export key to .reg.
8. [ ] AI enrichment (provider abstraction, OpenAI-compatible + Anthropic providers, credential storage,
   - Done: AI layer (c9e1805: providers, schema v1, parser, request builder, limits, dedupe, 27 tests),
     WindowsCredentialStore, AiResearchServices and DI registration.
   - Remaining: Research dialog (preview, optional value approval, cancel, result), AI Provider Settings dialog
     (key entry into Credential Manager, connection test), MainViewModel.Research.cs commands, Tools menu and
     Inspector "Research this entry" link, reload Inspector after storing, harness checks with a fake provider,
     DECISIONS D22 (Anthropic SDK dependency, URL dropping, storage as pattern, cache identity without build),
     KNOWN_ISSUES (OpenAI-compatible uses max_tokens; connection test usage not counted).
       privacy preview, validation, caching, cost limits) and "Research this entry".
9. [ ] Settings dialog (all categories), knowledge package import/export UI, diagnostics.
10. [ ] Installer (MSI via WiX SDK), publish profile, README, architecture/knowledge/threat-model/testing docs.
11. [ ] Navigation polish: address bar autocomplete for subkeys, Favorites folders and an Organize Favorites dialog,
       sort indicators in column headers.
