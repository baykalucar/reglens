# Decisions

Architecture and engineering decisions, newest last. Each entry: decision, reason, consequences.

## D1. Two test projects instead of one per production project
Unit tests (`RegLens.Tests`) and registry integration tests (`RegLens.Integration.Tests`) are separated so
the integration suite, which writes under `HKCU\Software\RegLensTests\<guid>`, can be run or skipped on its own.
Seven test projects would add build time without isolation benefits.

## D2. Knowledge stored as JSON plus indexed columns
Each record is stored as its canonical JSON (`KnowledgeJson`) with indexed columns for lookup (normalized path,
kind, value name, pattern flag, status, origin, provenance) and normalized child tables for sources, supported
values, examples, revisions, ingestion state and packages. FTS5 (porter, unicode61) indexes the text fields.
The schema can evolve without a migration for every new optional field.

## D3. Separate knowledge.db and userdata.db
`knowledge.db` is replaceable (can be rebuilt from seed packages and ADMX ingestion, or swapped for a custom
database in settings). `userdata.db` holds machine-specific favorites, history, change log, preferences and
counters and is never shipped or shared.

## D4. Settings in JSON, not SQLite
Defaults ship in `appsettings.json` (bound with Microsoft.Extensions.Configuration); user changes are saved to
`%LOCALAPPDATA%\RegLens\settings.json` atomically. Settings are human-readable and survive a corrupt database.

## D5. Hand-written MVVM
`ObservableObject`, `RelayCommand` and `AsyncRelayCommand` (in `RegLens.App.Infrastructure`) are enough; no
MVVM framework dependency.

## D6. Custom WPF templates instead of the WPF Fluent theme
WPF's `ThemeMode`/Fluent styles produce a modern, rounded, spacious look, which conflicts with the
Registry Editor / Sysinternals visual mandate. Instead, `Themes/Controls.xaml` provides compact templates for all
used controls, and color dictionaries (`Light`, `Dark`, `HighContrast`) are swapped at runtime by `ThemeManager`.
High contrast maps every brush to `SystemColors`. Title bars follow the theme via `DWMWA_USE_IMMERSIVE_DARK_MODE`.
The System theme follows the documented `AppsUseLightTheme` personalization value.

## D7. Icons
Folder and computer icons come from the shell (`SHGetStockIconInfo`) so they match File Explorer and Registry
Editor exactly. Toolbar and status glyphs use Segoe Fluent Icons / Segoe MDL2 Assets (installed with Windows).
Value type icons are small "ab" / "011" text glyphs in the spirit of Registry Editor. The application icon is
generated from code by `tools/MakeIcon.cs` (GDI+, because WPF rendering is unavailable in non-interactive sessions).

## D8. Elevation by relaunch
The manifest is `asInvoker`. "Restart as Administrator" starts a new process with the `runas` verb and passes the
current location with `--path=`. RegLens never elevates silently.

## D9. Logging
A small built-in file logger (`FileLoggerProvider`) writes daily files under `%LOCALAPPDATA%\RegLens\Logs` with a
retention period. Log messages never include registry data, credentials or API keys. No third-party logging package.

## D10. Knowledge resolution reports provenance separately from warnings
`ResolvedKnowledge.MatchNote` explains how a record was matched (alias or pattern) and is shown in the Inspector
header. `KnowledgeResolutionResult.Warnings` is reserved for conditions the user must notice (version mismatch,
AI-inferred knowledge, type mismatch, conflicts), so the Inspector does not repeat the same text twice.

## D11. Values list knowledge columns resolve locally in the background
When a key is selected, values are listed first; knowledge for each value is then resolved on the thread pool from
the local database and cached by the resolver. This never calls AI, and the Description / Knowledge / Risk columns
fill in without blocking the UI.

