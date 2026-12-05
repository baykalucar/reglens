using RegLens.Core.Knowledge;

namespace RegLens.Core.Registry;

/// <summary>Identifies a registry key or value independently of its current data.</summary>
public sealed record RegistryEntryIdentity(
    RegistryPath KeyPath,
    KnowledgeEntryKind Kind,
    string? ValueName = null,
    uint? ValueType = null,
    RegistryViewKind View = RegistryViewKind.Default)
{
    public static RegistryEntryIdentity ForKey(RegistryPath path, RegistryViewKind view = RegistryViewKind.Default) =>
        new(path, KnowledgeEntryKind.Key, null, null, view);

    public static RegistryEntryIdentity ForValue(RegistryPath path, string valueName, uint? valueType, RegistryViewKind view = RegistryViewKind.Default) =>
        new(path, KnowledgeEntryKind.Value, valueName, valueType, view);

    public string DisplayName => Kind == KnowledgeEntryKind.Key
        ? KeyPath.Name
        : RegistryValueFormatter.DisplayName(ValueName ?? string.Empty);

    /// <summary>Stable cache key that accounts for path, entry kind, value name, type and view.</summary>
    public string CacheKey(string? windowsBuild = null, int schemaVersion = KnowledgeSchema.Version) =>
        string.Join('|',
            KeyPath.NormalizedKey,
            Kind,
            (ValueName ?? string.Empty).ToUpperInvariant(),
            ValueType?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "*",
            View.Normalize(),
            windowsBuild ?? "*",
            schemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
}
