namespace RegLens.Core.Knowledge;

public static class KnowledgeSchema
{
    /// <summary>Version of the knowledge record schema (records, packages and AI output).</summary>
    public const int Version = 1;
}

public enum KnowledgeEntryKind
{
    Key,
    Value,
}

/// <summary>Trust in a knowledge record. Derived from evidence by <c>VerificationRules</c>, never simply asserted.</summary>
public enum VerificationStatus
{
    Unknown = 0,
    AIInferred = 1,
    CommunityValidated = 2,
    Verified = 3,
    Conflicting = 4,
}

/// <summary>Advisory risk of modifying an entry. Independent of verification status.</summary>
public enum RiskLevel
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3,
    Critical = 4,
}

/// <summary>Where a knowledge record came from.</summary>
public enum KnowledgeOrigin
{
    /// <summary>Curated knowledge package (including the built-in seed).</summary>
    Curated = 0,
    /// <summary>Derived from Administrative Template (ADMX/ADML) files.</summary>
    AdministrativeTemplate = 1,
    /// <summary>Produced by on-demand AI research.</summary>
    AI = 2,
    /// <summary>Authored locally by the user.</summary>
    User = 3,
    /// <summary>Received from a remote shared knowledge base.</summary>
    Remote = 4,
}

/// <summary>Authority of a documentation source.</summary>
public enum SourceAuthority
{
    Unknown = 0,
    /// <summary>Operating system vendor documentation or templates (e.g. Microsoft Learn, built-in ADMX).</summary>
    Official = 1,
    /// <summary>Documentation published by the vendor of the associated application.</summary>
    Vendor = 2,
    /// <summary>Community review process.</summary>
    Community = 3,
    /// <summary>User-authored notes.</summary>
    User = 4,
    /// <summary>Produced by an AI model.</summary>
    AIGenerated = 5,
}

/// <summary>How the value data should be interpreted.</summary>
public enum ValueInterpretation
{
    Unknown = 0,
    Boolean,
    Enumeration,
    IntegerRange,
    Bitmask,
    FreeFormString,
    FilePath,
    ExecutablePath,
    EnvironmentPath,
    Url,
    Guid,
    MultiString,
    BinaryStructure,
    ApplicationSpecific,
    Number,
}

public enum KnowledgeMatchType
{
    None = 0,
    /// <summary>Knowledge recorded for exactly this path (and value name).</summary>
    Exact = 1,
    /// <summary>Exact knowledge reached through a documented alias (e.g. WOW6432Node or a user hive).</summary>
    Alias = 2,
    /// <summary>Knowledge from a parameterized registry pattern.</summary>
    Pattern = 3,
}

public enum CompatibilityStatus
{
    Unknown = 0,
    Compatible = 1,
    Incompatible = 2,
}
