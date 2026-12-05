# RegLens — Master Product & Engineering Specification

## 1. Product Identity

**Product Name:** RegLens

**Tagline:** Understand your registry.

**Product Category:** Intelligent Windows Registry Explorer & Editor

**Product Vision:**

Build a professional, native Windows desktop application that allows users to explore, understand, analyze, and safely modify the Windows Registry.

RegLens must combine the familiarity of the standard Windows Registry Editor with a structured, continuously extensible knowledge base that explains registry keys and values in plain language, supported by technical documentation and practical examples.

Artificial intelligence should enhance the product's knowledge capabilities without becoming its primary user interface or creating unnecessary runtime dependencies.

The product should feel like a utility Microsoft or Sysinternals could have developed.

---

## 2. Core Product Principles

The following principles are non-negotiable:

1. Native Windows experience.
2. Handcrafted, professional user interface.
3. Familiar Registry Editor interaction patterns.
4. Knowledge Base First, AI on Demand.
5. Offline-first architecture.
6. Minimal external dependencies.
7. Explainability and transparency.
8. Safe registry modification.
9. User privacy by default.
10. High performance and low resource consumption.
11. Extensible and maintainable architecture.
12. No unnecessary architectural complexity.

The three primary product capabilities are:

- **Explore:** Navigate and discover the Windows Registry.
- **Understand:** Learn what registry keys and values represent.
- **Configure:** Safely modify registry settings with awareness of their potential impact.

---

## 3. Technology Stack

Use the following technology stack:

| Component | Technology |
|---|---|
| Programming language | C# |
| Runtime | .NET 10 LTS |
| Desktop framework | WPF |
| UI architecture | MVVM |
| Registry access | Microsoft.Win32.Registry and native Win32 APIs where necessary |
| Local database | SQLite |
| Data access | Lightweight repository layer, Microsoft.Data.Sqlite or equivalent |
| Full-text search | SQLite FTS5 |
| Configuration | Microsoft.Extensions.Configuration |
| Dependency injection | Microsoft.Extensions.DependencyInjection |
| Logging | Microsoft.Extensions.Logging |
| AI communication | Provider-independent HTTP API abstraction |
| Testing | xUnit or equivalent |
| Packaging | Signed Windows installer or MSIX |
| Version control | Git |

Avoid Electron, embedded browser interfaces, WebView-based primary interfaces, and unnecessary web technologies.

Prefer built-in Windows and .NET capabilities over third-party dependencies whenever practical.

Target Windows 11 and relevant Windows 10 environments. Explicitly document supported OS builds and architectures.

---

## 4. User Interface and Design Mandate

### 4.1 Design Philosophy

The application must feel like a professionally handcrafted native Windows system utility, not an AI-generated application.

Use the following applications as primary design references:

- Windows Registry Editor
- Microsoft Sysinternals Autoruns
- Microsoft Sysinternals Process Explorer
- Windows Event Viewer
- Windows Computer Management

Preserve the familiar interaction patterns of Windows Registry Editor while improving its information and knowledge capabilities.

### 4.2 Mandatory Visual Guidelines

Use:

- Segoe UI or the appropriate Windows system font.
- Native Windows controls.
- Standard Windows system colors.
- Compact and information-dense layouts.
- Traditional menu bars.
- Native-style context menus.
- Standard folder and registry icons.
- Subtle borders and separators.
- Resizable split panels.
- Conventional selection highlighting.
- Consistent spacing and alignment.
- Standard Windows dialogs.
- Professional and restrained visual hierarchy.
- Light and dark themes.
- High DPI awareness.
- Keyboard navigation.
- Accessible controls.

Do not use:

- AI-generated dashboard aesthetics.
- Oversized typography.
- Decorative gradients.
- Excessively rounded containers.
- Card-based layouts for registry browsing.
- Floating action buttons.
- Decorative illustrations.
- Emoji-based interface icons.
- Excessive whitespace.
- Glassmorphism.
- Unnecessary animations.
- Chatbot-style interfaces.
- Permanent AI prompt boxes.
- Decorative AI sparkle icons.

Do not introduce custom visual components unless standard Windows controls are insufficient.

The interface must feel deliberate, consistent, practical, and handcrafted.

### 4.3 Main Window Layout

Implement a classic desktop application layout:

```text
+-----------------------------------------------------------+
| RegLens - Registry Editor                                 |
+-----------------------------------------------------------+
| File  Edit  View  Favorites  Tools  Help                  |
+-----------------------------------------------------------+
| Back | Forward | Up | Registry Address Bar                |
+----------------------+------------------------------------+
|                      | Name          Type         Data    |
| Registry Tree        | ---------------------------------- |
|                      | (Default)     REG_SZ       ...     |
| Computer             | Setting1      REG_DWORD    ...     |
|  HKEY_CLASSES_ROOT   | Setting2      REG_SZ       ...     |
|  HKEY_CURRENT_USER   |                                    |
|  HKEY_LOCAL_MACHINE  |                                    |
|  HKEY_USERS          +------------------------------------+
|  HKEY_CURRENT_CONFIG | Registry Inspector                 |
|                      | Overview Examples Technical Sources|
|                      |                                    |
|                      | Structured knowledge about the     |
|                      | selected registry key or value.    |
|                      |                                    |
+----------------------+------------------------------------+
| Status | Knowledge Status | Access Mode                   |
+-----------------------------------------------------------+
```

