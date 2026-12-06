# Known Issues and Limitations

## Open

- **The installer and binaries are unsigned.** No code-signing certificate is available in development; SmartScreen
  will warn. Sign the MSI and `RegLens.exe` for releases. Installing, upgrading and uninstalling the MSI has not
  been exercised on this machine (it would change the host); the package tables were inspected instead.
- **The MSI has no wizard UI** (fixed install folder `Program Files\RegLens`; `msiexec /i <msi> INSTALLFOLDER=<dir>`
  changes it).

- **Package import/export and folder selection are not automated.** They use the common Open, Save and folder
  dialogs, which the UI harness does not drive. Package loading, validation, integrity, conflict handling and
  commit are covered by unit tests.
- **The user interface is English only.** Settings has no interface language option; the administrative template
  language (Settings > Knowledge) selects the language of template-derived knowledge.

- **AI providers are not tested against the live services.** No credentials are available in development, so the
  Anthropic provider is verified only by compilation and its pre-send checks, and the OpenAI-compatible provider
  against a local loopback stub (UI harness) and HTTP stubs (unit tests). The first real use should start with
  Tools > AI Provider Settings > Test Connection.
- **OpenAI-compatible requests use `max_tokens`.** Some newer OpenAI models expect `max_completion_tokens` instead
  and may reject the request; compatible local servers accept `max_tokens`.
- **Connection tests are not counted** toward the daily request limit or the monthly token budget (they send a
  fixed message of a few tokens and no registry data).
- **AI knowledge is cached per entry, not per Windows build.** A stored answer is reused on later builds; the build it
  was researched on is recorded in its verification notes, and sending the request again refreshes it.

- **Visual verification in automation.** The development shell has no interactive desktop, so screenshots of the
  running application cannot be captured there (WPF rendering and screen capture both fail with "handle is invalid").
  UI behavior is verified through UI Automation instead (tree, list, Inspector content, accessible names). Visual
  review of themes, spacing and high-DPI rendering must be done on an interactive desktop.
- **Large keys.** Expanding a key lists subkey names and then queries each child once to decide whether it shows
  an expander. For keys with tens of thousands of children (for example `HKCR\CLSID`) this takes noticeably longer
  than listing names alone; the UI stays responsive because the work runs on the thread pool.
- **Tree expander buttons** are exposed to UI Automation without a name; screen readers use the tree item's
  Expand/Collapse pattern instead.

- **Template context across files.** Category names and "supported on" texts declared in one template (for example
  `Windows.admx`) are used when indexing other templates. If only the declaring file changes, records from other
  files keep the old texts until they change themselves or the user runs Tools > Rebuild Administrative Template
  Knowledge.
- **Knowledge database size.** With all 225 Windows templates indexed the database is about 54 MB, mostly policy
  explanation text (each element of a policy carries the policy's explanation so the Inspector is self-contained).
- **Settings outside administrative templates** (for example Security Settings such as certificate auto-enrollment)
  are not described by ADMX files and remain unknown unless curated knowledge covers them.

- **Menus are not covered by automated UI tests** (popups cannot open in the non-interactive session). Editing
  commands are tested through the in-process harness; menu wiring needs a manual check on a desktop.
- **Backups do not include security descriptors.** Undo restores keys, values and data types but not permissions.
  The preview states this limitation.

- **Knowledge search ranking** uses FTS5 BM25 weights. Seed entries are titled with their value names (for example
  `HideFileExt`), so a descriptive query can rank a related entry first; the intended entry appears near the top.

## Resolved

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
