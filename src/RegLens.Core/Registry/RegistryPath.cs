using System.Globalization;
using RegLens.Core.Resources;
using System.Text;

namespace RegLens.Core.Registry;

/// <summary>
/// An immutable, normalized registry key path (hive plus sub key). Comparison is case-insensitive,
/// matching the behaviour of the Windows registry.
/// </summary>
public sealed class RegistryPath : IEquatable<RegistryPath>
{
    /// <summary>Maximum length of a single key name, as documented for the Windows registry.</summary>
    public const int MaxKeyNameLength = 255;

    private readonly string[] _segments;

    private RegistryPath(RegistryHive hive, string[] segments)
    {
        Hive = hive;
        _segments = segments;
        SubKey = string.Join('\\', segments);
        FullPath = segments.Length == 0 ? hive.FullName() : hive.FullName() + "\\" + SubKey;
    }

    public RegistryHive Hive { get; }

    /// <summary>Sub key relative to the hive, without leading or trailing separators. Empty for the hive root.</summary>
    public string SubKey { get; }

    /// <summary>Path with the full hive name, e.g. <c>HKEY_LOCAL_MACHINE\SOFTWARE</c>.</summary>
    public string FullPath { get; }

    /// <summary>Path with the abbreviated hive name, e.g. <c>HKLM\SOFTWARE</c>.</summary>
    public string ShortPath => _segments.Length == 0 ? Hive.ShortName() : Hive.ShortName() + "\\" + SubKey;

    /// <summary>Case-folded identity string used for lookups and cache keys.</summary>
    public string NormalizedKey => FullPath.ToUpperInvariant();

    public IReadOnlyList<string> Segments => _segments;

    public int Depth => _segments.Length;

    public bool IsHiveRoot => _segments.Length == 0;

    /// <summary>The last key name, or the hive name for a root.</summary>
    public string Name => _segments.Length == 0 ? Hive.FullName() : _segments[^1];

    public RegistryPath? Parent => _segments.Length == 0 ? null : new RegistryPath(Hive, _segments[..^1]);

    public static RegistryPath Root(RegistryHive hive) => new(hive, []);

    public RegistryPath Append(string childName)
    {
        ValidateSegment(childName);
        return new RegistryPath(Hive, [.. _segments, childName]);
    }

    public RegistryPath WithLastSegment(string newName)
    {
        if (IsHiveRoot) throw new InvalidOperationException(Strings.AHiveRootCannotBeRenamed);
        ValidateSegment(newName);
        var copy = (string[])_segments.Clone();
        copy[^1] = newName;
        return new RegistryPath(Hive, copy);
    }

    /// <summary>True when this path equals <paramref name="other"/> or is located beneath it.</summary>
    public bool IsSameOrDescendantOf(RegistryPath other)
    {
        if (Hive != other.Hive || other._segments.Length > _segments.Length) return false;
        for (var i = 0; i < other._segments.Length; i++)
        {
            if (!string.Equals(_segments[i], other._segments[i], StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    /// <summary>Enumerates this path and its ancestors, nearest first, ending with the hive root.</summary>
    public IEnumerable<RegistryPath> SelfAndAncestors()
    {
        for (RegistryPath? p = this; p is not null; p = p.Parent) yield return p;
    }

    public static RegistryPath Parse(string input)
    {
        if (!TryParse(input, out var path, out var error)) throw new FormatException(error);
        return path!;
    }

    /// <summary>
    /// Parses user-supplied path text. Accepts full and abbreviated hive names, the Registry Editor
    /// "Computer\" prefix (including localized variants), PowerShell provider syntax (<c>HKLM:\</c>,
    /// <c>Registry::</c>), surrounding quotes, and forward slashes when no backslashes are present.
    /// </summary>
    public static bool TryParse(string? input, out RegistryPath? path, out string? error)
    {
        path = null;
        error = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            error = Strings.TheRegistryPathIsEmpty;
            return false;
        }

        var text = input.Trim();
        if (text.Length >= 2 && (text[0] == '"' && text[^1] == '"' || text[0] == '\'' && text[^1] == '\''))
        {
            text = text[1..^1].Trim();
        }

        var providerIndex = text.IndexOf("Registry::", StringComparison.OrdinalIgnoreCase);
        if (providerIndex >= 0) text = text[(providerIndex + "Registry::".Length)..];

        if (!text.Contains('\\') && text.Contains('/')) text = text.Replace('/', '\\');

        var rawSegments = text.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (rawSegments.Length == 0)
        {
            error = Strings.TheRegistryPathIsEmpty;
            return false;
        }

        var hiveIndex = 0;
        if (!TryParseHiveToken(rawSegments[0], out var hive))
        {
            // Regedit's address bar prefixes paths with a (possibly localized) "Computer" segment.
            if (rawSegments.Length > 1 && TryParseHiveToken(rawSegments[1], out hive))
            {
                hiveIndex = 1;
            }
            else
            {
                error = string.Format(CultureInfo.CurrentCulture, Strings.IsNotARecognizedRegistryRoot_a407Format, rawSegments[0]);
                return false;
            }
        }

        var segments = rawSegments[(hiveIndex + 1)..].Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        foreach (var segment in segments)
        {
            if (segment.Length > MaxKeyNameLength)
            {
                error = string.Format(CultureInfo.CurrentCulture, Strings.TheKeyNameExceedsCharactersFormat, segment[..32], MaxKeyNameLength);
                return false;
            }
        }

        path = new RegistryPath(hive, segments);
        return true;
    }

    private static bool TryParseHiveToken(string token, out RegistryHive hive)
    {
        var t = token.Trim();
        if (t.EndsWith(':')) t = t[..^1];
        return RegistryHiveInfo.TryParse(t, out hive);
    }

    public static void ValidateSegment(string name)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A key name cannot be empty.", nameof(name));
        if (name.Contains('\\')) throw new ArgumentException("A key name cannot contain a backslash.", nameof(name));
        if (name.Length > MaxKeyNameLength) throw new ArgumentException($"A key name cannot exceed {MaxKeyNameLength} characters.", nameof(name));
    }

    public bool Equals(RegistryPath? other) =>
        other is not null && Hive == other.Hive && string.Equals(SubKey, other.SubKey, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => Equals(obj as RegistryPath);

    public override int GetHashCode() => HashCode.Combine(Hive, StringComparer.OrdinalIgnoreCase.GetHashCode(SubKey));

    public override string ToString() => FullPath;

    public static bool operator ==(RegistryPath? a, RegistryPath? b) => a is null ? b is null : a.Equals(b);

    public static bool operator !=(RegistryPath? a, RegistryPath? b) => !(a == b);

    /// <summary>Formats the path the way Registry Editor shows it in its address bar.</summary>
    public string ToAddressBarText(string computerLabel = "Computer")
    {
        var sb = new StringBuilder(computerLabel.Length + FullPath.Length + 1);
        sb.Append(computerLabel).Append('\\').Append(FullPath);
        return sb.ToString();
    }
}
