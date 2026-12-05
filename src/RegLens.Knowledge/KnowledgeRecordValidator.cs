using System.Text.RegularExpressions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>Structural validation of knowledge records before they are persisted.</summary>
public static partial class KnowledgeRecordValidator
{
    public const int MaxTextLength = 8000;

    public static IReadOnlyList<string> Validate(KnowledgeRecord record)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(record.Id) || record.Id.Length > 160 || !IdRegex().IsMatch(record.Id))
            errors.Add("The record identifier is missing or contains invalid characters.");

        var target = record.Target;
        if (target.IsPattern)
        {
            if (!KnowledgePattern.TryCompile(target.Path, out _, out var error)) errors.Add("Invalid pattern: " + error);
            foreach (var ex in target.Exceptions)
            {
                if (!KnowledgePattern.TryCompile(ex, out _, out var exError)) errors.Add("Invalid exception pattern: " + exError);
            }
        }
        else if (!RegistryPath.TryParse(target.Path, out var path, out var pathError))
        {
            errors.Add("Invalid registry path: " + pathError);
        }
        else
        {
            target.Path = path!.FullPath; // Normalize to the full hive name.
        }

        switch (record)
        {
            case RegistryValueKnowledge when target.ValueName is null:
                errors.Add("A value record must name a value (use an empty string for the default value).");
                break;
            case RegistryKeyKnowledge when target.ValueName is not null:
                errors.Add("A key record must not name a value.");
                break;
        }

        foreach (var type in target.ValueTypes)
        {
            if (!RegValueTypeInfo.TryParseName(type, out _)) errors.Add($"Unknown registry value type '{type}'.");
        }

        if (string.IsNullOrWhiteSpace(record.ShortDescription) && string.IsNullOrWhiteSpace(record.PlainLanguageDescription) &&
            string.IsNullOrWhiteSpace(record.TechnicalDescription))
            errors.Add("At least one description is required.");

        foreach (var (name, text) in Texts(record))
        {
            if (text is { Length: > MaxTextLength }) errors.Add($"{name} exceeds {MaxTextLength} characters.");
        }

        foreach (var source in record.Sources)
        {
            if (string.IsNullOrWhiteSpace(source.Title)) errors.Add("Every source needs a title.");
            if (source.Url is not null && !IsSafeUrl(source.Url)) errors.Add($"Source URL '{Truncate(source.Url)}' is not an absolute http or https URL.");
        }

        if (!Enum.IsDefined(record.RiskLevel)) errors.Add("Invalid risk level.");
        if (!Enum.IsDefined(record.Verification.Status)) errors.Add("Invalid verification status.");
        if (!Enum.IsDefined(record.Origin)) errors.Add("Invalid origin.");

        if (record is RegistryValueKnowledge v)
        {
            if (!Enum.IsDefined(v.Interpretation)) errors.Add("Invalid value interpretation.");
            if (v.MinValue is { } min && v.MaxValue is { } max && min > max) errors.Add("The minimum value exceeds the maximum value.");
            foreach (var sv in v.SupportedValues)
            {
                if (string.IsNullOrWhiteSpace(sv.Value) || string.IsNullOrWhiteSpace(sv.Meaning)) errors.Add("Supported values need both a value and a meaning.");
            }
        }

        return errors;
    }

    public static bool IsSafeUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp) && !string.IsNullOrEmpty(uri.Host);

    private static string Truncate(string s) => s.Length > 80 ? s[..80] + "…" : s;

    private static IEnumerable<(string, string?)> Texts(KnowledgeRecord r)
    {
        yield return ("Title", r.Title);
        yield return ("Short description", r.ShortDescription);
        yield return ("Plain-language description", r.PlainLanguageDescription);
        yield return ("Technical description", r.TechnicalDescription);
        yield return ("Purpose", r.Purpose);
        yield return ("Modification impact", r.ModificationImpact);
        yield return ("Deletion impact", r.DeletionImpact);
        yield return ("Security implications", r.SecurityImplications);
        foreach (var e in r.Examples)
        {
            yield return ("Example", e.Description);
            yield return ("Example outcome", e.Outcome);
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:\-/]+$")]
    private static partial Regex IdRegex();
}
