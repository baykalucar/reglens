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
8. [x] AI enrichment (provider abstraction, OpenAI-compatible + Anthropic providers, credential storage,
       privacy preview, validation, caching, cost limits) and "Research this entry".
9. [x] Settings dialog (all categories), knowledge package import/export UI, diagnostics.
10. [x] Installer (MSI via WiX SDK), publish profile, README, architecture/knowledge/threat-model/testing docs.
11. [x] Navigation polish: address bar autocomplete for subkeys, Favorites folders and an Organize Favorites dialog,
       sort indicators in column headers.

## Follow-up improvements (from KNOWN_ISSUES)

16. [x] OpenAI-compatible providers: Azure resource addresses, structured-output fallback, `max_completion_tokens`.
17. [x] Tree: accessible expander names; large keys list names first and resolve expanders in the background.
18. [x] Administrative templates: re-index dependent templates when a file that declares shared categories or
        "supported on" definitions changes.
19. [x] Installer: install folder selection dialog (WixUI_InstallDir without a license page).
20. [x] Backups of deleted keys include permissions; undo restores the DACL and, when permitted, the owner.
21. [x] Localization: resource-based UI strings, English and Turkish, Settings > Appearance > Language (D33).
22. [x] Undescribed entries report with research of checked entries (D34).
23. [ ] Live check of batch research against a configured provider (statuses, stop on limit or authentication failure).
24. [ ] Desktop review of the Turkish layouts (dialog widths, wrapping, access keys within each menu).

## Remaining (needs an interactive desktop, credentials or a certificate)

12. [ ] Manual desktop pass (docs/TESTING.md "Manual checks"): menus and accelerators, light/dark/high-contrast at
        100/150/200 % scaling and each text size, common file dialogs, Restart as Administrator.
13. [ ] Live AI check: Tools > AI Provider Settings > Test Connection, then Research This Entry, with an Anthropic key
        and with an OpenAI-compatible endpoint (see KNOWN_ISSUES on `max_tokens`).
14. [ ] Install, upgrade (build with a higher version) and uninstall the MSI on a clean machine or VM.
15. [ ] Release signing: sign `RegLens.exe` and the MSI with the project's code-signing certificate.
