# RegLens — Permanent Engineering Instructions

**RegLens — Understand your registry.** A native Windows Registry explorer and editor with a structured,
offline-first knowledge base. The complete product and engineering specification is in
[docs/product/SPECIFICATION.md](docs/product/SPECIFICATION.md). This file holds the constraints that apply to
every change.

## Resuming work (read first in every new session)

1. Read this file, then `docs/PROGRESS.md`, `docs/NEXT_ACTIONS.md` and `docs/KNOWN_ISSUES.md`.
2. Inspect the repository state (`git status`, `git log --oneline -15`).
3. Build and test: `dotnet build RegLens.sln` and `dotnet test RegLens.sln`.
4. Continue with the first unfinished item in `docs/NEXT_ACTIONS.md` without asking for confirmation.
5. After each meaningful step: update `docs/PROGRESS.md` / `docs/NEXT_ACTIONS.md`, record decisions in
   `docs/DECISIONS.md`, and commit with a descriptive message.

## Product principles (non-negotiable)

1. Native Windows experience; handcrafted, professional UI; familiar Registry Editor interaction patterns.
2. Knowledge Base First, AI on Demand. Selecting an entry or switching Inspector tabs never calls AI.
3. Offline-first. Browsing, editing, local knowledge, ADMX knowledge, search, favorites and backups work without a network.
4. Minimal dependencies. Prefer .NET / Windows built-ins; justify every new package in `docs/DECISIONS.md`.
5. Explainability: always show where knowledge came from and how trustworthy it is. Unknown stays unknown.
6. Safe modification: read-only by default; preview, backup, explicit approval, verify, history, undo.
7. Privacy by default: no telemetry; nothing is sent externally without an explicit, previewed user action.
8. No unnecessary architectural complexity; no speculative infrastructure (Phase 7 items stay unimplemented).

## Technology

C# / .NET 10 LTS / WPF / MVVM (hand-written, no MVVM framework) / SQLite (Microsoft.Data.Sqlite, FTS5) /
Microsoft.Extensions.{DependencyInjection, Logging, Configuration} / xUnit. No Electron, WebView or web UI.

## Architecture boundaries

| Project | Responsibility | May reference |
|---|---|---|
| RegLens.Core | Domain models, registry paths/values, .reg parsing, risk, redaction, verification rules, interfaces | — |
| RegLens.Registry | Win32 registry access, change service (preview/backup/apply/verify/undo), search | Core |
| RegLens.Knowledge | Pattern matching, aliases, resolver, packages, seed knowledge | Core |
| RegLens.Documentation | ADMX/ADML parsing and incremental ingestion | Core |
| RegLens.AI | Provider abstraction, request building, response validation, enrichment | Core |
| RegLens.Persistence | SQLite databases, migrations, repositories, FTS | Core |
| RegLens.App | WPF views, view models, dialogs, composition root | all |

- No registry access, SQL or HTTP inside UI event handlers or code-behind; go through services.
- Only `RegistryChangeService` may call `IRegistryWriter`. AI code must never reference RegLens.Registry.
- `knowledge.db` (replaceable knowledge) and `userdata.db` (favorites, history, change log, preferences) stay separate.
- Knowledge records must never contain current registry data from this machine.

## Security and safety boundaries

- Start read-only. Editing requires the explicit Edit > Enable Editing toggle. Never run elevated by default;
  elevation is an explicit "Restart as Administrator" action.
- Every modification: validate → read state → assess risk → back up → preview → explicit approval → apply →
  verify → record history. Refuse if a complete backup cannot be made. Detect concurrent changes; never
  silently overwrite. Undo refuses on conflicts.
- AI may explain and suggest; it never modifies the registry. Model output and fetched documentation are
  untrusted data, never instructions. AI output is always stored as AI Inferred; fabricated URLs are dropped.
- Never send current registry data externally without explicit approval; redact SIDs, user/computer names,
  profile paths, device instance IDs and tokens. Logs never contain registry values, credentials or API keys.
- API keys live only in Windows Credential Manager. Never commit credentials.
- Tests never modify production configuration; registry tests use `HKCU\Software\RegLensTests\<guid>` only.

## Knowledge rules

- Resolution order: exact verified → verified pattern → documentation-derived → cached/AI → unknown with
  clearly labelled parent context. AI-inferred knowledge never overrides verified knowledge.
- Verification status is derived from evidence (`VerificationRules`), never taken from a claim.
- Risk and verification are separate. Do not fabricate defaults, ranges, sources or examples.
- Do not assume every DWORD is Boolean, or that an absent value equals zero.

## Visual design mandate

Look like a Microsoft/Sysinternals utility (Registry Editor, Autoruns, Process Explorer, Event Viewer).
Segoe UI 9pt, native-looking controls, compact information-dense layouts, menu bar, toolbar, address bar,
tree + list + Inspector, status bar, subtle separators, standard selection colors, light/dark themes,
high DPI, full keyboard navigation, accessible names.
Never: dashboard/card layouts, oversized type, gradients, heavy rounding, glassmorphism, floating buttons,
emoji or sparkle icons, decorative animation, chat UI or a permanent prompt box.

## Engineering discipline

- Keep the solution building and all tests green after every step; fix root causes.
- No placeholder implementations presented as complete. Report status and limitations honestly in
  `docs/PROGRESS.md` and `docs/KNOWN_ISSUES.md`.
- Do not invent Windows APIs, registry behavior or documentation. Mark unverifiable knowledge AI Inferred.
- Incremental, logically scoped commits with descriptive messages.