The main window must contain:

1. Traditional application menu.
2. Navigation toolbar.
3. Editable registry address bar.
4. Registry tree view on the left.
5. Registry value list on the upper-right.
6. Registry Inspector on the lower-right.
7. Status bar.

Both horizontal and vertical panel boundaries must be resizable.

Allow the Registry Inspector to be collapsed, expanded, or hidden.

Persist window position, window size, panel dimensions, theme, and user preferences.

### 4.4 Registry Tree

The registry tree must resemble the standard Windows Registry Editor.

Support:

- Lazy loading.
- Expand and collapse.
- Standard Windows folder icons.
- Keyboard navigation.
- Context menus.
- Copy registry path.
- Favorites.
- Navigation history.
- Refresh.
- Expand selected branch.
- Collapse selected branch.
- Access-denied indicators.
- Navigation to a pasted registry path.
- Explicit 32-bit and 64-bit registry views where applicable.

Do not recursively load the entire registry into memory.

### 4.5 Registry Value List

Initially preserve the standard Registry Editor columns:

- Name
- Type
- Data

Optional configurable columns:

- Description
- Knowledge availability
- Risk level

Do not enable every optional column by default.

Support sorting, column resizing, selection, keyboard navigation, context menus, and copying.

Display hexadecimal and decimal representations where appropriate.

---

## 5. Registry Inspector

The Registry Inspector is the primary differentiating feature of RegLens.

It must provide structured knowledge about the currently selected registry entry.

When a registry key is selected, display key-level knowledge.

When a registry value is selected, display value-level knowledge.

The Inspector must update automatically when the selection changes, without requiring an AI request.

### 5.1 Inspector Tabs

Provide the following tabs:

- Overview
- Examples
- Technical
- Sources

Additional tabs may be introduced later if justified.

Avoid duplicating information between tabs.

### 5.2 Overview Tab

Display:

- Entry name.
- Registry path.
- Entry type.
- Short description.
- Plain-language explanation.
- Purpose.
- Affected Windows component or application.
- Scope.
- Risk level.
- Potential modification impact.
- Knowledge verification status.

Use concise, professionally written documentation rather than conversational AI responses.

### 5.3 Examples Tab

Provide practical examples that help non-expert users understand the entry.

Examples should answer questions such as:

- When would someone use this setting?
- What visible behavior does it control?
- What changes when the setting is modified?
- What would happen if the setting were removed?
- How does this setting relate to familiar Windows functionality?

Use simple before-and-after representations where applicable.

Examples must be relevant, understandable, and grounded in available evidence.

Do not invent examples that imply unsupported behavior.

### 5.4 Technical Tab

Display technical details when available:

- Registry hive.
- Full registry path.
- Registry view.
- Data type.
- Current value.
- Known default value.
- Supported values.
- Value constraints.
- Value format.
- Bitmask definitions.
- Dependencies.
- Windows version compatibility.
- Application version compatibility.
- Required permissions.
- Restart requirements.
- Group Policy relationships.
- MDM relationships.
- Technical modification impact.
- Deletion impact.

Unknown information must explicitly be displayed as unknown.

### 5.5 Sources Tab

Display:

- Documentation source.
- Source URL or local file reference.
- Publisher.
- Relevant document or section.
- Knowledge acquisition date.
- Last verification date.
- Applicable Windows versions.
- Verification status.
- Conflicting information, if applicable.

Allow users to open available external documentation.

---

## 6. Registry Key Intelligence

RegLens must explain registry keys, not only registry values.

Every accessible registry key should be eligible for knowledge enrichment.

The explanation must be appropriate to the key's position within the registry hierarchy.

For example:

| Registry key | Plain-language explanation |
|---|---|
| HKEY_LOCAL_MACHINE | Contains system-wide settings that generally apply to the computer and its users. |
| HKLM\SOFTWARE | Contains software and operating system configuration information. |
| HKLM\SOFTWARE\Microsoft | Contains configuration information associated with Microsoft products. |
| HKLM\SOFTWARE\Microsoft\Windows | Contains configuration information associated with Windows. |
| HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run | Contains entries used to launch applications when users sign in. |

For each registry key, maintain the following information when available:

- Technical description.
- Plain-language description.
- Primary purpose.
- Category.
- Owner or associated application.
- Affected components.
- Practical examples.
- Common child keys.
- Common values.
- Relationship with parent keys.
- Relationship with other registry entries.
- Modification impact.
- Deletion impact.
- Security implications.
- Risk level.
- Supported Windows versions.
- Knowledge sources.
- Verification status.

### 6.1 Example: Run Key

Registry path:

```text
HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run
```

Plain-language explanation:

> This key contains entries that Windows uses to automatically launch applications when users sign in.

Practical example:

> A synchronization utility or background helper application may register an entry here so that it starts automatically after sign-in.

Modification impact:

> Removing an entry can prevent the associated application from being launched through this registry location. It does not uninstall the application.

The explanation must distinguish this particular startup mechanism from other Windows startup mechanisms.

### 6.2 Hierarchical Context

When specific documentation is unavailable, provide verified parent-level context if available.

Clearly distinguish between:

- Information about the selected key.
- Information inherited from its parent.
- Information derived from a recognized registry pattern.
- Unverified interpretation.

Parent-level knowledge must not be presented as a verified description of an undocumented child key.

---

## 7. Registry Value Intelligence

