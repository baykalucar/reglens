using RegLens.App.Infrastructure;
using RegLens.App.Resources;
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
    public override string ToString() => $"{Value}: {Meaning}{(IsCurrent ? Strings.CurrentMarker : string.Empty)}";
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
    private static string NotDocumented => Strings.NotDocumented;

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
        DisplayName = Strings.Computer,
        KindText = Strings.LocalRegistry,
        MatchText = Strings.SelectAKeyToSeeWhat_dc62,
    };

    public static InspectorViewModel ForKey(RegistryPath path, RegistryViewKind view, KnowledgeResolutionResult result, RegistryKeyInfo? info)
    {
        var record = result.Record as RegistryKeyKnowledge;
        var technical = new List<FactRow>
        {
            new(Strings.FullPath, path.FullPath),
            new(Strings.ShortPath, path.ShortPath),
            new(Strings.RegistryView2, view.DisplayName()),
        };
        if (info is not null)
        {
            if (info.AccessDenied) technical.Add(new(Strings.Access, Strings.DeniedForTheCurrentUser));
            else
            {
                technical.Add(new(Strings.Subkeys, info.SubKeyCount.ToString(CultureInfo.CurrentCulture)));
                technical.Add(new(Strings.Values, info.ValueCount.ToString(CultureInfo.CurrentCulture)));
            }
            if (info.LastWriteTimeUtc is { } t) technical.Add(new(Strings.LastModified, t.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        }
        AddRecordTechnical(technical, result.Record);

        return Build(result, path.Name, Strings.RegistryKey, path.FullPath, technical) with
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
            new(Strings.Key2, item.KeyPath.FullPath),
            new(Strings.ValueName, item.IsDefault ? Strings.DefaultTheKeySUnnamedValue : item.ValueName),
            new(Strings.Type, data is null ? Strings.NotSet : $"{data.TypeName} ({RegValueTypeInfo.Describe(data.RawType)})"),
            new(Strings.DataSize, data is null ? "—" : $"{data.Data.Length.ToString(CultureInfo.CurrentCulture)} bytes"),
            new(Strings.RegistryView2, item.View.DisplayName()),
        };
        if (data is not null)
        {
            var observed = RegValueTypeInfo.IsStringType(data.RawType) ? ValueFormatDetector.Detect(data.GetString()) : ObservedFormat.None;
            if (observed is not ObservedFormat.None and not ObservedFormat.Empty) technical.Add(new(Strings.ObservedFormat, ValueFormatDetector.Describe(observed)));
        }
        AddRecordTechnical(technical, result.Record);

        string? currentText;
        string? meaning = null;
        var supported = new List<SupportedValueRow>();
        var flags = new List<FlagRow>();
        var valueFacts = new List<FactRow>();

        if (data is null)
        {
            currentText = item.IsUnsetDefault ? RegistryValueFormatter.ValueNotSet : Strings.NotPresent;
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
                    true => Strings.Set,
                    false => Strings.NotSet,
                    null => "—",
                };
                flags.Add(new FlagRow(flag.Mask, flag.Name ?? string.Empty, flag.Meaning, state));
            }
            if (data is not null && ValueInterpretationHelper.UndocumentedBits(record, data) is { } extra && extra != 0)
                valueFacts.Add(new(Strings.UndocumentedBits, string.Format(CultureInfo.CurrentCulture, Strings.N0xAreSetButNotDescribed_9c28Format, extra)));
            if (data is not null && meaning is null && record.SupportedValues.Count > 0)
                meaning = Strings.TheCurrentDataIsNotOne_6c93;

            valueFacts.Add(new(Strings.Interpretation, record.Interpretation.DisplayName()));
            valueFacts.Add(new(Strings.Default, record.DefaultValue ?? Strings.RiskLevelUnknown));
            valueFacts.Add(new(Strings.WhenAbsent, record.AbsentBehavior ?? Strings.UnknownAnAbsentValueIsNot_dabb));
            if (record.MinValue is not null || record.MaxValue is not null)
            {
                var range = $"{record.MinValue?.ToString(CultureInfo.CurrentCulture) ?? "…"} – {record.MaxValue?.ToString(CultureInfo.CurrentCulture) ?? "…"}";
                if (record.Units is not null) range += " " + record.Units;
                valueFacts.Add(new(Strings.DocumentedRange, range));
                if (data is not null && ValueInterpretationHelper.IsWithinRange(record, data) == false)
                    valueFacts.Add(new(Strings.RangeCheck, Strings.TheCurrentDataIsOutsideThe_b224));
            }
            else if (record.Units is not null)
            {
                valueFacts.Add(new(Strings.Units, record.Units));
            }
            if (record.ValueFormat is not null) valueFacts.Add(new(Strings.Format, record.ValueFormat));
            if (record.Constraints is not null) valueFacts.Add(new(Strings.Constraints, record.Constraints));
        }

        var kind = string.Format(CultureInfo.CurrentCulture, Strings.RegistryValueFormat, item.TypeName);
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
            warnings.Add(Strings.KnowledgeSourcesDisagreeAboutThisEntry_ea4b);

        string matchText;
        if (result.Primary is { } primary)
        {
            matchText = primary.MatchType switch
            {
                KnowledgeMatchType.Exact => Strings.ExactMatchForThisEntry,
                KnowledgeMatchType.Alias => Strings.MatchedThroughAnEquivalentPath + (primary.MatchNote is null ? string.Empty : $" ({primary.MatchNote})"),
                KnowledgeMatchType.Pattern => string.Format(CultureInfo.CurrentCulture, Strings.PatternMatchFormat, primary.Record.Target.Path),
                _ => string.Empty,
            };
        }
        else
        {
            matchText = Strings.NoKnowledgeExistsForThisEntry_dcfd;
        }

        string? inheritedHeading = null, inheritedTitle = null, inheritedDescription = null;
        if (result.Primary is null && result.Inherited is { } inherited)
        {
            inheritedHeading = string.Format(CultureInfo.CurrentCulture, Strings.ContextFromParentKeyThisDescribes_3e93Format, inherited.AncestorPath.ShortPath);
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
                if (s.AcquiredOn is { } a) dates.Add(string.Format(CultureInfo.CurrentCulture, Strings.RetrievedOnFormat, a.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
                if (s.VerifiedOn is { } v) dates.Add(string.Format(CultureInfo.CurrentCulture, Strings.VerifiedOnFormat, v.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
                if (s.ApplicableWindowsVersions is not null) dates.Add(Strings.AppliesTo + s.ApplicableWindowsVersions);
                sources.Add(new SourceRow(s.Title, s.Publisher, AuthorityText(s.Authority), s.Url, s.LocalReference, s.Section,
                    dates.Count == 0 ? null : string.Join(" · ", dates)));
            }

            var outcome = VerificationRules.Evaluate(record);
            verification.Add(new(Strings.Status, result.EffectiveStatus.DisplayName()));
            if (outcome.Reason is not null) verification.Add(new(Strings.Basis, outcome.Reason));
            if (record.Verification.LastVerified is { } lv) verification.Add(new(Strings.LastVerified, lv.ToLocalTime().ToString("d", CultureInfo.CurrentCulture)));
            if (record.Verification.Notes is not null) verification.Add(new(Strings.Notes, record.Verification.Notes));
            if (record.Verification.ConflictDetails is not null) verification.Add(new(Strings.Conflict, record.Verification.ConflictDetails));
            verification.Add(new(Strings.Origin, OriginText(record.Origin)));

            recordFacts.Add(new(Strings.KnowledgeID, record.Id));
            if (record.Provenance is not null) recordFacts.Add(new(Strings.Provenance, record.Provenance));
            recordFacts.Add(new(Strings.Revision, record.Revision.ToString(CultureInfo.CurrentCulture)));
            recordFacts.Add(new(Strings.Updated, record.UpdatedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
            recordFacts.Add(new(Strings.Target, record.Target.Path + (record.Target.ValueName is null ? string.Empty : $" : {RegistryValueFormatter.DisplayName(record.Target.ValueName)}")));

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
            StatusText = record is null ? Strings.NoKnowledge : result.EffectiveStatus.DisplayName(),
            RiskKey = (record?.RiskLevel ?? RiskLevel.Unknown).ToString(),
            RiskText = record is null || record.RiskLevel == RiskLevel.Unknown ? Strings.RiskUnknown : string.Format(CultureInfo.CurrentCulture, Strings.RiskLevelFormat, DisplayNames.Risk(record.RiskLevel)),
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
        if (record.Category is not null) facts.Add(new(Strings.Category, record.Category));
        if (record.Owner is not null) facts.Add(new(Strings.Owner, record.Owner));
        if (record.Scope is not null) facts.Add(new(Strings.Scope, record.Scope));
        if (record.AffectedComponents.Count > 0) facts.Add(new(Strings.AffectedComponents, string.Join(", ", record.AffectedComponents)));
        facts.Add(new(Strings.RequiredPermissions, record.Technical.RequiredPermissions ?? NotDocumented));
        facts.Add(new(Strings.TakesEffect, record.Technical.RestartRequirement ?? NotDocumented));
        if (record.Technical.GroupPolicy is not null) facts.Add(new(Strings.GroupPolicy, record.Technical.GroupPolicy));
        if (record.Technical.Mdm is not null) facts.Add(new(Strings.MDMCSP, record.Technical.Mdm));
        if (record.Technical.Dependencies.Count > 0) facts.Add(new(Strings.Dependencies, string.Join(", ", record.Technical.Dependencies)));
        var compat = record.Compatibility;
        var compatText = compat.WindowsVersions
            ?? (compat.MinWindowsBuild is null && compat.MaxWindowsBuild is null ? NotDocumented
                : (Strings.BuildPrefix + $"{compat.MinWindowsBuild?.ToString(CultureInfo.InvariantCulture) ?? "…"} – {compat.MaxWindowsBuild?.ToString(CultureInfo.InvariantCulture) ?? "…"}"));
        facts.Add(new(Strings.WindowsVersions, compatText));
        if (compat.ApplicationVersions is not null) facts.Add(new(Strings.ApplicationVersions, compat.ApplicationVersions));
    }

    public static string AuthorityText(SourceAuthority authority) => authority switch
    {
        SourceAuthority.Official => Strings.OfficialMicrosoftDocumentation,
        SourceAuthority.Vendor => Strings.VendorDocumentation,
        SourceAuthority.Community => Strings.CommunitySource,
        SourceAuthority.User => Strings.UserProvided,
        SourceAuthority.AIGenerated => Strings.AIGenerated,
        _ => Strings.UnknownAuthority,
    };

    public static string OriginText(KnowledgeOrigin origin) => origin switch
    {
        KnowledgeOrigin.Curated => Strings.CuratedRegLensKnowledge,
        KnowledgeOrigin.AdministrativeTemplate => Strings.AdministrativeTemplateADMXADML,
        KnowledgeOrigin.AI => Strings.AIEnrichment,
        KnowledgeOrigin.User => Strings.UserProvided,
        KnowledgeOrigin.Remote => Strings.ImportedKnowledgePackage,
        _ => origin.ToString(),
    };
}