## D12. Installer
No Windows SDK packaging tools are installed on the build machine, so MSIX is not produced. The installer will be an
MSI built with the WiX Toolset SDK (NuGet). Packages are unsigned; signing is documented for release builds.
Implemented with WixToolset.Sdk 5.0.2 (build-time only, not shipped): WiX 6 and later add an Open Source Maintenance
Fee condition for commercial use, while 5.x is under the plain MS-RL license and has everything needed here. The
installer project is not part of RegLens.sln, so regular builds and tests do not depend on WiX. The MSI installs per
machine (Program Files, Start menu shortcut) from a self-contained ReadyToRun publish, so no .NET runtime is required;
the application keeps `asInvoker`. No license dialog: the project has no license text to show (see D31 for the install folder wizard).

## D13. File-based C# tools
Developer utilities (for example `tools/MakeIcon.cs`) use .NET 10 file-based apps (`dotnet run file.cs`) instead of
PowerShell scripts or extra projects.

## D14. Administrative templates are documentation-derived knowledge with literal semantics
ADMX/ADML files are parsed (DTDs prohibited, size bounded) and converted to knowledge records whose origin is
`AdministrativeTemplate`. Records are Verified because they cite the installed template file (Official for
`Microsoft.*` namespaces, Vendor otherwise). Only data stated in the template is used: when a template does not state
the data written for an enabled/disabled state or a check box, the record says so instead of assuming 1 and 0.
Categories and supportedOn texts are resolved across files. One record is generated per policy, hive and value, plus
one key record per policy key and file. Ingestion is incremental by SHA-256 of ADMX + selected ADML + generator
version; removed templates are purged. ADML language: setting, then the display language, its parent, then en-US.

## D15. Resolution tiers
Ranking follows the specification: curated verified knowledge (exact before pattern) outranks
documentation-derived (template) knowledge, which outranks community, unknown and AI-inferred knowledge.
Template records are excluded from conflict detection because they describe what one policy writes, not the full
value domain.

## D16. Contentless full-text index
Schema version 2 replaces the FTS5 table with a contentless one (`contentless_delete=1`, SQLite 3.43+; the bundled
version is 3.53) keyed by a stable `entry.fts_rowid` column. Text is no longer stored twice and index rows are
deleted by key instead of by scanning. Search snippets are computed from the record. With all 225 Windows templates
ingested, the database shrank from 75 MB to 54 MB and full ingestion dropped from about 20 s to 3-4 s.

## D17. Relaxed JSON escaping for stored records
Records are serialized with `UnsafeRelaxedJsonEscaping` because they are stored in SQLite and package files and are
never embedded in HTML or script. Localized text is stored as-is instead of as escape sequences.

## D18. Editing user interface
- Edit commands are disabled in read-only mode; Modify then opens the editor as a read-only viewer (useful for long
  data). Enable Editing asks for confirmation once per session; restarting starts read-only again.
- Every change shows the preview dialog. High and Critical risk changes and key deletions additionally require an
  acknowledgement check box, and Enter does not apply them.
- Knowledge influences the preview only when it is Verified: its risk rating can raise the assessed risk and its
  documented values, ranges, types and flags produce advisory warnings (`ValueConstraintChecker`). AI-inferred or
  community knowledge never changes confirmation behavior, and warnings never block raw editing.
- Data that the type's editor cannot reproduce byte-for-byte (missing terminators, embedded empty strings, wrong
  lengths) is edited as binary and keeps its type, so opening and saving never silently changes data.
- Edit > Undo Last Change (Ctrl+Z) only undoes changes made in the current session; older changes are undone from the
  Change History window. Both use the change service's conflict checks.

## D19. UI tests by in-process harness
Menus and context menus open popups, which cannot be created in the non-interactive development session, and posted
keystrokes are ignored by inactive WPF windows. The editing workflow is therefore tested by a .NET file-based app
(`tests/UiHarness/WorkflowHarness.cs`) that hosts the real application, executes its commands and operates the real
dialogs; native message boxes are answered by a helper thread. It is not part of `dotnet test` because it needs a
window station and writes to the registry (test namespace only).

