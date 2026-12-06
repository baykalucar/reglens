using System.Globalization;
using RegLens.Knowledge.Resources;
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
            errors.Add(Strings.TheRecordIdentifierIsMissingOr_6d8f);

        var target = record.Target;
        if (target.IsPattern)
        {
            if (!KnowledgePattern.TryCompile(target.Path, out _, out var error)) errors.Add(Strings.InvalidPattern + error);
            foreach (var ex in target.Exceptions)
            {
                if (!KnowledgePattern.TryCompile(ex, out _, out var exError)) errors.Add(Strings.InvalidExceptionPattern + exError);
            }
        }
        else if (!RegistryPath.TryParse(target.Path, out var path, out var pathError))
        {
            errors.Add(Strings.InvalidRegistryPath + pathError);
        }
        else
        {
            target.Path = path!.FullPath; // Normalize to the full hive name.
        }

        switch (record)
        {
            case RegistryValueKnowledge when target.ValueName is null:
                errors.Add(Strings.AValueRecordMustNameA_e971);
                break;
            case RegistryKeyKnowledge when target.ValueName is not null:
                errors.Add(Strings.AKeyRecordMustNotName_c6a4);
                break;
        }

        foreach (var type in target.ValueTypes)
        {
            if (!RegValueTypeInfo.TryParseName(type, out _)) errors.Add(string.Format(CultureInfo.CurrentCulture, Strings.UnknownRegistryValueTypeFormat, type));
        }

        if (string.IsNullOrWhiteSpace(record.ShortDescription) && string.IsNullOrWhiteSpace(record.PlainLanguageDescription) &&
            string.IsNullOrWhiteSpace(record.TechnicalDescription))
            errors.Add(Strings.AtLeastOneDescriptionIsRequired);

        foreach (var (name, text) in Texts(record))
        {
            if (text is { Length: > MaxTextLength }) errors.Add(string.Format(CultureInfo.CurrentCulture, Strings.ExceedsCharactersFormat, name, MaxTextLength));
        }

        foreach (var source in record.Sources)
        {
            if (string.IsNullOrWhiteSpace(source.Title)) errors.Add(Strings.EverySourceNeedsATitle);
            if (source.Url is not null && !IsSafeUrl(source.Url)) errors.Add(string.Format(CultureInfo.CurrentCulture, Strings.SourceURLIsNotAnAbsolute_d40eFormat, Truncate(source.Url)));
        }

        if (!Enum.IsDefined(record.RiskLevel)) errors.Add(Strings.InvalidRiskLevel);
        if (!Enum.IsDefined(record.Verification.Status)) errors.Add(Strings.InvalidVerificationStatus);
        if (!Enum.IsDefined(record.Origin)) errors.Add(Strings.InvalidOrigin);

        if (record is RegistryValueKnowledge v)
        {
            if (!Enum.IsDefined(v.Interpretation)) errors.Add(Strings.InvalidValueInterpretation);
            if (v.MinValue is { } min && v.MaxValue is { } max && min > max) errors.Add(Strings.TheMinimumValueExceedsTheMaximum_95ca);
            foreach (var sv in v.SupportedValues)
            {
                if (string.IsNullOrWhiteSpace(sv.Value) || string.IsNullOrWhiteSpace(sv.Meaning)) errors.Add(Strings.SupportedValuesNeedBothAValue_7ddf);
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
        yield return (Strings.ShortDescription, r.ShortDescription);
        yield return (Strings.PlainLanguageDescription, r.PlainLanguageDescription);
        yield return (Strings.TechnicalDescription, r.TechnicalDescription);
        yield return ("Purpose", r.Purpose);
        yield return (Strings.ModificationImpact, r.ModificationImpact);
        yield return (Strings.DeletionImpact, r.DeletionImpact);
        yield return (Strings.SecurityImplications, r.SecurityImplications);
        foreach (var e in r.Examples)
        {
            yield return ("Example", e.Description);
            yield return (Strings.ExampleOutcome, e.Outcome);
        }
    }

    [GeneratedRegex(@"^[A-Za-z0-9._:\-/]+$")]
    private static partial Regex IdRegex();
}