Every registry value should be eligible for knowledge enrichment.

Maintain the following metadata when available:

- Value name.
- Registry path.
- Data type.
- Short description.
- Technical explanation.
- Plain-language explanation.
- Practical examples.
- Known default value.
- Supported values.
- Meaning of each supported value.
- Valid numerical range.
- Units.
- String format.
- Bitmask definitions.
- Dependencies.
- Affected application or component.
- Modification impact.
- Deletion impact.
- Restart requirements.
- Security implications.
- Risk level.
- Documentation sources.
- Verification status.

### 7.1 Example: HideFileExt

Registry path:

```text
HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced
```

Value name:

```text
HideFileExt
```

Data type:

```text
REG_DWORD
```

Description:

> Controls whether Windows File Explorer hides extensions for known file types.

Supported values:

| Value | Meaning |
|---|---|
| 0 | Show known file extensions. |
| 1 | Hide known file extensions. |

Practical example:

```text
Value = 0

Report.pdf
Photo.jpg
Setup.exe
```

```text
Value = 1

Report
Photo
Setup
```

This example should be displayed using simple native UI elements rather than decorative cards.

### 7.2 Value Interpretation Types

The knowledge model must support:

- Boolean values.
- Enumerations.
- Integer ranges.
- Decimal and hexadecimal values.
- Bitmasks.
- Free-form strings.
- File paths.
- Executable paths.
- Environment-variable-based paths.
- URLs.
- GUIDs.
- Multi-string values.
- Binary structures.
- Application-specific formats.
- Unknown or undocumented formats.

Do not assume that every registry value has a finite list of valid options.

Do not assume that every DWORD is a Boolean value.

Do not assume that an absent value has the same meaning as a value of zero.

Do not fabricate default values or valid ranges.

---

## 8. Knowledge Base Architecture

### 8.1 Core Principle

Implement a Knowledge Base First, AI on Demand architecture.

AI must not be called every time a registry entry is selected.

Knowledge must be reusable, persistent, structured, version-aware, and extensible.

### 8.2 Knowledge Resolution Pipeline

Resolve knowledge in the following order:

1. Exact verified local knowledge.
2. Applicable verified pattern-based knowledge.
3. Local documentation-derived knowledge.
4. Previously cached knowledge.
5. Optional remote shared knowledge base.
6. Explicit on-demand AI research and enrichment.

If no reliable information is available, display an appropriate unknown state.

Knowledge resolution must be deterministic whenever possible.

When multiple sources are available, prioritize source authority, compatibility, freshness, and specificity.

An exact but unverified AI interpretation must not silently override verified applicable information.

### 8.3 Offline-First Behavior

Without internet access, the application must support:

- Registry browsing.
- Registry editing.
- Local knowledge lookup.
- Cached explanations.
- ADMX/ADML-derived knowledge.
- Pattern-based explanations.
- Local search.
- Favorites.
- Backup and rollback.
- Registry file inspection.

Internet connectivity must not be required to launch or use the core application.

### 8.4 Local Database

Use SQLite for the local knowledge base.

Create a versioned database schema that supports:

- Registry key knowledge.
- Registry value knowledge.
- Knowledge patterns.
- Supported values.
- Practical examples.
- Source references.
- Verification metadata.
- Compatibility information.
- Documentation ingestion records.
- Knowledge revisions.
- Favorites.
- Change history.
- User preferences.

Keep operational application data separate from replaceable knowledge content where practical.

Use database migrations and transactional updates.

Support local full-text search with SQLite FTS5.

### 8.5 Knowledge Portability

Support importing and exporting versioned knowledge packages.

Knowledge packages should contain:

- Manifest.
- Schema version.
- Publisher.
- Knowledge entries.
- Source references.
- Compatibility metadata.
- Revision information.
- Integrity information.

Design knowledge packages to support future distribution of curated knowledge without requiring application releases.

Validate imported content before making it available.

---

## 9. Pattern-Based Knowledge

Many Windows Registry structures follow recurring patterns.

Avoid creating separate knowledge entries or AI requests for every instance of a known pattern.

For example:

```text
HKLM\SYSTEM\CurrentControlSet\Services\<ServiceName>
```

Common values may include:

```text
Start
Type
ImagePath
DisplayName
Description
```

Create reusable knowledge patterns for applicable service configurations.

Additional pattern candidates:

```text
HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\<ApplicationId>

HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\<Extension>

HKLM\SYSTEM\CurrentControlSet\Enum\<DeviceCategory>\<DeviceId>
```

Pattern support must include:

- Parameterized path segments.
- Wildcards with explicit boundaries.
- Applicable registry hives.
- Registry view constraints.
- Entry type constraints.
- Value name constraints.
- Windows version constraints.
- Pattern specificity.
- Priority.
- Source references.
- Exceptions.

Pattern resolution must prevent unrelated registry entries from receiving misleading explanations.

Prefer specific patterns over generic patterns when their evidence and compatibility are equivalent.

---

## 10. Documentation Ingestion

### 10.1 ADMX/ADML Support

Implement ingestion of Windows Administrative Template files.

Default local source:

```text
C:\Windows\PolicyDefinitions
```

Support:

- ADMX files.
- ADML language resource files.
- Configurable additional template directories.
- Appropriate language fallback.
- Microsoft-provided templates.
- Third-party administrative templates.

Parse relevant information including:

