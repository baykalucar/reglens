using System.Globalization;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.App.ViewModels;

public sealed record FactRow(string Label, string Value)
{
    public override string ToString() => $"{Label}: {Value}";
}

public sealed record SupportedValueRow(string Value, string Meaning, bool IsCurrent)
{
    public override string ToString() => $"{Value}: {Meaning}{(IsCurrent ? " (current)" : string.Empty)}";
}

public sealed record FlagRow(string Mask, string Name, string Meaning, string State)
{
    public override string ToString() => $"{Mask} {Name}: {Meaning} ({State})";
}

public sealed record ExampleRow(string Title, string? Description, string? Setting, string? Outcome)
{
    public override string ToString() => Title;
}

public sealed record SourceRow(string Title, string? Publisher, string Authority, string? Url, string? LocalReference, string? Section, string? Dates)
{
    public bool HasUrl => Url is not null;

    public override string ToString() => Title;
}

public sealed record AlternativeRow(string Title, string Status, string Match, string Origin)
{
    public override string ToString() => $"{Title}: {Status}";
}

/// <summary>
/// Read-only presentation of everything known about the selected key or value. Built entirely from local
/// data: the resolver result and the current registry state. Never triggers AI.
/// </summary>
public sealed record InspectorViewModel
{
    private const string NotDocumented = "Not documented";

    private InspectorViewModel()
    {
    }

    // Header
    public string DisplayName { get; private init; } = string.Empty;
    public string KindText { get; private init; } = string.Empty;
    public string FullPath { get; private init; } = string.Empty;
    public bool IsEmpty { get; private init; }

    // Knowledge state
    public bool HasKnowledge { get; private init; }
    public string StatusKey { get; private init; } = "Unknown";
    public string StatusText { get; private init; } = "Unknown";
    public string RiskKey { get; private init; } = "Unknown";
    public string RiskText { get; private init; } = "Unknown";
    public string MatchText { get; private init; } = string.Empty;
    public IReadOnlyList<string> Warnings { get; private init; } = [];

    // Overview
    public string? Title { get; private init; }
    public string? ShortDescription { get; private init; }
    public string? PlainLanguageDescription { get; private init; }
    public string? Purpose { get; private init; }
    public string? ModificationImpact { get; private init; }
    public string? DeletionImpact { get; private init; }
    public string? SecurityImplications { get; private init; }
    public string? TechnicalDescription { get; private init; }

    // Current value
    public bool IsValue { get; private init; }
    public string? CurrentValueText { get; private init; }
    public string? CurrentMeaning { get; private init; }
    public IReadOnlyList<SupportedValueRow> SupportedValues { get; private init; } = [];
    public IReadOnlyList<FlagRow> Flags { get; private init; } = [];
    public IReadOnlyList<FactRow> ValueFacts { get; private init; } = [];

    // Key details
    public IReadOnlyList<string> CommonChildKeys { get; private init; } = [];
    public IReadOnlyList<string> CommonValues { get; private init; } = [];
    public IReadOnlyList<string> RelatedEntries { get; private init; } = [];

    // Inherited context (never presented as knowledge about this entry)
    public string? InheritedHeading { get; private init; }
    public string? InheritedTitle { get; private init; }
    public string? InheritedDescription { get; private init; }

    // Examples tab
    public IReadOnlyList<ExampleRow> Examples { get; private init; } = [];

    // Technical tab
    public IReadOnlyList<FactRow> TechnicalFacts { get; private init; } = [];
    public IReadOnlyList<FactRow> RecordFacts { get; private init; } = [];

    // Sources tab
    public IReadOnlyList<SourceRow> Sources { get; private init; } = [];
    public IReadOnlyList<FactRow> VerificationFacts { get; private init; } = [];
    public IReadOnlyList<AlternativeRow> Alternatives { get; private init; } = [];

    /// <summary>Path used by Copy and by future "Research this entry".</summary>
    public RegistryEntryIdentity? Identity { get; private init; }

    public static InspectorViewModel Empty(string message) => new() { IsEmpty = true, DisplayName = message };

    public static InspectorViewModel ForComputer() => new()
    {
        DisplayName = "Computer",
        KindText = "Local registry",
        MatchText = "Select a key to see what it is, where the information comes from and how trustworthy it is.",
    };

