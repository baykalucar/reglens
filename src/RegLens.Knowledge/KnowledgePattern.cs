using System.Globalization;
using RegLens.Knowledge.Resources;
using System.Text.RegularExpressions;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>
/// A compiled registry path pattern.
/// <list type="bullet">
/// <item><c>Literal</c> segments match case-insensitively.</item>
/// <item><c>{Name}</c> matches exactly one segment.</item>
/// <item><c>{Name:regex}</c> matches one segment that fully matches the regex (case-insensitive).</item>
/// <item><c>{Name*}</c> matches one or more segments. Use sparingly; it lowers specificity.</item>
/// <item>Built-in macros: <c>{ControlSet}</c>, <c>{SID}</c>, <c>{GUID}</c>, <c>{Ext}</c>.</item>
/// </list>
/// The first segment must be a root key name. Segment boundaries are always explicit, so a parameter never
/// matches part of a key name.
/// </summary>
public sealed class KnowledgePattern
{
    private static readonly Dictionary<string, string> Macros = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ControlSet"] = @"CurrentControlSet|ControlSet\d{3}",
        ["SID"] = @"S-1-\d+(-\d+)*",
        ["GUID"] = @"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}",
        ["Ext"] = @"\.[^\\.]+",
    };

    private enum SegmentKind { Literal, Single, Constrained, Multi }

    private sealed record Segment(SegmentKind Kind, string Text, string? Name, Regex? Regex);

    private readonly Segment[] _segments;

    private KnowledgePattern(string source, RegistryHive hive, Segment[] segments)
    {
        Source = source;
        Hive = hive;
        _segments = segments;
        Specificity = segments.Sum(s => s.Kind switch
        {
            SegmentKind.Literal => 100,
            SegmentKind.Constrained => 40,
            SegmentKind.Single => 10,
            _ => 1,
        });
        LiteralSegmentCount = segments.Count(s => s.Kind == SegmentKind.Literal);
    }

    public string Source { get; }

    public RegistryHive Hive { get; }

    /// <summary>Higher values describe more specific patterns.</summary>
    public int Specificity { get; }

    public int LiteralSegmentCount { get; }

    public static bool TryCompile(string pattern, out KnowledgePattern? compiled, out string? error)
    {
        compiled = null;
        error = null;
        if (string.IsNullOrWhiteSpace(pattern))
        {
            error = Strings.ThePatternIsEmpty;
            return false;
        }

        var parts = SplitSegments(pattern.Trim());
        if (parts.Count == 0 || !RegistryHiveInfo.TryParse(parts[0], out var hive))
        {
            error = Strings.APatternMustStartWithA_317a;
            return false;
        }

        var segments = new List<Segment>();
        foreach (var part in parts.Skip(1))
        {
            if (part.StartsWith('{') && part.EndsWith('}'))
            {
                var inner = part[1..^1];
                var colon = inner.IndexOf(':');
                if (colon >= 0)
                {
                    var name = inner[..colon];
                    var regexText = inner[(colon + 1)..];
                    try
                    {
                        segments.Add(new Segment(SegmentKind.Constrained, part, name, BuildRegex(regexText)));
                    }
                    catch (ArgumentException ex)
                    {
                        error = string.Format(CultureInfo.CurrentCulture, Strings.InvalidRegularExpressionInFormat, part, ex.Message);
                        return false;
                    }
                }
                else if (inner.EndsWith('*'))
                {
                    segments.Add(new Segment(SegmentKind.Multi, part, inner[..^1], null));
                }
                else if (Macros.TryGetValue(inner, out var macro))
                {
                    segments.Add(new Segment(SegmentKind.Constrained, part, inner, BuildRegex(macro)));
                }
                else if (inner.Length == 0 || inner.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_'))
                {
                    error = string.Format(CultureInfo.CurrentCulture, Strings.InvalidParameterNameInFormat, part);
                    return false;
                }
                else
                {
                    segments.Add(new Segment(SegmentKind.Single, part, inner, null));
                }
            }
            else if (part.Contains('{') || part.Contains('}'))
            {
                error = string.Format(CultureInfo.CurrentCulture, Strings.ParametersMustOccupyAWholeSegmentFormat, part);
                return false;
            }
            else
            {
                segments.Add(new Segment(SegmentKind.Literal, part, null, null));
            }
        }

        compiled = new KnowledgePattern(pattern, hive, segments.ToArray());
        return true;
    }

    public static KnowledgePattern Compile(string pattern) =>
        TryCompile(pattern, out var p, out var error) ? p! : throw new FormatException(error);

    private static Regex BuildRegex(string body) =>
        new("^(?:" + body + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));

    /// <summary>Splits on backslashes that are not inside a parameter (regexes may contain backslashes).</summary>
    private static List<string> SplitSegments(string pattern)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < pattern.Length; i++)
        {
            var ch = pattern[i];
            if (ch == '{') depth++;
            else if (ch == '}') depth = Math.Max(0, depth - 1);
            else if (ch == '\\' && depth == 0)
            {
                if (i > start) parts.Add(pattern[start..i]);
                start = i + 1;
            }
        }
        if (start < pattern.Length) parts.Add(pattern[start..]);
        return parts;
    }

    /// <summary>Matches a path and returns captured parameter values, or null.</summary>
    public IReadOnlyDictionary<string, string>? Match(RegistryPath path)
    {
        if (path.Hive != Hive) return null;
        var captures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        return MatchFrom(0, path.Segments, 0, captures) ? captures : null;
    }

    public bool IsMatch(RegistryPath path) => Match(path) is not null;

    private bool MatchFrom(int si, IReadOnlyList<string> input, int ii, Dictionary<string, string> captures)
    {
        if (si == _segments.Length) return ii == input.Count;
        if (ii >= input.Count) return false;
        var seg = _segments[si];
        switch (seg.Kind)
        {
            case SegmentKind.Literal:
                return string.Equals(seg.Text, input[ii], StringComparison.OrdinalIgnoreCase) && MatchFrom(si + 1, input, ii + 1, captures);
            case SegmentKind.Single:
                captures[seg.Name!] = input[ii];
                return MatchFrom(si + 1, input, ii + 1, captures);
            case SegmentKind.Constrained:
                bool ok;
                try { ok = seg.Regex!.IsMatch(input[ii]); }
                catch (RegexMatchTimeoutException) { ok = false; }
                if (!ok) return false;
                captures[seg.Name!] = input[ii];
                return MatchFrom(si + 1, input, ii + 1, captures);
            case SegmentKind.Multi:
                // Greedy, with backtracking; at least one segment.
                for (var end = input.Count; end > ii; end--)
                {
                    if (MatchFrom(si + 1, input, end, captures))
                    {
                        captures[seg.Name!] = string.Join('\\', input.Skip(ii).Take(end - ii));
                        return true;
                    }
                }
                return false;
            default:
                return false;
        }
    }

    /// <summary>Matches a value name against a literal or <c>{Name}</c>/<c>{Name:regex}</c> pattern. Null matches nothing.</summary>
    public static bool ValueNameMatches(string? pattern, string valueName)
    {
        if (pattern is null) return false;
        if (pattern.StartsWith('{') && pattern.EndsWith('}'))
        {
            var inner = pattern[1..^1];
            var colon = inner.IndexOf(':');
            if (colon < 0) return true;
            try
            {
                return BuildRegex(inner[(colon + 1)..]).IsMatch(valueName);
            }
            catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
            {
                return false;
            }
        }
        return string.Equals(pattern, valueName, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsValueNamePattern(string? pattern) => pattern is not null && pattern.StartsWith('{') && pattern.EndsWith('}');
}