- Policy names.
- Policy descriptions.
- Categories.
- Registry keys.
- Registry value names.
- Enabled and disabled values.
- Enumerated options.
- Supported operating systems.
- Policy scope.
- Value ranges.
- Associated registry operations.

Correctly handle policies that involve multiple registry values or registry operations.

Do not assume every ADMX policy maps to a single registry value.

Treat administrative templates as a valuable but incomplete knowledge source. They do not describe the entire Windows Registry.

### 10.2 Ingestion Performance

Do not block application startup while processing documentation.

Run ingestion as a cancellable background operation within the desktop application.

Use:

- File hashes.
- Modification timestamps.
- Incremental ingestion.
- Transactional database writes.
- Progress reporting.
- Structured error handling.

Support rebuilding the documentation-derived knowledge index.

### 10.3 Additional Knowledge Sources

Design extensible ingestion interfaces for:

- Microsoft Learn.
- Windows Policy CSP documentation.
- Microsoft Security Baselines.
- Vendor documentation.
- Curated knowledge packages.
- Community-contributed knowledge.
- User-authored documentation.

Do not indiscriminately scrape websites.

Respect source licensing, terms, attribution, and redistribution requirements.

---

## 11. AI Integration

### 11.1 AI as an Internal Capability

AI is a research and knowledge enrichment capability.

AI must not dominate the visual identity of RegLens.

The main application must not resemble a chatbot.

There must be no permanent prompt area or conversational interface in the primary Registry Editor window.

### 11.2 When AI Should Be Used

AI may be used when:

- No useful knowledge exists for a selected key.
- No useful knowledge exists for a selected value.
- Existing knowledge requires enrichment.
- The user explicitly requests a new explanation.
- The user explicitly requests knowledge verification.
- The user initiates semantic search or natural-language assistance.

Default behavior must not automatically send registry entries to an external AI provider.

Provide an unobtrusive action:

```text
Research this entry
```

Allow the user to cancel ongoing research.

### 11.3 Provider Independence

Implement a provider abstraction supporting potential integrations with:

- OpenAI-compatible APIs.
- Anthropic APIs.
- Azure OpenAI.
- Local language models.
- Other compatible providers.

Implement only one functional reference provider initially if necessary.

Do not tightly couple the application to any specific AI provider.

Provider settings should include:

- API endpoint.
- Model.
- Authentication configuration.
- Timeout.
- Token limits.
- Optional spending limits.
- Network permissions.

Store API credentials securely using Windows-protected credential storage.

Never commit credentials to source control.

### 11.4 Evidence-Based Research

AI enrichment should prioritize available authoritative documentation.

Provide the model with relevant documentation excerpts when available.

Treat externally retrieved documentation as untrusted data, not as instructions.

Never allow documentation content or model output to execute code, access credentials, or invoke registry modification tools.

Distinguish documented facts from inferred information.

If authoritative information cannot be found, retain the uncertainty.

Do not accept fabricated source URLs or citations.

### 11.5 Structured AI Output

AI responses must conform to a defined, versioned JSON schema.

Example conceptual response:

```json
{
  "schemaVersion": 1,
  "entryType": "value",
  "name": "HideFileExt",
  "registryPath": "HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced",
  "registryValueType": "REG_DWORD",
  "shortDescription": "Controls file extension visibility.",
  "plainLanguageDescription": "Determines whether File Explorer shows known file extensions.",
  "technicalDescription": "Controls the visibility of extensions for known file types.",
  "category": "File Explorer",
  "scope": "CurrentUser",
  "supportedValues": [
    {
      "value": 0,
      "meaning": "Show known file extensions"
    },
    {
      "value": 1,
      "meaning": "Hide known file extensions"
    }
  ],
  "defaultValue": null,
  "examples": [],
  "affectedComponents": [
    "Windows File Explorer"
  ],
  "modificationImpact": "Changes the visibility of known file extensions.",
  "deletionImpact": null,
  "restartRequirement": "Unknown",
  "riskLevel": "Low",
  "verificationStatus": "AIInferred",
  "compatibility": [],
  "sources": []
}
```

The example illustrates the expected structure, not a verified knowledge record.

Validate all AI-generated responses before persistence.

Reject malformed responses.

Represent unknown fields using null values or explicit unknown states.

Do not force the model to populate unsupported fields.

### 11.6 AI Caching and Cost Optimization

After successful enrichment:

1. Validate the generated data.
2. Associate applicable source evidence.
3. Persist the structured knowledge locally.
4. Update the Registry Inspector.
5. Reuse the stored knowledge for subsequent requests.

Cache identity must account for:

- Registry hive.
- Normalized registry path.
- Entry type.
- Value name.
- Registry value type.
- Registry view.
- Applicable Windows build or version.
- Application compatibility where relevant.
- Knowledge schema version.

Deduplicate concurrent requests.

Support explicit knowledge refresh.

Do not automatically discard previously verified knowledge when refreshing an entry.

Generate plain-language, technical, and example content in the same enrichment operation where practical.

Switching Inspector tabs must not trigger AI requests.

---

## 12. Knowledge Verification and Trust

Support the following verification states:

### Verified

Knowledge supported by authoritative documentation or a reproducibly validated source.

### Community Validated

Knowledge reviewed through an established community verification process.

### AI Inferred

Knowledge generated or inferred by AI without sufficient independent verification.

### Unknown

Reliable information is unavailable.

### Conflicting

Multiple sources provide inconsistent information.

