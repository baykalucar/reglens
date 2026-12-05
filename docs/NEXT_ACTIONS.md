# Next Actions (prioritized)

Update this list as work completes. The first unchecked item is the next task.

1. [x] WPF application shell: composition root (DI, configuration, logging), themes (light/dark/high contrast),
       main window layout (menu, toolbar, address bar, tree, value list, Inspector, status bar), persisted window state.
2. [x] Registry tree (lazy loading, stock icons, access-denied indicators, keyboard, context menu) and value list
       (sorting, optional columns, copy).
3. [x] Registry Inspector (Overview, Examples, Technical, Sources) bound to the knowledge resolver.
4. [ ] Navigation polish: address bar autocomplete for subkeys, Favorites folders and an Organize Favorites dialog,
       sort indicators in column headers.
5. [ ] ADMX/ADML ingestion (RegLens.Documentation) as a cancellable background task with progress.
6. [ ] Editing: Enable Editing toggle, edit dialogs (string, DWORD/QWORD with knowledge options, multi-string,
       binary), new/rename/delete key and value, change preview dialog, undo, change history window,
       Restart as Administrator.
7. [ ] Find (registry search) window and Knowledge Search window.
8. [ ] Smart .reg file viewer with preview-before-apply import; export key to .reg.
9. [ ] AI enrichment (provider abstraction, OpenAI-compatible + Anthropic providers, credential storage,
       privacy preview, validation, caching, cost limits) and "Research this entry".
10. [ ] Settings dialog (all categories), knowledge package import/export UI, diagnostics.
11. [ ] Installer (MSI via WiX SDK), publish profile, README, architecture/knowledge/threat-model/testing docs.
