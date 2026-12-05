using System.Text.Json.Serialization;
using RegLens.Core.Registry;

namespace RegLens.Core.Knowledge;

/// <summary>Describes which registry entries a knowledge record applies to.</summary>
public sealed class KnowledgeTarget
{
    /// <summary>
    /// Full key path (e.g. <c>HKEY_LOCAL_MACHINE\SOFTWARE\...</c>) or, when <see cref="IsPattern"/> is set,
    /// a pattern with parameter segments such as <c>{ServiceName}</c> or <c>{Ext:\.[^\\]+}</c>.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    public bool IsPattern { get; set; }

    /// <summary>Value name for value knowledge. Empty string is the default value. Null for key knowledge.</summary>
    public string? ValueName { get; set; }

    /// <summary>Restricts the record to a registry view. Null applies to all views.</summary>
    public RegistryViewKind? View { get; set; }

    /// <summary>Restricts value records to specific data types (REG_* names). Empty means any type.</summary>
    public List<string> ValueTypes { get; set; } = [];

    /// <summary>Higher priority wins between otherwise equivalent patterns.</summary>
    public int Priority { get; set; }

    /// <summary>Path patterns that must not receive this record even when <see cref="Path"/> matches.</summary>
    public List<string> Exceptions { get; set; } = [];
}

public sealed class SupportedValueDefinition
{
    /// <summary>Value as text, e.g. "0", "0x10" or "Apartment".</summary>
    public string Value { get; set; } = string.Empty;
    public string Meaning { get; set; } = string.Empty;
}

public sealed class BitmaskFlagDefinition
{
    /// <summary>Mask as text, e.g. "0x00000010".</summary>
    public string Mask { get; set; } = string.Empty;
    public string? Name { get; set; }
    public string Meaning { get; set; } = string.Empty;
}

public sealed class KnowledgeExample
{
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>The setting being illustrated, e.g. "Value = 0".</summary>
    public string? Setting { get; set; }
    /// <summary>Plain-text illustration of the visible result.</summary>
    public string? Outcome { get; set; }
}

public sealed class KnowledgeSource
{
    public string Title { get; set; } = string.Empty;
    public string? Publisher { get; set; }
    public string? Url { get; set; }
    public string? LocalReference { get; set; }
    public string? Section { get; set; }
    public SourceAuthority Authority { get; set; }
    public DateTimeOffset? AcquiredOn { get; set; }
    public DateTimeOffset? VerifiedOn { get; set; }
    public string? ApplicableWindowsVersions { get; set; }

    /// <summary>Identity used to deduplicate sources in storage.</summary>
    [JsonIgnore]
    public string Identity => (Url ?? LocalReference ?? Title).Trim().ToUpperInvariant() + "|" + (Section ?? string.Empty).Trim().ToUpperInvariant();
}

public sealed class KnowledgeCompatibility
{
    public int? MinWindowsBuild { get; set; }
    public int? MaxWindowsBuild { get; set; }
    /// <summary>Human-readable compatibility statement, e.g. "Windows 10 and later".</summary>
    public string? WindowsVersions { get; set; }
    public string? ApplicationVersions { get; set; }

    public CompatibilityStatus Evaluate(int? currentBuild)
    {
        if (MinWindowsBuild is null && MaxWindowsBuild is null) return CompatibilityStatus.Unknown;
        if (currentBuild is null) return CompatibilityStatus.Unknown;
        if (MinWindowsBuild is { } min && currentBuild < min) return CompatibilityStatus.Incompatible;
        if (MaxWindowsBuild is { } max && currentBuild > max) return CompatibilityStatus.Incompatible;
        return CompatibilityStatus.Compatible;
    }
}

public sealed class KnowledgeVerification
{
    public VerificationStatus Status { get; set; }
    public DateTimeOffset? LastVerified { get; set; }
    public string? Notes { get; set; }
    /// <summary>Description of conflicting information when <see cref="Status"/> is Conflicting.</summary>
    public string? ConflictDetails { get; set; }
}

/// <summary>Structured technical details. Unknown members stay null and are displayed as unknown.</summary>
public sealed class KnowledgeTechnicalDetails
{
    public string? RequiredPermissions { get; set; }
    public string? RestartRequirement { get; set; }
    public string? GroupPolicy { get; set; }
    public string? Mdm { get; set; }
    public List<string> Dependencies { get; set; } = [];
}

/// <summary>Common knowledge about a registry key or value.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "entryType")]
[JsonDerivedType(typeof(RegistryKeyKnowledge), "key")]
[JsonDerivedType(typeof(RegistryValueKnowledge), "value")]
public abstract class KnowledgeRecord
{
    public string Id { get; set; } = string.Empty;