    public static InspectorViewModel ForKey(RegistryPath path, RegistryViewKind view, KnowledgeResolutionResult result, RegistryKeyInfo? info)
    {
        var record = result.Record as RegistryKeyKnowledge;
        var technical = new List<FactRow>
        {
            new("Full path", path.FullPath),
            new("Short path", path.ShortPath),
            new("Registry view", view.DisplayName()),
        };
        if (info is not null)
        {
            if (info.AccessDenied) technical.Add(new("Access", "Denied for the current user"));
            else
            {
                technical.Add(new("Subkeys", info.SubKeyCount.ToString(CultureInfo.CurrentCulture)));
                technical.Add(new("Values", info.ValueCount.ToString(CultureInfo.CurrentCulture)));
            }
            if (info.LastWriteTimeUtc is { } t) technical.Add(new("Last modified", t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        }
        AddRecordTechnical(technical, result.Record);

        return Build(result, path.Name, "Registry key", path.FullPath, technical) with
        {
            CommonChildKeys = record?.CommonChildKeys ?? [],
            CommonValues = record?.CommonValues ?? [],
        };
    }

    public static InspectorViewModel ForValue(RegistryValueItem item, KnowledgeResolutionResult result)
    {
        var record = result.Record as RegistryValueKnowledge;
        var data = item.Data;
        var technical = new List<FactRow>
        {
            new("Key", item.KeyPath.FullPath),
            new("Value name", item.IsDefault ? "(Default) — the key's unnamed value" : item.ValueName),
            new("Type", data is null ? "Not set" : $"{data.TypeName} ({RegValueTypeInfo.Describe(data.RawType)})"),
            new("Data size", data is null ? "—" : $"{data.Data.Length.ToString(CultureInfo.CurrentCulture)} bytes"),
            new("Registry view", item.View.DisplayName()),
        };
        if (data is not null)
        {
            var observed = RegValueTypeInfo.IsStringType(data.RawType) ? ValueFormatDetector.Detect(data.GetString()) : ObservedFormat.None;
            if (observed is not ObservedFormat.None and not ObservedFormat.Empty) technical.Add(new("Observed format", ValueFormatDetector.Describe(observed)));
        }
        AddRecordTechnical(technical, result.Record);

        string? currentText;
        string? meaning = null;
        var supported = new List<SupportedValueRow>();
        var flags = new List<FlagRow>();
        var valueFacts = new List<FactRow>();

        if (data is null)
        {
            currentText = item.IsUnsetDefault ? RegistryValueFormatter.ValueNotSet : "Not present";
        }
        else
        {
            currentText = data.RawType == (uint)RegValueType.Binary || data.KnownType is null
                ? RegistryValueFormatter.FormatHex(data.Data, 64)
                : RegistryValueFormatter.Format(data);
        }

        if (record is not null)
        {
            foreach (var def in record.SupportedValues)
            {
                var isCurrent = data is not null && ValueInterpretationHelper.Matches(def, data);
                supported.Add(new SupportedValueRow(def.Value, def.Meaning, isCurrent));
                if (isCurrent) meaning ??= def.Meaning;
            }
            foreach (var flag in record.BitmaskFlags)
            {
                var state = data is null ? "—" : ValueInterpretationHelper.IsFlagSet(flag, data) switch
                {
                    true => "Set",
                    false => "Not set",
                    null => "—",
                };
                flags.Add(new FlagRow(flag.Mask, flag.Name ?? string.Empty, flag.Meaning, state));
            }
            if (data is not null && ValueInterpretationHelper.UndocumentedBits(record, data) is { } extra && extra != 0)
                valueFacts.Add(new("Undocumented bits", string.Create(CultureInfo.InvariantCulture, $"0x{extra:x} are set but not described by the knowledge record")));
            if (data is not null && meaning is null && record.SupportedValues.Count > 0)
                meaning = "The current data is not one of the documented values.";

            valueFacts.Add(new("Interpretation", record.Interpretation.DisplayName()));
            valueFacts.Add(new("Default", record.DefaultValue ?? "Unknown"));
            valueFacts.Add(new("When absent", record.AbsentBehavior ?? "Unknown — an absent value is not assumed to equal zero"));
            if (record.MinValue is not null || record.MaxValue is not null)
            {
                var range = $"{record.MinValue?.ToString(CultureInfo.CurrentCulture) ?? "…"} – {record.MaxValue?.ToString(CultureInfo.CurrentCulture) ?? "…"}";
                if (record.Units is not null) range += " " + record.Units;
                valueFacts.Add(new("Documented range", range));
                if (data is not null && ValueInterpretationHelper.IsWithinRange(record, data) == false)
                    valueFacts.Add(new("Range check", "The current data is outside the documented range."));
            }
            else if (record.Units is not null)
            {
                valueFacts.Add(new("Units", record.Units));
            }
            if (record.ValueFormat is not null) valueFacts.Add(new("Format", record.ValueFormat));
            if (record.Constraints is not null) valueFacts.Add(new("Constraints", record.Constraints));
        }

        var kind = $"Registry value · {item.TypeName}";
        return Build(result, item.DisplayName, kind, item.KeyPath.FullPath, technical) with
        {
            IsValue = true,
            CurrentValueText = currentText,
            CurrentMeaning = meaning,
            SupportedValues = supported,
            Flags = flags,
            ValueFacts = valueFacts,
        };
    }

    private static InspectorViewModel Build(KnowledgeResolutionResult result, string displayName, string kind, string path, List<FactRow> technical)
    {
        var record = result.Record;
        var warnings = new List<string>(result.Warnings);
        if (result.IsConflicting && record?.Verification.ConflictDetails is null && !warnings.Any(w => w.Contains("disagree", StringComparison.OrdinalIgnoreCase)))
            warnings.Add("Knowledge sources disagree about this entry. Review the Sources tab before relying on it.");

        string matchText;
        if (result.Primary is { } primary)
        {
            matchText = primary.MatchType switch
            {
                KnowledgeMatchType.Exact => "Exact match for this entry",
                KnowledgeMatchType.Alias => "Matched through an equivalent path" + (primary.MatchNote is null ? string.Empty : $" ({primary.MatchNote})"),
                KnowledgeMatchType.Pattern => $"Pattern match: {primary.Record.Target.Path}",
                _ => string.Empty,
            };
        }
        else
        {
            matchText = "No knowledge exists for this entry in the local knowledge base.";
        }

        string? inheritedHeading = null, inheritedTitle = null, inheritedDescription = null;
        if (result.Primary is null && result.Inherited is { } inherited)
        {
            inheritedHeading = $"Context from parent key {inherited.AncestorPath.ShortPath} — this describes the parent, not this entry";
            inheritedTitle = inherited.Record.Title ?? inherited.AncestorPath.Name;
            inheritedDescription = inherited.Record.ShortDescription ?? inherited.Record.PlainLanguageDescription;
        }

        var sources = new List<SourceRow>();
        var verification = new List<FactRow>();
        var alternatives = new List<AlternativeRow>();
        var recordFacts = new List<FactRow>();
        if (record is not null)
        {
            foreach (var s in record.Sources)
            {
                var dates = new List<string>();
                if (s.AcquiredOn is { } a) dates.Add("Retrieved " + a.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
                if (s.VerifiedOn is { } v) dates.Add("Verified " + v.ToLocalTime().ToString("d", CultureInfo.CurrentCulture));
                if (s.ApplicableWindowsVersions is not null) dates.Add("Applies to " + s.ApplicableWindowsVersions);
                sources.Add(new SourceRow(s.Title, s.Publisher, AuthorityText(s.Authority), s.Url, s.LocalReference, s.Section,
                    dates.Count == 0 ? null : string.Join(" · ", dates)));
            }

            var outcome = VerificationRules.Evaluate(record);
            verification.Add(new("Status", result.EffectiveStatus.DisplayName()));
            if (outcome.Reason is not null) verification.Add(new("Basis", outcome.Reason));
            if (record.Verification.LastVerified is { } lv) verification.Add(new("Last verified", lv.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
            if (record.Verification.Notes is not null) verification.Add(new("Notes", record.Verification.Notes));
            if (record.Verification.ConflictDetails is not null) verification.Add(new("Conflict", record.Verification.ConflictDetails));
            verification.Add(new("Origin", OriginText(record.Origin)));

            recordFacts.Add(new("Knowledge ID", record.Id));
            if (record.Provenance is not null) recordFacts.Add(new("Provenance", record.Provenance));
            recordFacts.Add(new("Revision", record.Revision.ToString(CultureInfo.CurrentCulture)));
            recordFacts.Add(new("Updated", record.UpdatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
            recordFacts.Add(new("Target", record.Target.Path + (record.Target.ValueName is null ? string.Empty : $" : {RegistryValueFormatter.DisplayName(record.Target.ValueName)}")));

            foreach (var alt in result.Alternatives)
            {
                alternatives.Add(new AlternativeRow(alt.Record.Title ?? alt.Record.Id, alt.Record.Verification.Status.DisplayName(),
                    alt.MatchType.ToString(), OriginText(alt.Record.Origin)));
            }
        }

        var examples = record?.Examples.Select(e => new ExampleRow(e.Title, e.Description, e.Setting, e.Outcome)).ToList() ?? [];

        return new InspectorViewModel
        {
            DisplayName = displayName,
            KindText = kind,
            FullPath = path,
            Identity = result.Identity,
            HasKnowledge = record is not null,
            StatusKey = record is null ? "None" : result.EffectiveStatus.ToString(),
            StatusText = record is null ? "No knowledge" : result.EffectiveStatus.DisplayName(),
            RiskKey = (record?.RiskLevel ?? RiskLevel.Unknown).ToString(),
            RiskText = record is null || record.RiskLevel == RiskLevel.Unknown ? "Risk unknown" : $"{record.RiskLevel} risk",
            MatchText = matchText,
            Warnings = warnings,
            Title = record?.Title,
            ShortDescription = record?.ShortDescription,
            PlainLanguageDescription = record?.PlainLanguageDescription,
            Purpose = record?.Purpose,
            ModificationImpact = record?.ModificationImpact,
            DeletionImpact = record?.DeletionImpact,
            SecurityImplications = record?.SecurityImplications,
            TechnicalDescription = record?.TechnicalDescription,
            RelatedEntries = record?.RelatedEntries ?? [],
            InheritedHeading = inheritedHeading,
            InheritedTitle = inheritedTitle,
            InheritedDescription = inheritedDescription,
            Examples = examples,
            TechnicalFacts = technical,
            RecordFacts = recordFacts,
            Sources = sources,
            VerificationFacts = verification,
            Alternatives = alternatives,
        };
    }

    private static void AddRecordTechnical(List<FactRow> facts, KnowledgeRecord? record)
    {
        if (record is null) return;
        if (record.Category is not null) facts.Add(new("Category", record.Category));
        if (record.Owner is not null) facts.Add(new("Owner", record.Owner));
        if (record.Scope is not null) facts.Add(new("Scope", record.Scope));
        if (record.AffectedComponents.Count > 0) facts.Add(new("Affected components", string.Join(", ", record.AffectedComponents)));
        facts.Add(new("Required permissions", record.Technical.RequiredPermissions ?? NotDocumented));
        facts.Add(new("Takes effect", record.Technical.RestartRequirement ?? NotDocumented));
        if (record.Technical.GroupPolicy is not null) facts.Add(new("Group Policy", record.Technical.GroupPolicy));
        if (record.Technical.Mdm is not null) facts.Add(new("MDM / CSP", record.Technical.Mdm));
        if (record.Technical.Dependencies.Count > 0) facts.Add(new("Dependencies", string.Join(", ", record.Technical.Dependencies)));
        var compat = record.Compatibility;
        var compatText = compat.WindowsVersions
            ?? (compat.MinWindowsBuild is null && compat.MaxWindowsBuild is null ? NotDocumented
                : $"Build {compat.MinWindowsBuild?.ToString(CultureInfo.InvariantCulture) ?? "…"} – {compat.MaxWindowsBuild?.ToString(CultureInfo.InvariantCulture) ?? "…"}");
        facts.Add(new("Windows versions", compatText));
        if (compat.ApplicationVersions is not null) facts.Add(new("Application versions", compat.ApplicationVersions));
    }

    public static string AuthorityText(SourceAuthority authority) => authority switch
    {
        SourceAuthority.Official => "Official Microsoft documentation",
        SourceAuthority.Vendor => "Vendor documentation",
        SourceAuthority.Community => "Community source",
        SourceAuthority.User => "User provided",
        SourceAuthority.AIGenerated => "AI generated",
        _ => "Unknown authority",
    };

    public static string OriginText(KnowledgeOrigin origin) => origin switch
    {
        KnowledgeOrigin.Curated => "Curated RegLens knowledge",
        KnowledgeOrigin.AdministrativeTemplate => "Administrative template (ADMX/ADML)",
        KnowledgeOrigin.AI => "AI enrichment",
        KnowledgeOrigin.User => "User provided",
        KnowledgeOrigin.Remote => "Imported knowledge package",
        _ => origin.ToString(),
    };
}
