namespace RegLens.Documentation;

public enum AdmxPolicyClass
{
    Machine,
    User,
    Both,
}

public enum AdmxValueKind
{
    Decimal,
    LongDecimal,
    String,
    Delete,
}

/// <summary>Registry data written by a policy state or element option.</summary>
public sealed record AdmxValue(AdmxValueKind Kind, string? Text)
{
    public string RegistryType => Kind switch
    {
        AdmxValueKind.Decimal => "REG_DWORD",
        AdmxValueKind.LongDecimal => "REG_QWORD",
        AdmxValueKind.String => "REG_SZ",
        _ => string.Empty,
    };

    public string Describe() => Kind == AdmxValueKind.Delete ? "(value deleted)" : Text ?? string.Empty;
}

public sealed record AdmxListItem(string? Key, string ValueName, AdmxValue Value);

public sealed record AdmxEnumItem(string DisplayNameRef, AdmxValue? Value, IReadOnlyList<AdmxListItem> ValueList);

public enum AdmxElementKind
{
    Boolean,
    Decimal,
    LongDecimal,
    Text,
    MultiText,
    Enum,
    List,
}

public sealed class AdmxElement
{
    public AdmxElementKind Kind { get; init; }
    public string Id { get; init; } = string.Empty;
    public string? Key { get; init; }
    public string? ValueName { get; init; }
    public bool Required { get; init; }
    public long? MinValue { get; init; }
    public long? MaxValue { get; init; }
    public bool StoreAsText { get; init; }
    public bool Expandable { get; init; }
    public int? MaxLength { get; init; }
    public AdmxValue? TrueValue { get; init; }
    public AdmxValue? FalseValue { get; init; }
    public IReadOnlyList<AdmxListItem> TrueList { get; init; } = [];
    public IReadOnlyList<AdmxListItem> FalseList { get; init; } = [];
    public IReadOnlyList<AdmxEnumItem> Items { get; init; } = [];
    public string? ValuePrefix { get; init; }
    public bool Additive { get; init; }
    public bool ExplicitValue { get; init; }
}

public sealed class AdmxPolicy
{
    public string Name { get; init; } = string.Empty;
    public AdmxPolicyClass Class { get; init; }
    public string DisplayNameRef { get; init; } = string.Empty;
    public string? ExplainTextRef { get; init; }
    public string? PresentationRef { get; init; }
    public string Key { get; init; } = string.Empty;
    public string? ValueName { get; init; }
    public string? ParentCategoryRef { get; init; }
    public string? SupportedOnRef { get; init; }
    public AdmxValue? EnabledValue { get; init; }
    public AdmxValue? DisabledValue { get; init; }
    public IReadOnlyList<AdmxListItem> EnabledList { get; init; } = [];
    public IReadOnlyList<AdmxListItem> DisabledList { get; init; } = [];
    public IReadOnlyList<AdmxElement> Elements { get; init; } = [];
}

public sealed record AdmxCategory(string Name, string DisplayNameRef, string? ParentRef);

public sealed record AdmxSupportedOnDefinition(string Name, string DisplayNameRef);

/// <summary>A parsed ADMX file. String and presentation references are resolved against an ADML file.</summary>
public sealed class AdmxFile
{
    public string Path { get; init; } = string.Empty;
    public string TargetPrefix { get; init; } = string.Empty;
    public string TargetNamespace { get; init; } = string.Empty;
    /// <summary>Prefix → namespace for referenced files, including the target itself.</summary>
    public IReadOnlyDictionary<string, string> Namespaces { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<AdmxCategory> Categories { get; init; } = [];
    public IReadOnlyList<AdmxSupportedOnDefinition> SupportedOn { get; init; } = [];
    public IReadOnlyList<AdmxPolicy> Policies { get; init; } = [];

    public string FileName => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>Resolves "prefix:name" (or a bare name in this file) to "namespace:name".</summary>
    public string QualifyReference(string reference)
    {
        var colon = reference.IndexOf(':', StringComparison.Ordinal);
        if (colon < 0) return TargetNamespace + ":" + reference;
        var prefix = reference[..colon];
        var ns = Namespaces.TryGetValue(prefix, out var mapped) ? mapped : prefix;
        return ns + ":" + reference[(colon + 1)..];
    }
}

/// <summary>Localized strings and presentation labels from an ADML file.</summary>
public sealed class AdmlResources
{
    public static readonly AdmlResources Empty = new();

    public string? Path { get; init; }
    public string? Language { get; init; }
    public IReadOnlyDictionary<string, string> Strings { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>Presentation id → (element refId → label).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Presentations { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);

    /// <summary>Resolves "$(string.Id)" to its text; returns null when the reference cannot be resolved.</summary>
    public string? ResolveString(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        const string prefix = "$(string.";
        if (reference.StartsWith(prefix, StringComparison.Ordinal) && reference.EndsWith(')'))
        {
            var id = reference[prefix.Length..^1];
            return Strings.TryGetValue(id, out var text) ? text : null;
        }
        return reference;
    }

    public string? ResolveLabel(string? presentationRef, string elementId)
    {
        if (string.IsNullOrEmpty(presentationRef)) return null;
        const string prefix = "$(presentation.";
        var id = presentationRef.StartsWith(prefix, StringComparison.Ordinal) && presentationRef.EndsWith(')')
            ? presentationRef[prefix.Length..^1]
            : presentationRef;
        return Presentations.TryGetValue(id, out var labels) && labels.TryGetValue(elementId, out var label) ? label : null;
    }
}
