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

## D13. File-based C# tools
Developer utilities (for example `tools/MakeIcon.cs`) use .NET 10 file-based apps (`dotnet run file.cs`) instead of
PowerShell scripts or extra projects.