## D20. Find and Knowledge Search windows
Both are modeless tool windows (one instance each) so results stay available while browsing. Find searches the
current key or all root keys on a background thread with streamed results, progress, Stop, and a cap of 10,000
results; text containing a backslash also matches key paths. Knowledge Search queries the local FTS index only
(debounced as you type) and never calls AI. Pattern entries open the deepest fixed part of their path.

## D21. Registry file viewer and import
`RegFileAnalyzer` (RegLens.Knowledge) compares each operation of a parsed .reg file with the current registry,
simulating earlier operations of the same file, and attaches risk, knowledge status, the documented meaning of the
new data and constraint warnings. State that cannot be read is reported as unknown, never guessed. Opening a file
(from File > Open, Ctrl+O or the command line) never imports it. Files with any parse error cannot be imported.
Import re-analyzes first and refuses if the registry changed since the list was shown, asks for confirmation (with an
acknowledgement when keys are deleted or risk is High/Critical), then applies each changing operation in file order
through the change service with a shared batch id; it stops at the first failure and reports what was applied. Each
applied change is undoable individually from Change History. Export writes UTF-16 "Version 5.00" files and reports
keys that could not be read.

## D22. AI research
- Providers: the Anthropic provider uses the official `Anthropic` NuGet package (13.17.0; dependencies are .NET
  framework packages and Microsoft.Extensions.AI.Abstractions). Justification: the vendor maintains the wire
  protocol, typed errors, retries and structured output, which RegLens would otherwise re-implement and keep current.
  It is referenced only by RegLens.AI. The OpenAI-compatible provider uses `HttpClient` (no package). Server-side
  refusal fallback is enabled for Anthropic requests. Default model `claude-opus-5-5`, 16,000 output tokens
  (thinking counts against the limit).
- Requests contain only redacted metadata (path, value name, type, view, Windows family and build) and local non-AI
  documentation; the current value data is added only when the setting allows it and the user ticks it for that
  request. The research dialog shows the exact text and the fixed instructions before anything is sent.
- Answers must match a versioned JSON schema (v1) and pass a strict parser plus `KnowledgeRecordValidator`.
  "Not recognized" stores nothing. Records are always AI Inferred, sources are AIGenerated, and links are kept only
  when they appeared in the documentation given to the model. Verified knowledge is never replaced (separate record
  ids; the resolver ranks verified knowledge first).
- Identifying path segments (SIDs, user names) become pattern parameters so stored knowledge contains no data from
  this computer; when that is not possible (identifying value names) the answer is shown but not saved.
- Limits (requests per day, optional monthly token budget) are enforced before sending; usage counters live in
  userdata.db. Concurrent requests for the same entry are merged. API keys are stored only in Windows Credential
  Manager (generic credentials, per user); OpenAI-compatible endpoints must be HTTPS except loopback.

## D23. Settings window and knowledge packages UI
Tools > Settings has General, Knowledge, AI, Security, Privacy and Advanced tabs. Only settings that the application
honors are shown; values are applied on OK, while actions (package import/export, clearing history, compacting
databases, deleting AI-researched knowledge) run immediately and report their result. Log level and log retention
apply at the next start. Package import shows a summary (valid, invalid, conflicting entries and lowered
verification claims) and asks for confirmation. Entries whose identifier already belongs to other knowledge are
skipped (`KnowledgePackageService.FindConflicts`), so a package can never replace curated, template, AI or user
knowledge; re-importing a package replaces only its own entries. Export offers researched knowledge (AI and user) or
all knowledge. Diagnostics list versions, data locations, database schema and sizes, knowledge statistics and the AI
state (never keys or registry data) and can be copied.