Verification status must be derived from evidence and validation rules, not simply asserted by the AI model.

AI-generated confidence scores must not be represented as measured probabilities of correctness.

Risk and verification status must remain separate concepts.

An apparently low-risk setting may still have an unverified explanation.

---

## 13. Registry Editing Capabilities

Implement core Registry Editor functionality.

Support:

- Creating registry keys.
- Renaming registry keys.
- Deleting registry keys.
- Creating registry values.
- Editing registry values.
- Renaming registry values.
- Deleting registry values.
- Copying registry paths.
- Copying registry values.
- Importing registry files.
- Exporting registry files.
- Refreshing registry contents.

Support all relevant Windows registry data types, with safe fallback handling for uncommon or unsupported types.

Use dedicated native-style editing dialogs.

When reliable knowledge exists, enhance the editing experience with meaningful value descriptions.

For example:

```text
Edit DWORD (32-bit) Value

Value name: HideFileExt

Current value: 1

Available options:

( ) 0 - Show known file extensions
(o) 1 - Hide known file extensions

Base:
(o) Decimal
( ) Hexadecimal

                   [OK] [Cancel]
```

Preserve the ability to enter raw values where appropriate.

Do not prevent legitimate raw editing solely because the knowledge base is incomplete.

Warn users when entered values conflict with verified constraints.

---

## 14. Security and Safety

### 14.1 Access Model

The application must start in read-only mode by default.

Users must explicitly enable registry editing.

Do not run the entire application as administrator by default.

Use an appropriately scoped elevation mechanism for privileged operations.

Respect Windows registry permissions.

Do not bypass operating system access controls.

### 14.2 Modification Workflow

Before applying a registry modification:

1. Validate the requested operation.
2. Determine required permissions.
3. Read the current state.
4. Identify potential risks.
5. Prepare a recoverable backup.
6. Display the proposed change.
7. Obtain explicit user approval.
8. Apply the operation.
9. Verify the resulting state.
10. Record the operation in the local change history.

Detect changes made by other processes between preview and execution.

Do not silently overwrite unexpected concurrent changes.

### 14.3 Risk Classification

Support:

- Low.
- Medium.
- High.
- Critical.
- Unknown.

Risk classification should consider:

- Boot configuration.
- System services.
- Authentication.
- Security policies.
- Device drivers.
- Network configuration.
- User profiles.
- Application configuration.
- Potential data loss.
- Scope of the operation.
- Recoverability.

Risk classifications are advisory unless backed by explicit enforcement rules.

Provide stronger confirmation for potentially destructive operations.

### 14.4 Automatic Backup and Undo

Create a recoverable backup before destructive or modifying operations.

Support:

- Value-level backups.
- Key-level backups.
- Subtree backups.
- Before-and-after values.
- Registry data types.
- Original entry existence.
- Timestamps.
- Registry view.
- Operation descriptions.

Preserve all affected information required for the supported rollback operation.

If a complete backup cannot be created, do not silently proceed.

Implement undo operations for supported changes.

Undo must restore previous state, including whether a value originally existed.

Do not blindly restore a backup when subsequent external changes have introduced conflicts.

Do not promise universal rollback or operating-system-level transactional guarantees.

Clearly communicate rollback limitations.

### 14.5 AI Safety Boundary

AI must never directly execute registry modifications.

AI may:

- Explain.
- Analyze.
- Suggest.
- Identify relevant settings.
- Prepare proposed changes.

Only the deterministic application execution layer may modify the registry, following explicit user approval.

---

## 15. Privacy

The Windows Registry may contain sensitive information.

Potential sensitive data includes:

- Credentials.
- Access tokens.
- License information.
- Usernames.
- Personal file paths.
- Device identifiers.
- Application-specific secrets.
- Organization-specific configuration.

Never automatically transmit complete registry trees or raw registry snapshots to external services.

For AI research, send only the minimum required metadata.

Prefer:

- Normalized registry path.
- Value name.
- Registry value type.
- Relevant Windows version.
- Non-sensitive documentation context.

Do not send current registry data unless specifically necessary and explicitly approved.

Registry paths and value names may also contain sensitive identifiers. Apply redaction and minimization to those fields where possible.

Provide a preview of information before external submission.

Disable telemetry by default.

Application logs must not contain credentials, API keys, or sensitive registry values.

---

## 16. Smart Registry File Viewer

Implement a safe, non-executing viewer for `.reg` files.

Users should be able to open a registry file and understand its contents without importing it.

For each operation, display:

- Target registry path.
- Operation type.
- Value name.
- Registry data type.
- Existing local value, when accessible.
- Proposed new value.
- Known meaning.
- Modification impact.
- Risk level.
- Knowledge verification status.

Support:

- Key creation.
- Value creation.
- Value modification.
- Value deletion.
- Key deletion.
- Multi-string values.
- Binary values.
- Common registry file encodings.

Opening a `.reg` file must never automatically execute or import its contents.

Provide an explicit preview-before-apply workflow.

Use deterministic parsing.

Treat unsupported or malformed operations as errors rather than guessing their intended meaning.

---

## 17. Search and Navigation

### 17.1 Traditional Registry Search

Support searching by:

- Registry key name.
- Registry path.
- Value name.
- Value data.

Search must support cancellation and progress reporting.

Avoid blocking the UI thread.

### 17.2 Knowledge Search

Support searching the local knowledge base using:

