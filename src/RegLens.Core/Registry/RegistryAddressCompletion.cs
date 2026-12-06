namespace RegLens.Core.Registry;

/// <summary>
/// What the address bar is completing: the text before the last backslash (kept exactly as typed), the key it names
/// (<see langword="null"/> when root keys are being completed) and the partial child name after it.
/// </summary>
public sealed record AddressCompletionQuery(string BaseText, RegistryPath? Parent, string Prefix)
{
    public bool CompletesRootKeys => Parent is null;
}

/// <summary>Address bar autocomplete: splits typed text and turns matching subkey names into suggestions.</summary>
public static class RegistryAddressCompletion
{
    public const int DefaultMaxSuggestions = 50;

    /// <summary>
    /// Analyzes typed address text. Returns <see langword="null"/> when nothing can be completed (empty text, or the
    /// part before the last backslash is not a valid registry path).
    /// </summary>
    public static AddressCompletionQuery? Analyze(string? text, string computerLabel)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var typed = text.TrimStart();
        if (typed.StartsWith('"') || typed.StartsWith('\'')) return null;

        var separator = typed.LastIndexOf('\\');
        if (separator < 0) return new AddressCompletionQuery(string.Empty, null, typed);

        var baseText = typed[..separator];
        var prefix = typed[(separator + 1)..];
        if (string.Equals(baseText.Trim(), computerLabel, StringComparison.OrdinalIgnoreCase))
            return new AddressCompletionQuery(baseText, null, prefix);
        if (!RegistryPath.TryParse(baseText, out var parent, out _) || parent is null) return null;
        return new AddressCompletionQuery(baseText, parent, prefix);
    }

    /// <summary>
    /// Builds suggestions from the child names of <see cref="AddressCompletionQuery.Parent"/> (or root key names):
    /// names starting with the prefix, case-insensitively, in alphabetical order, each as the full text to put in
    /// the address bar.
    /// </summary>
    public static IReadOnlyList<string> Complete(AddressCompletionQuery query, IEnumerable<string> childNames, int maxSuggestions = DefaultMaxSuggestions)
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(childNames);
        return childNames
            .Where(n => n.StartsWith(query.Prefix, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .Take(maxSuggestions)
            .Select(n => query.BaseText.Length == 0 ? n : query.BaseText + "\\" + n)
            .ToList();
    }

    /// <summary>The root key names offered when no root key has been typed yet.</summary>
    public static IEnumerable<string> RootKeyNames => RegistryHiveInfo.All.Select(h => h.FullName());
}
