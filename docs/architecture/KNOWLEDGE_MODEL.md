# RegLens knowledge model

Knowledge explains registry keys and values. It is stored in `knowledge.db`, is replaceable, and never contains data
from this computer's registry. Schema version: `KnowledgeSchema.Version = 1` (records) and database schema 2.

## Records

A record is a `RegistryKeyKnowledge` or a `RegistryValueKnowledge` (`RegLens.Core.Knowledge.KnowledgeModels`).

| Group | Fields |
|---|---|
| Identity | `Id` (stable, `[A-Za-z0-9._:-/]`), `Kind`, `Target` (see below), `Revision`, `CreatedUtc`, `UpdatedUtc` |
| Explanation | `Title`, `ShortDescription`, `PlainLanguageDescription`, `TechnicalDescription`, `Purpose`, `Category`, `Owner`, `AffectedComponents`, `Scope` |
| Impact | `RiskLevel` (Unknown, Low, Medium, High, Critical), `ModificationImpact`, `DeletionImpact`, `SecurityImplications`, `Technical` (permissions, restart requirement, Group Policy, MDM, dependencies) |
| Values only | `Interpretation`, `DefaultValue`, `AbsentBehavior`, `SupportedValues`, `BitmaskFlags`, `MinValue`/`MaxValue`, `Units`, `ValueFormat`, `Constraints` |
| Keys only | `CommonChildKeys`, `CommonValues`, `ParentRelationship` |
| Evidence | `Sources` (title, publisher, URL or local reference, section, `Authority`, dates), `Examples`, `Compatibility` (Windows builds or versions), `Verification` (status, notes, conflicts) |
| Provenance | `Origin` (Curated, AdministrativeTemplate, AI, User, Remote) and `Provenance` (for example `package:<id>`, `admx:<file>`, `ai:<provider>`) |

At least one description is required. Unknown facts stay null: a default value, range or example is never filled in
without a source, a DWORD is not assumed to be Boolean, and an absent value is not assumed to be zero.

## Targets and patterns

`KnowledgeTarget` has a `Path`, an optional `ValueName` (`""` is the default value), optional `ValueTypes`, an
optional registry `View`, a `Priority` and `Exceptions`.

When `IsPattern` is set, `Path` is a `KnowledgePattern`:

- literal segments match case-insensitively;
- `{Name}` matches exactly one segment, `{Name:regex}` one segment matching the regex;
- `{Name*}` matches one or more segments (lowers specificity);
- macros: `{ControlSet}`, `{SID}`, `{GUID}`, `{Ext}`.

Value names in pattern records may use `{Name}` / `{Name:regex}` too. During lookup, `KnowledgePathAliases` also
considers documented equivalent locations: WOW64 redirection (`SOFTWARE\WOW6432Node`), user hives loaded under
`HKEY_USERS`, the merged `HKEY_CLASSES_ROOT` view, and `ControlSet00n` versus `CurrentControlSet`.

## Verification

Statuses: **Verified**, **Community Validated**, **AI Inferred**, **Unknown**, **Conflicting**. A status is derived
from evidence by `VerificationRules`, never accepted as claimed:

- AI-origin records are always AI Inferred.
- Verified requires an Official or Vendor source with a URL or local reference; otherwise a claim is lowered to
  Community Validated (with a community source) or Unknown.
- Community Validated requires a community or authoritative source.

Risk and verification are independent: a verified record can describe a high-risk setting, and an AI-inferred
record's risk is never used to relax or raise the risk of a change (only verified knowledge influences change risk).

## Resolution

`KnowledgeResolver` collects exact, alias and pattern candidates for an entry and ranks them:

1. compatible before incompatible (Windows build ranges);
2. trust tier: curated Verified, then template-derived Verified, Community Validated, Conflicting, Unknown,
   AI Inferred;
3. match type (exact, alias, pattern), then pattern specificity and priority;
4. source authority, then most recently updated.

The best candidate is the primary knowledge; others are shown as alternatives. Disagreeing verified candidates mark
the result as conflicting (template records are excluded, because they describe what one policy writes rather than
the full value domain). When nothing matches, the nearest documented ancestor key is returned as clearly labelled
parent context, and the entry itself stays Unknown. AI-inferred knowledge never outranks verified knowledge.

## Sources of knowledge

| Source | Origin | Status | Notes |
|---|---|---|---|
| Built-in seed packages (`RegLens.Knowledge/Seed/*.json`) | Curated | As derived from their sources | Installed once per package version. |
| Administrative templates (`%WINDIR%\PolicyDefinitions` and configured folders) | AdministrativeTemplate | Verified (cites the installed template) | One record per policy, hive and value plus key records; literal semantics only; incremental by file hash. |
| Knowledge packages | As stated in the package | Re-derived on import | Integrity hash required; invalid entries rejected; entries that would replace knowledge from another source are skipped. |
| AI research | AI | AI Inferred | Validated against a versioned schema; links kept only when they appeared in the documentation given to the model; identifying path segments stored as pattern parameters. |

## Knowledge packages

A package is a JSON document with a manifest and an `entries` array:

```json
{
  "manifest": {
    "format": "reglens-knowledge-package",
    "schemaVersion": 1,
    "id": "example.package",
    "name": "Example",
    "version": "1.0.0",
    "publisher": "Example",
    "description": "…",
    "createdUtc": "2026-01-01T00:00:00Z",
    "entryCount": 1,
    "integrity": { "algorithm": "SHA-256", "entriesHash": "<lower-case hex of the canonical entries JSON>" }
  },
  "entries": [ { "…": "knowledge record" } ]
}
```

Import validates every record, re-derives verification, sets `Provenance = package:<id>`, replaces the previous
version of the same package and records the import. Packages are limited to 100 MB.

## AI research answers

The provider must return a JSON object matching `ResearchResponseSchema` version 1 (closed objects, every property
required, unknown values as null). `recognized: false` means the model does not know the entry; nothing is stored.
See [DECISIONS.md](../DECISIONS.md) D22.