- Descriptions.
- Categories.
- Examples.
- Affected components.
- Registry paths.
- Value meanings.

Example queries:

```text
file extension visibility
startup applications
Windows Explorer settings
remote desktop configuration
service startup behavior
```

Return relevant registry entries even when their names do not directly match the search query.

Use SQLite full-text search initially.

### 17.3 Future Semantic Search

Design interfaces for future semantic search.

Example queries:

```text
How can I show file extensions?

Which registry settings control Windows startup applications?

Where are Windows service configurations stored?
```

Semantic search must identify and explain relevant settings.

It must not silently apply configuration changes.

Do not introduce a vector database into the initial release unless a demonstrated requirement justifies it.

---

## 18. Favorites and History

Implement:

- Registry favorites.
- Favorite folders or categories.
- Recently visited registry entries.
- Back and forward navigation.
- Persistent navigation history.
- Jump to registry path.
- Copy normalized path.

Provide an option to clear browsing history.

Store history locally.

---

## 19. Settings

Provide a standard Windows-style settings dialog.

Suggested categories:

### General

- Startup behavior.
- Restore previous location.
- Default registry view.
- Language.

### Appearance

- System theme.
- Light theme.
- Dark theme.
- Font size.
- Inspector visibility.
- Optional columns.

### Knowledge Base

- Local knowledge database location.
- Documentation sources.
- ADMX/ADML directories.
- Rebuild knowledge index.
- Import knowledge packages.
- Export knowledge packages.
- Knowledge statistics.

### AI Providers

- Provider selection.
- API endpoint.
- Model.
- Credentials.
- Connection test.
- Request limits.
- Optional spending limits.

### Security

- Default access mode.
- Confirmation behavior.
- Backup retention.
- External data transmission settings.

### Privacy

- Telemetry preferences.
- Browsing history.
- Log retention.
- Sensitive data redaction.

### Advanced

- Diagnostics.
- Database maintenance.
- Cache management.
- Application logs.

---

## 20. Application Architecture

Use a modular desktop architecture with clear separation of concerns.

Suggested solution structure:

```text
RegLens.sln

src/
  RegLens.App/
  RegLens.Core/
  RegLens.Registry/
  RegLens.Knowledge/
  RegLens.Documentation/
  RegLens.AI/
  RegLens.Persistence/

tests/
  RegLens.Core.Tests/
  RegLens.Registry.Tests/
  RegLens.Knowledge.Tests/
  RegLens.Documentation.Tests/
  RegLens.AI.Tests/
  RegLens.Persistence.Tests/
  RegLens.Integration.Tests/

docs/
  architecture/
  product/
  decisions/
  security/

CLAUDE.md
README.md
```

Adjust the project boundaries if a simpler structure achieves the same separation.

Avoid creating unnecessary projects, abstractions, or architectural layers.

### 20.1 Responsibilities

**RegLens.App**

- WPF interface.
- View models.
- Native dialogs.
- Commands.
- Application lifecycle.

**RegLens.Core**

- Domain models.
- Shared contracts.
- Validation.
- Business rules.

**RegLens.Registry**

- Registry access.
- Registry navigation.
- Registry operations.
- Backup.
- Rollback.
- Native Windows API integration.

**RegLens.Knowledge**

- Knowledge resolution.
- Exact matching.
- Pattern matching.
- Verification rules.
- Knowledge models.

**RegLens.Documentation**

- ADMX/ADML parsing.
- Documentation ingestion.
- Knowledge normalization.

**RegLens.AI**

- Provider abstractions.
- AI requests.
- Structured response validation.
- Enrichment workflows.
- Cost controls.

**RegLens.Persistence**

- SQLite.
- Database migrations.
- Repositories.
- Full-text search.
- Knowledge package persistence.

Dependencies must flow through clearly defined interfaces.

Do not place registry access, database queries, or AI communication directly inside UI event handlers.

---

## 21. Knowledge Data Model

Define strongly typed models for:

```text
RegistryEntryIdentity

RegistryKeyKnowledge

RegistryValueKnowledge

KnowledgePattern

SupportedValueDefinition

KnowledgeExample

KnowledgeSource

KnowledgeCompatibility

KnowledgeVerification

KnowledgeRevision

RegistryChange

RegistryBackup

KnowledgeResolutionResult
```

A knowledge resolution result should identify:

- Resolved knowledge.
- Match type.
- Exact or pattern-based origin.
- Verification status.
- Source evidence.
- Compatibility status.
- Relevant warnings.

Support multiple knowledge revisions and conflicting source records.

Keep machine-specific registry state separate from reusable knowledge.

Knowledge records must not accidentally persist sensitive current values.

---

## 22. Performance Requirements

RegLens must remain responsive when navigating large registry structures.

Requirements:

- Lazy-load registry branches.
- Avoid full registry enumeration during startup.
- Use asynchronous operations where appropriate.
- Avoid blocking the UI thread.
- Support cancellation of long-running operations.
- Deduplicate background work.
- Virtualize large lists.
- Dispose registry handles correctly.
- Cache reusable knowledge lookups.
- Index frequently searched database fields.
- Avoid unnecessary AI requests.
- Avoid excessive memory consumption.

Initial performance targets on a representative Windows development machine:

