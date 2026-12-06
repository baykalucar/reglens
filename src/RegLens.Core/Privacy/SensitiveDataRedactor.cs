using RegLens.Core.Resources;
using System.Text.RegularExpressions;

namespace RegLens.Core.Privacy;

public sealed record RedactionResult(string Text, IReadOnlyList<string> Redactions)
{
    public bool WasRedacted => Redactions.Count > 0;
}

/// <summary>
/// Minimizes potentially identifying information in registry paths, value names and text before it
/// leaves the machine or is written to logs.
/// </summary>
public sealed partial class SensitiveDataRedactor
{
    private readonly string? _userName;
    private readonly string? _machineName;

    public SensitiveDataRedactor(string? userName = null, string? machineName = null)
    {
        _userName = Valid(userName ?? SafeGet(() => Environment.UserName));
        _machineName = Valid(machineName ?? SafeGet(() => Environment.MachineName));
    }

    private static string? Valid(string? s) => string.IsNullOrWhiteSpace(s) || s.Length < 3 ? null : s;

    private static string? SafeGet(Func<string> f)
    {
        try { return f(); } catch { return null; }
    }

    public RedactionResult Redact(string? input)
    {
        if (string.IsNullOrEmpty(input)) return new RedactionResult(input ?? string.Empty, []);
        var applied = new List<string>();
        var text = input;

        text = Replace(text, DomainSidRegex(), m => m.Groups[1].Value + "<SID>", Strings.SecurityIdentifier, applied);
        text = Replace(text, ProfilePathRegex(), m => IsSharedProfile(m.Groups[2].Value) ? m.Value : m.Groups[1].Value + "<user>", Strings.UserProfilePath, applied);
        text = Replace(text, EmailRegex(), _ => "<email>", Strings.EmailAddress, applied);
        text = Replace(text, EnumInstanceRegex(), m => m.Groups[1].Value + "<device-instance>", Strings.DeviceInstanceIdentifier, applied);
        text = Replace(text, TokenRegex(), m => IsWordPath(m.Value) ? m.Value : "<token>", Strings.LongTokenLikeString, applied);

        if (_userName is not null && text.Contains(_userName, StringComparison.OrdinalIgnoreCase))
        {
            text = Regex.Replace(text, Regex.Escape(_userName), "<user>", RegexOptions.IgnoreCase);
            applied.Add(Strings.UserName);
        }
        if (_machineName is not null && text.Contains(_machineName, StringComparison.OrdinalIgnoreCase))
        {
            text = Regex.Replace(text, Regex.Escape(_machineName), "<computer>", RegexOptions.IgnoreCase);
            applied.Add(Strings.ComputerName);
        }

        return new RedactionResult(text, applied.Distinct().ToList());
    }

    /// <summary>
    /// Readable sequences of short words joined by separators (URL paths such as
    /// <c>com/en-us/windows/win32/sysinfo/predefined-keys</c>, long identifiers such as <c>Microsoft-Windows-Kernel-Power</c>)
    /// are not tokens. Random base64 or hex runs have long segments between separators, or none at all.
    /// </summary>
    private static bool IsWordPath(string value)
    {
        var segments = value.Split(['/', '-', '_', '+', '=', '.'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length >= 3 && segments.All(s => s.Length <= 20 && s.Any(char.IsLetter) && !LooksRandom(s));
    }

    // A segment mixing letters with several digits (for example "a8F3k9Q2") is random-looking; "win32" or "x64" are not.
    private static bool LooksRandom(string segment) => segment.Count(char.IsDigit) > 3 && segment.Any(char.IsLetter);

    private static bool IsSharedProfile(string name) =>
        name.Equals("Public", StringComparison.OrdinalIgnoreCase) || name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
        name.Equals("All Users", StringComparison.OrdinalIgnoreCase) || name.StartsWith('%') || name.StartsWith('<');

    private static string Replace(string text, Regex regex, MatchEvaluator evaluator, string label, List<string> applied)
    {
        var changed = false;
        var result = regex.Replace(text, m =>
        {
            var replacement = evaluator(m);
            if (!string.Equals(replacement, m.Value, StringComparison.Ordinal)) changed = true;
            return replacement;
        });
        if (changed) applied.Add(label);
        return result;
    }

    // Domain and local account SIDs (S-1-5-21-...) identify specific accounts; well-known SIDs are kept.
    [GeneratedRegex(@"(S-1-5-21-)\d+-\d+-\d+(-\d+)?", RegexOptions.IgnoreCase)]
    private static partial Regex DomainSidRegex();

    [GeneratedRegex(@"([A-Za-z]:\\Users\\)([^\\""%\s]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ProfilePathRegex();

    [GeneratedRegex(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}")]
    private static partial Regex EmailRegex();

    // Device instance segments beneath Enum\<bus>\<device>\ commonly contain serial numbers.
    [GeneratedRegex(@"(\\Enum\\[^\\]+\\[^\\]+\\)([^\\]+)", RegexOptions.IgnoreCase)]
    private static partial Regex EnumInstanceRegex();

    // Long base64/hex runs that are not GUIDs.
    [GeneratedRegex(@"(?<![{\-0-9A-Za-z])[A-Za-z0-9+/=_\-]{40,}(?![}\-0-9A-Za-z])")]
    private static partial Regex TokenRegex();
}
