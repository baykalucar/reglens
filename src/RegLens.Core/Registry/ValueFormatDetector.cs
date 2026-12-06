using RegLens.Core.Resources;
using System.Text.RegularExpressions;

namespace RegLens.Core.Registry;

/// <summary>Observed formats of string data. These are derived from the data, not from documentation.</summary>
public enum ObservedFormat
{
    None,
    Guid,
    Url,
    EnvironmentPath,
    ExecutableCommand,
    FilePath,
    Empty,
}

public static partial class ValueFormatDetector
{
    private static readonly string[] ExecutableExtensions = [".exe", ".com", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".msi", ".scr", ".dll", ".sys", ".cpl"];

    public static ObservedFormat Detect(string? text)
    {
        if (text is null) return ObservedFormat.None;
        var t = text.Trim();
        if (t.Length == 0) return ObservedFormat.Empty;
        if (GuidRegex().IsMatch(t)) return ObservedFormat.Guid;
        if (Uri.TryCreate(t, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" or "ftp") return ObservedFormat.Url;

        var lower = t.ToLowerInvariant();
        var looksLikePath = PathRegex().IsMatch(t) || t.StartsWith('%') || t.StartsWith('"');
        if (looksLikePath && ExecutableExtensions.Any(ext => lower.Contains(ext + " ") || lower.Contains(ext + "\"") || lower.EndsWith(ext) || lower.Contains(ext + ",")))
        {
            return ObservedFormat.ExecutableCommand;
        }
        if (t.Contains('%') && EnvVarRegex().IsMatch(t)) return ObservedFormat.EnvironmentPath;
        if (PathRegex().IsMatch(t)) return ObservedFormat.FilePath;
        return ObservedFormat.None;
    }

    public static string Describe(ObservedFormat format) => format switch
    {
        ObservedFormat.Guid => "GUID",
        ObservedFormat.Url => "URL",
        ObservedFormat.EnvironmentPath => Strings.PathContainingEnvironmentVariableReferences,
        ObservedFormat.ExecutableCommand => Strings.ExecutablePathOrCommandLine,
        ObservedFormat.FilePath => Strings.FileSystemPath,
        ObservedFormat.Empty => Strings.EmptyString,
        _ => Strings.FreeFormText,
    };

    [GeneratedRegex(@"^\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?$")]
    private static partial Regex GuidRegex();

    [GeneratedRegex(@"^""?([a-zA-Z]:\\|\\\\|%[^%]+%\\)")]
    private static partial Regex PathRegex();

    [GeneratedRegex(@"%[A-Za-z_][A-Za-z0-9_()]*%")]
    private static partial Regex EnvVarRegex();
}