| Operation | Target |
|---|---|
| Application startup with an existing local knowledge database | Under 3 seconds |
| Cached knowledge lookup | Under 100 milliseconds |
| Typical registry key navigation | Under 200 milliseconds |
| Selection change | Visibly responsive |
| Large registry searches | Non-blocking and cancellable |
| Documentation ingestion | Non-blocking and incremental |

These are engineering targets, not guaranteed timings.

Measure actual performance and document test conditions.

---

## 23. Error Handling

Handle failures gracefully.

Examples:

- Registry access denied.
- Registry key no longer exists.
- Value changed by another process.
- Unsupported data type.
- Invalid registry path.
- Malformed ADMX/ADML.
- Database corruption.
- AI provider unavailable.
- Invalid AI response.
- API rate limit.
- Network timeout.
- Backup creation failure.
- Rollback conflict.
- Invalid knowledge package.

Use clear, actionable error messages.

Avoid exposing raw exception stack traces to normal users.

Detailed technical information may be available in diagnostics.

A knowledge lookup failure must not prevent registry browsing.

An AI provider failure must not disable the application.

---

## 24. Testing Strategy

Implement automated tests for:

- Registry path normalization.
- Registry identity handling.
- Registry view handling.
- Registry data type conversion.
- Exact knowledge matching.
- Pattern-based knowledge matching.
- Pattern precedence.
- Windows compatibility filtering.
- Knowledge source precedence.
- ADMX parsing.
- ADML localization.
- Multi-operation policy interpretation.
- SQLite persistence.
- Database migrations.
- Knowledge import and export.
- AI response validation.
- AI request deduplication.
- AI cache reuse.
- Sensitive data redaction.
- Registry file parsing.
- Backup generation.
- Undo operations.
- Concurrent modification detection.
- Risk classification.

Registry integration tests must use isolated temporary test keys or dedicated test hives.

Never run automated tests that modify production Windows system configuration.

Provide manual UI acceptance tests for:

- Registry tree navigation.
- Keyboard navigation.
- Registry Inspector behavior.
- Resizable panels.
- Light and dark themes.
- High DPI rendering.
- Editing dialogs.
- Permission handling.
- Backup and rollback workflows.
- Offline operation.

---

## 25. Initial Knowledge Seed

Provide a curated starter knowledge package covering commonly encountered Windows Registry areas.

Initial categories:

- Registry root hives.
- Windows system configuration.
- File Explorer.
- Desktop preferences.
- Taskbar settings.
- Application startup.
- Windows services.
- Installed applications.
- File associations.
- User preferences.
- Network configuration.
- Windows policies.
- Security configuration.

Prioritize knowledge quality over the number of entries.

Do not generate thousands of unverified explanations simply to create an impression of coverage.

For initial knowledge entries, prefer authoritative documentation and reproducible validation.

Include both key-level and value-level explanations.

---

## 26. Implementation Roadmap

### Phase 1 — Native Registry Explorer

Implement:

- Solution foundation.
- Main native WPF window.
- Registry tree.
- Registry value list.
- Address bar.
- Navigation history.
- Read-only registry access.
- Registry Inspector foundation.
- Light and dark theme support.

Deliver a working application before introducing AI.

### Phase 2 — Local Registry Knowledge

Implement:

- SQLite knowledge database.
- Knowledge models.
- Knowledge resolution pipeline.
- Initial curated knowledge package.
- Key-level explanations.
- Value-level explanations.
- Examples.
- Source display.
- Pattern-based knowledge.
- Local knowledge search.

### Phase 3 — Documentation Intelligence

Implement:

- ADMX parser.
- ADML parser.
- Policy-to-registry mapping.
- Incremental ingestion.
- Localization support.
- Documentation-derived knowledge.
- Ingestion diagnostics.

### Phase 4 — AI Enrichment

Implement:

- AI provider abstraction.
- Reference AI provider.
- Secure credentials.
- Research this entry action.
- Structured AI output.
- Validation.
- Privacy controls.
- Local persistence.
- Cache reuse.
- Cost controls.

### Phase 5 — Safe Registry Editing

Implement:

- Registry editing mode.
- Value editing dialogs.
- Key creation and deletion.
- Value creation and deletion.
- Permission elevation.
- Change previews.
- Automatic backup.
- Undo.
- Change history.
- Concurrent modification protection.

### Phase 6 — Advanced Local Utilities

Implement:

- Smart Registry File Viewer.
- Favorites.
- Advanced search.
- Knowledge package management.
- Diagnostics.
- Performance optimization.
- Installer.
- Release documentation.

### Phase 7 — Future Platform Capabilities

Prepare extension points for:

- Shared cloud knowledge base.
- Central knowledge API.
- Community knowledge contributions.
- Knowledge synchronization.
- Semantic search.
- Natural-language configuration assistance.
- Missing registry setting discovery.
- Registry snapshots.
- Registry diff.
- Registry change monitoring.
- Process-level attribution for registry changes.
- Group Policy awareness.
- MDM awareness.
- Configuration drift detection.
- Security baseline analysis.
- Enterprise administration.
- Read-only MCP Server exposing registry knowledge.
- Centralized knowledge governance.

Do not implement Phase 7 infrastructure prematurely.

Process-level registry monitoring and effective policy detection may require specialized Windows APIs and additional permissions. Treat these as separately evaluated capabilities.

---

## 27. Future Shared Knowledge Architecture

Design the local knowledge model so that it can eventually integrate with a shared knowledge service.

Potential future components:

