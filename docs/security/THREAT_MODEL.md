# RegLens threat model

RegLens reads and edits the Windows Registry of the computer it runs on, keeps a local knowledge base, parses files
supplied by the user (`.reg`, ADMX/ADML, knowledge packages) and can, on explicit request, send a question about one
registry entry to an AI provider. This document lists the assets, trust boundaries, threats and mitigations as
implemented.

## Assets

- **Registry integrity**: an incorrect change can make Windows unbootable, weaken security or break applications.
- **Registry contents**: values can contain personal data, user and computer names, SIDs, paths, device identifiers
  and secrets stored by applications.
- **AI API keys** and the user's AI spending.
- **Change history and backups** (needed to recover).
- **Knowledge integrity**: misleading knowledge could lead the user into a harmful change.

## Trust boundaries

| Boundary | Untrusted input |
|---|---|
| User-supplied files | `.reg` files, knowledge packages, ADMX/ADML templates (including from configured folders) |
| AI provider | Model output, including text that looks like instructions, links and claimed sources |
| Network | Provider endpoint configured by the user |
| Registry | Data written by other software (arbitrary sizes, types and content) |
| Process privilege | Elevated instance after "Restart as Administrator" |

## Threats and mitigations

### Unintended or harmful registry modification

- Read-only by default; editing requires Edit > Enable Editing, and `RegistryChangeService.Apply` refuses when
  editing is off. Only `RegistryChangeService` calls `IRegistryWriter`.
- Every change: validation, state read, risk classification (`RiskClassifier` plus verified knowledge), complete
  backup (the change is refused if the backup is incomplete or cannot be read back), preview of the exact change,
  explicit approval, acknowledgement for High/Critical risk and key deletion, read-back verification, history record.
- Concurrent changes between preview and apply are detected and refused; undo refuses when the entry changed after
  the change.
- `.reg` files are never executed on open; the viewer simulates them. Import re-analyzes, needs confirmation and
  applies each operation through the change service (backed up and undoable).
- RegLens never runs elevated by default (`asInvoker` manifest); elevation is an explicit relaunch.
- No cleaning, optimization or automatic recommendations.

### Malicious or malformed input files

- `.reg` files: size limit 64 MB, strict parser, malformed files refused with line numbers.
- ADMX/ADML: DTD processing prohibited, document size limited, errors isolated per file.
- Knowledge packages: size limit 100 MB, SHA-256 integrity hash, every record validated, verification re-derived
  from evidence (a package cannot declare itself "Verified"), entries that would replace knowledge from another
  source are skipped, summary shown before import.
- Registry data is displayed as data (no execution, no URL opening from values).

### Untrusted AI output

- AI code (`RegLens.AI`) has no reference to `RegLens.Registry`; answers cannot change the registry.
- Answers must match a closed JSON schema; invalid answers are rejected and not stored.
- Stored as AI Inferred, origin AI; verification rules prevent an AI record from becoming Verified, and resolution
  ranks it below verified and documentation-derived knowledge. AI risk levels do not lower change risk.
- Links are kept only when they appeared in the documentation sent with the request; others are dropped.
- Local documentation in the prompt is delimited and declared as data; system instructions tell the model to ignore
  instructions inside it.

### Disclosure of registry or personal data

- AI requests are only sent from the Research dialog after the user has seen the exact request.
- Paths and text are redacted (`SensitiveDataRedactor`): domain SIDs, profile user names, the current user and
  computer names, e-mail addresses, device instance identifiers and long token-like strings. Redacted path segments
  are sent as pattern parameters.
- Current value data is only included when the user ticks the option (and the setting allows it); it is redacted too.
- Endpoints must use HTTPS (HTTP only for loopback, for local models).
- No telemetry. Logs record operations, hives and identifiers, never value data, credentials or keys.
- Knowledge records never contain this computer's registry data; packages export knowledge only, never user data.

### Credential theft

- API keys are stored only in Windows Credential Manager (per user), read at send time and never written to
  settings, logs or the knowledge base. The settings window does not display stored keys.

### Cost abuse

- Requests per day and monthly token limits, enforced before sending; in-flight duplicate requests are merged;
  answers are reused instead of asking again.

### Loss of recovery data

- Backups are written and read back before a change is applied; databases use WAL and are recovered (renamed and
  recreated) when unreadable; `knowledge.db` and `userdata.db` are separate, so replacing knowledge never touches
  history.

## Residual risks

- Backups of deleted keys include owner, group and DACL, not the SACL; undo restores the DACL and, when permitted, the owner, and reports what it could not restore.
- An elevated instance can change machine-wide settings; risk classification and approval are the only guard.
- Redaction is pattern-based and cannot recognize every personal identifier in free text; the preview is the final
  control.
- The installer and binaries are unsigned until a release signing step is added.
- A user can choose to trust a malicious provider endpoint; RegLens only sends what the user approved.