    [JsonIgnore]
    public abstract KnowledgeEntryKind Kind { get; }

    public KnowledgeTarget Target { get; set; } = new();

    public string? Title { get; set; }
    public string? ShortDescription { get; set; }
    public string? PlainLanguageDescription { get; set; }
    public string? TechnicalDescription { get; set; }
    public string? Purpose { get; set; }
    public string? Category { get; set; }
    /// <summary>Associated application, product or Windows component owner.</summary>
    public string? Owner { get; set; }
    public List<string> AffectedComponents { get; set; } = [];
    /// <summary>Scope, e.g. "Machine", "Current user" or "Per-user (any loaded profile)".</summary>
    public string? Scope { get; set; }
    public RiskLevel RiskLevel { get; set; }
    public string? ModificationImpact { get; set; }
    public string? DeletionImpact { get; set; }
    public string? SecurityImplications { get; set; }
    public List<KnowledgeExample> Examples { get; set; } = [];
    public List<KnowledgeSource> Sources { get; set; } = [];
    public KnowledgeCompatibility Compatibility { get; set; } = new();
    public KnowledgeVerification Verification { get; set; } = new();
    public KnowledgeTechnicalDetails Technical { get; set; } = new();
    public KnowledgeOrigin Origin { get; set; }
    /// <summary>Related registry paths or entries.</summary>
    public List<string> RelatedEntries { get; set; } = [];
    public int Revision { get; set; } = 1;
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedUtc { get; set; } = DateTimeOffset.UtcNow;
    /// <summary>Identifier of the package or ingestion run that produced the record.</summary>
    public string? Provenance { get; set; }
}

public sealed class RegistryKeyKnowledge : KnowledgeRecord
{
    public override KnowledgeEntryKind Kind => KnowledgeEntryKind.Key;
    public List<string> CommonChildKeys { get; set; } = [];
    public List<string> CommonValues { get; set; } = [];
    public string? ParentRelationship { get; set; }
}

public sealed class RegistryValueKnowledge : KnowledgeRecord
{
    public override KnowledgeEntryKind Kind => KnowledgeEntryKind.Value;
    public ValueInterpretation Interpretation { get; set; }
    /// <summary>Known default value. Null means unknown, never "zero".</summary>
    public string? DefaultValue { get; set; }
    /// <summary>Documented meaning when the value is absent. Null means unknown.</summary>
    public string? AbsentBehavior { get; set; }
    public List<SupportedValueDefinition> SupportedValues { get; set; } = [];
    public List<BitmaskFlagDefinition> BitmaskFlags { get; set; } = [];
    public long? MinValue { get; set; }
    public long? MaxValue { get; set; }
    public string? Units { get; set; }
    public string? ValueFormat { get; set; }
    public string? Constraints { get; set; }
}

/// <summary>A stored revision of a knowledge record.</summary>
public sealed record KnowledgeRevision(string EntryId, int Revision, DateTimeOffset ChangedUtc, string ChangeSource, string SnapshotJson);

/// <summary>A candidate considered during resolution.</summary>
public sealed record ResolvedKnowledge(KnowledgeRecord Record, KnowledgeMatchType MatchType, int Specificity, CompatibilityStatus Compatibility, string? MatchNote);

/// <summary>Knowledge inherited from an ancestor key. Never a verified description of the child.</summary>
public sealed record InheritedKnowledge(RegistryPath AncestorPath, KnowledgeRecord Record, KnowledgeMatchType MatchType);

public sealed class KnowledgeResolutionResult
{
    public required RegistryEntryIdentity Identity { get; init; }
    public ResolvedKnowledge? Primary { get; init; }
    public IReadOnlyList<ResolvedKnowledge> Alternatives { get; init; } = [];
    public InheritedKnowledge? Inherited { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public bool IsConflicting { get; init; }

    public KnowledgeRecord? Record => Primary?.Record;
    public KnowledgeMatchType MatchType => Primary?.MatchType ?? KnowledgeMatchType.None;
    public CompatibilityStatus Compatibility => Primary?.Compatibility ?? CompatibilityStatus.Unknown;

    public VerificationStatus EffectiveStatus =>
        IsConflicting ? VerificationStatus.Conflicting : Primary?.Record.Verification.Status ?? VerificationStatus.Unknown;

    public bool HasKnowledge => Primary is not null;

    public static KnowledgeResolutionResult Empty(RegistryEntryIdentity identity) => new() { Identity = identity };
}