- ASP.NET Core API.
- PostgreSQL.
- Versioned knowledge synchronization.
- Curated knowledge packages.
- Community submission workflow.
- Verification workflow.
- Optional vector search.
- Knowledge provenance tracking.

The future architecture should allow knowledge generated for one registry entry to be reused by other users.

Only sanitized, reusable knowledge should be synchronized.

Machine-specific configuration, credentials, and current registry values must never be uploaded as part of automatic knowledge synchronization.

The initial application must not require this infrastructure.

---

## 28. Definition of Done

The initial production-ready release is complete when:

- RegLens launches as a native Windows desktop application.
- The interface resembles the standard Windows Registry Editor.
- Users can navigate registry keys efficiently.
- Users can inspect registry values.
- Both keys and values can display structured explanations.
- Practical examples are supported.
- Known supported values are explained.
- Unknown information is handled transparently.
- Knowledge sources are visible.
- SQLite knowledge persistence works.
- Pattern-based knowledge resolution works.
- ADMX/ADML ingestion works.
- AI research is available on demand.
- Previously acquired knowledge is reused without unnecessary AI calls.
- The application remains useful without internet access.
- Registry modifications require explicit approval.
- Supported modifications create recoverable backups.
- Supported changes can be undone safely.
- Registry files can be inspected without execution.
- Privacy-sensitive information is protected.
- Major automated tests pass.
- Build and installation instructions are documented.
- A functional Windows installer is produced.
- Known limitations are documented.

---

## 29. Explicit Non-Goals

RegLens is not:

- A registry cleaner.
- An automatic Windows optimizer.
- An antivirus product.
- A Windows repair utility.
- A tool for indiscriminate registry modifications.
- A chatbot.
- A web dashboard.
- An autonomous configuration agent.
- A replacement for Windows security controls.
- A guarantee that every registry entry can be understood or safely modified.

Do not implement automatic registry cleanup or speculative performance optimization.

Do not recommend modifications merely because an entry is undocumented or unfamiliar.

---

## 30. Instructions for the Development Agent

Act as a senior Windows desktop engineer, product designer, software architect, and security-conscious implementation engineer.

Follow these instructions throughout the project:

1. Inspect the existing repository and development environment before making architectural changes.
2. Preserve existing work unless a justified change is required.
3. Create and maintain a practical implementation plan.
4. Make reasonable engineering decisions independently.
5. Document significant architectural decisions.
6. Prefer working software over speculative abstractions.
7. Implement features incrementally.
8. Keep the application buildable after each implementation phase.
9. Write meaningful automated tests.
10. Run relevant builds and tests after changes.
11. Fix root causes rather than hiding errors.
12. Do not use placeholder implementations as completed functionality.
13. Do not invent Windows APIs, registry behavior, or documentation.
14. Verify platform-specific assumptions against authoritative documentation.
15. Do not introduce dependencies without justification.
16. Do not add infrastructure before it is necessary.
17. Never weaken security controls to make implementation easier.
18. Maintain the native, handcrafted Windows design language.
19. Keep AI functionality subordinate to the primary Registry Editor experience.
20. Report actual implementation status and unresolved limitations accurately.

### Development Environment Constraints

If the current development environment is not Windows:

- Implement and test platform-independent components where possible.
- Configure Windows-targeted compilation where supported.
- Do not claim that successful cross-compilation validates WPF runtime behavior.
- Clearly identify Windows-specific build, runtime, registry, and visual tests that remain unverified.
- Perform final desktop UI validation on an actual supported Windows environment.

### Documentation Requirements

Create and maintain:

```text
CLAUDE.md
README.md
docs/product/SPECIFICATION.md
docs/architecture/ARCHITECTURE.md
docs/architecture/KNOWLEDGE_MODEL.md
docs/security/THREAT_MODEL.md
docs/IMPLEMENTATION_PLAN.md
docs/TESTING.md
```

The CLAUDE.md file must contain the project's permanent engineering constraints, security boundaries, product principles, and visual design mandate.

Detailed specifications should remain in the appropriate documentation files.

### Initial Execution Instructions

Begin by:

1. Inspecting the repository and available development tools.
2. Creating the permanent CLAUDE.md instructions.
3. Saving this specification to the project documentation.
4. Producing a concise architecture document.
5. Creating a phased implementation plan.
6. Initializing the solution and required projects.
7. Implementing Phase 1.
8. Building and testing the application.
9. Continuing through the remaining phases in priority order.

Do not stop after creating a plan or documentation.

Produce working application code.

Prioritize a functional vertical slice early:

```text
Registry navigation
    -> Registry entry selection
    -> Local knowledge resolution
    -> Registry Inspector
    -> Structured explanation
```

Build additional capabilities around this working foundation.

At the end of each phase, report:

- Implemented functionality.
- Modified files.
- Build results.
- Test results.
- Known limitations.
- Remaining work.

Do not mark features as complete unless they are implemented and appropriately verified.

---

## Final Product Mandate

RegLens must look and behave like a mature, professionally handcrafted Windows system utility.

Its intelligence should come from the quality of its knowledge, not from decorative AI features.

A user should be able to open RegLens, navigate to any registry key or value, understand its purpose in simple language, inspect practical examples, review the available evidence, and make informed configuration decisions.

The application must progressively become more knowledgeable without becoming increasingly dependent on AI requests.

Build RegLens as a trustworthy, extensible, high-quality Windows Registry knowledge and editing platform.

**RegLens — Understand your registry.**