# Known Issues and Limitations

## Open

- **The installer and binaries are unsigned.** No code-signing certificate is available in development; SmartScreen
  will warn. Sign the MSI and `RegLens.exe` for releases. Installing, upgrading and uninstalling the MSI has not
  been exercised on this machine (it would change the host); the package tables were inspected instead.

- **Package import/export and folder selection are not automated.** They use the common Open, Save and folder
  dialogs, which the UI harness does not drive. Package loading, validation, integrity, conflict handling and
  commit are covered by unit tests.
- **Turkish is the only translation, and its layouts have not been reviewed on the desktop.** Settings > Appearance >
  Language (Windows, English, Türkçe) applies at the next start. Dialog sizes were made for English; longer Turkish
  labels may wrap or be cut off. The UI harness runs in English; Turkish was checked through UI Automation (menus,
  status bar, address bar, Inspector) but not visually. Access keys in Turkish menus were assigned by hand and are not
  checked for duplicates within a menu.
- **Some texts stay English in Turkish mode by design.** Knowledge records (built-in, ADMX-derived and AI-researched)
  are knowledge data in English, and the administrative template language setting still selects the language of
  template-derived records. AI prompts, the diagnostics report and logs are English. Change descriptions, preview
  summaries and template ingestion messages are stored in the language that was active when they were recorded.

- **AI providers are not tested against the live services.** No credentials are available in development, so the
  Anthropic provider is verified only by compilation and its pre-send checks, and the OpenAI-compatible provider
  against a local loopback stub (UI harness) and HTTP stubs (unit tests). The first real use should start with
  Tools > AI Provider Settings > Test Connection.
- **Connection tests are not counted** toward the daily request limit or the monthly token budget (they send a
  fixed message of a few tokens and no registry data).
- **AI knowledge is cached per entry, not per Windows build.** A stored answer is reused on later builds; the build it
  was researched on is recorded in its verification notes, and sending the request again refreshes it.

- **Visual verification in automation.** The development shell has no interactive desktop, so screenshots of the
  running application cannot be captured there (WPF rendering and screen capture both fail with "handle is invalid").
  UI behavior is verified through UI Automation instead (tree, list, Inspector content, accessible names). Visual
  review of themes, spacing and high-DPI rendering must be done on an interactive desktop.

- **Knowledge database size.** With all 225 Windows templates indexed the database is about 54 MB, mostly policy
  explanation text (each element of a policy carries the policy's explanation so the Inspector is self-contained).
- **Settings outside administrative templates** (for example Security Settings such as certificate auto-enrollment)
  are not described by ADMX files and remain unknown unless curated knowledge covers them.

- **Menus are not covered by automated UI tests** (popups cannot open in the non-interactive session). Editing
  commands are tested through the in-process harness; menu wiring needs a manual check on a desktop.
- **Key owners and auditing settings in undo.** Backups of deleted keys include owner, group and DACL; undo restores
  the DACL (explicit entries and protection; inherited entries are recomputed from the parent). A different owner is
  only restored when RegLens may set it (normally as administrator); otherwise undo reports the difference. Auditing
  settings (SACL) are not backed up, because reading them requires a privilege. Backups made before this version
  contain no permissions; their undo says so. Owner restoration as administrator has not been exercised in tests.

- **Knowledge search ranking** uses FTS5 BM25 weights. Seed entries are titled with their value names (for example
  `HideFileExt`), so a descriptive query can rank a related entry first; the intended entry appears near the top.

## Resolved

- Backups of deleted keys now include permissions (owner, group, DACL), and undo restores them.
- The MSI now has a wizard with an install folder page (Welcome, Destination Folder, Ready to Install).
- Template context across files: when a template that declares categories or "supported on" definitions changes, is
  added or is removed, the templates that reference its namespace are indexed again in the same run.
- OpenAI-compatible models that reject `max_tokens` (asking for `max_completion_tokens`) are retried once with
  `max_completion_tokens`.
- Large keys: keys with more than 1,000 subkeys list their children by name first (`HKCR\CLSID`: about 0.1-0.25 s
  instead of 1.2-3.9 s on the development machine); expanders are corrected in the background.
- Tree expander buttons have accessible names ("Expand"/"Collapse").
- Documentation links in research requests were sent as `https://learn.microsoft.<token>`: the token redaction now
  keeps readable URL paths. The model was also told to decline anything it lacked exact knowledge of; it now answers
  when it knows what the entry is for and states the gaps.
- OpenAI-compatible models without structured outputs rejected research with "'response_format' of type
  'json_schema' is not supported with this model": RegLens now falls back to JSON mode, then to no format.
- AI research against an Azure OpenAI resource address (`https://<name>.openai.azure.com`) failed with "The
  provider's response could not be read": base addresses are now completed to the Chat Completions address, and
  an empty or non-Chat-Completions answer names the endpoint as the likely cause.
- The text size setting was not used: Settings > General > Text size (9, 10, 10.5 or 12 pt) now applies to all
  windows, menus and popups immediately; icon glyphs keep their size.

- Favorites folders could not be managed: Favorites > Organize Favorites renames, moves between folders and deletes;
  the Favorites menu shows folders as submenus.

- Value list rows were announced by their type name to screen readers; rows now expose the value name.
- Navigation notices ("Key not found", "cannot be listed") were overwritten by the asynchronous key load.
- All dialogs failed to open: the `DialogWindow` style set `WindowStartupLocation`, which is not a dependency
  property. The startup location is now set by `DialogService`.