## D24. Navigation polish
Address bar suggestions list subkey names only (`RegistryBrowser.GetSubKeyNamesAsync`, no per-child queries) after a
120 ms pause, keep the text exactly as typed before the last backslash, and are limited to 50 alphabetical matches;
the splitting logic is in Core (`RegistryAddressCompletion`) so it is unit-tested. Suggestions open only for edits
typed by the user, never for programmatic address changes. The popup does not take focus: Up/Down select, Tab
completes, Enter navigates, Esc closes, as in File Explorer. Favorites folders are one level deep (as in Registry
Editor's flat list, grouped like the Internet Explorer menu); folder names cannot contain a backslash. Sort indicators
are a chevron at the top of the sorted column header (File Explorer style) driven by the header's `Tag`, with the
sort state exposed through `AutomationProperties.ItemStatus`.

## D25. Text size
The Appearance text size is applied through application-level `UiFontSize`/`UiTitleFontSize` resources used by the
window, menu and popup styles, so it reaches menus and context menus (separate visual trees) without per-window
code. Only four sizes are offered (12, 13, 14 and 16 px, that is 9 to 12 pt); stored values are snapped to the
nearest one. Icon glyph sizes stay fixed so toolbars keep their native proportions. It adds to Windows display
scaling, which WPF already honors per monitor.

## D26. OpenAI-compatible endpoint completion
A base address is completed to the Chat Completions address before sending: an Azure resource address without a
path (`*.openai.azure.com`, `*.cognitiveservices.azure.com`, `*.services.ai.azure.com`) becomes
`/openai/v1/chat/completions` (Azure OpenAI v1 API, model = deployment name), another address without a path gets
`/v1/chat/completions`, and a path ending in `/v1` gets `/chat/completions`. Other paths are used unchanged, so
deployment-style Azure URLs with `api-version` keep working. Azure hosts authenticate with the `api-key` header.
A bare Azure resource address answers a POST with an empty 200 response, which previously surfaced only as
"The provider's response could not be read".

## D27. Structured-output fallback for OpenAI-compatible models
Strict `json_schema` output is requested first. Models without structured outputs (for example older Azure
gpt-4o deployments) answer with a 400 that names `response_format`; only that error triggers one retry with
`json_object` mode and the schema appended to the system instructions, and then one without a format (a surrounding
Markdown code fence is removed). Each attempt sends the same approved request; the schema text contains no
registry data. All answers still pass `ResearchResponseParser`, so the weaker modes cannot store unvalidated output.

## D28. Recognition threshold and readable paths in redaction
The research instructions first asked for "recognized: false" unless the model had specific knowledge of the exact
entry. Models applied this too strictly (gpt-4o declined `HKEY_CURRENT_CONFIG\Software\Fonts`). The rule is now:
recognized when the model knows what the key or value is for from documentation or established knowledge, with gaps
in `uncertainty`; not recognized when it would have to guess from the name. Answers remain AI Inferred and validated,
so verified knowledge is never overridden.
The token rule of `SensitiveDataRedactor` redacted readable URL paths (documentation links became
`https://learn.microsoft.<token>`). Runs made of at least three short word segments joined by separators are now
kept; random base64/hex runs (long segments, or segments mixing letters with several digits) are still redacted.

## D29. Large keys list names first
Deciding whether a child shows an expander needs one open and `RegQueryInfoKey` per child. For `HKCR\CLSID`
(about 13,000 children, a merged view) that takes 1.2-3.9 s, against 0.1-0.25 s for names alone; opening children
relative to a parent handle (`IRegistryReader.GetSubKeyInfos`) was measured and is not faster, because the cost is
the per-child open in the kernel. Keys with more than 1,000 subkeys are therefore shown with every child expandable,
and a background query removes expanders from children without subkeys. Children the user has already expanded and
results for a reloaded key are left alone. Smaller keys keep the exact listing in one step.

## D30. Re-indexing templates that use changed definitions
Each ADMX lists the namespaces it references (`policyNamespaces/using`). When a file changes or is added, unchanged
files that reference its target namespace are generated again in the same run, because their category paths and
"supported on" texts come from it. A removed file cannot be parsed any more, so after a removal the files that
reference a namespace no present file declares are regenerated. No new database columns are needed. Because nearly
every Windows template references `Microsoft.Policies.Windows`, an update of `Windows.admx`/`Windows.adml`
re-indexes almost all templates (a full run takes about 17 s).

## D31. Installer wizard
The MSI uses `WixUI_InstallDir` from `WixToolset.UI.wixext` 5.0.2 (same toolset version and MS-RL license as the
SDK; installer project only) so the install folder can be chosen: Welcome, Destination Folder, Ready to Install.
Its license page is bypassed by two `Publish` events (Welcome Next, Destination Back) because there is no license
text; the license dialog remains in the package but is never shown. The bypass applies to new installations
(`NOT Installed`) so the standard maintenance and patch flows are unchanged. Silent installs and
`INSTALLFOLDER=<dir>` on the command line keep working.

## D32. Permissions in key-deletion backups
Deleting a key captures each key's owner, group and DACL as SDDL in the backup snapshot (`RegistryKeySnapshot.
SecurityDescriptor`); a key whose security cannot be read makes the backup incomplete, so the deletion is refused as
for unreadable data. Undo recreates all keys and values first and then applies permissions deepest first, so a
restrictive parent DACL cannot block recreating its children. The DACL is written with `SetAccessControl`, which
keeps explicit entries and protection and recomputes inherited entries from the current parent. The owner is set only
when it differs and the process may set it; otherwise undo succeeds with a note. Undo now returns
`RegistryUndoResult` with these notes, shown after the undo. The SACL is not captured (it needs
`SeSecurityPrivilege`). Other snapshots (exports, conflict checks) do not read security.

## D33. User interface localization (English and Turkish)
Strings are standard .resx resources: each project with user-facing text has `Resources/Strings.resx` (English,
neutral, in the main assembly) and `Strings.tr.resx` (Turkish satellite assembly). No package is added. XAML uses a
small `{l:Loc Key}` markup extension that looks the key up once at load; C# uses the typed `Strings` class. The class
is generated by a `GenerateStringsClass` target in `Directory.Build.targets` into the source folder, before WPF markup
compilation, because the markup compiler's temporary project compiles the C# sources but cannot see files generated
under obj; the generated file is committed. The app's class is public (XAML), the libraries' classes are internal.
The language is chosen in Settings (null follows the Windows display language) and applied at startup by setting the
UI culture; switching at runtime would require rebuilding every view and is not supported. Messages from the
libraries are localized where they are produced, so exceptions and previews reach the UI in the chosen language.
Knowledge content is not translated: it is data with sources, and translating it would create unsourced text. AI
prompts must stay English for consistent model behaviour and validation, so the request builder formats shared
texts through `NeutralLanguage.Use`, which selects the neutral resources for the calling thread. Tests pin the UI
culture to English and check from source that every XAML key exists, that every translation has exactly the English
keys with the same placeholders, access keys and surrounding whitespace, and that views contain no literal text.

## D34. Reporting undescribed entries and researching the checked ones
There is no automatic "describe everything": most registry keys are undocumented application data, AI is only called
on an explicit, previewed request, and unknown must stay unknown. Instead, Tools > Report Undescribed Entries lists
the keys and values under the selected key for which the resolver finds no knowledge (inherited parent context does
not count as a description). The scan reads names and types only, walks at most a chosen depth (default 3) and stops
at 2,000 entries; the default value is left out because it is described with its key. The list can be exported as CSV.
The user checks entries and chooses Research Checked: one confirmation states the count, provider, what is sent and
today's usage, and the exact request of any entry is visible by selecting it. Each entry is a separate request through
the existing enrichment service, so redaction, validation, AI Inferred storage, daily and monthly limits all apply
unchanged; current data is never sent in a batch. At most 50 entries per batch; the batch stops at the first limit,
configuration, authentication or rate-limit failure instead of repeating it. The scanner lives in RegLens.Knowledge
(reader and resolver interfaces only) so it is unit-tested with an in-memory registry.
