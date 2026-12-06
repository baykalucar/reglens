using System.Globalization;
using Messages = RegLens.AI.Resources.Strings;
using System.Text.Json;
using RegLens.Core.Ai;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.AI;

/// <summary>
/// Version 1 of the structured research answer. The schema only uses features that structured-output modes of the
/// supported providers accept (no numeric or length constraints; every object closed and fully required; unknown
/// fields are null). Everything is validated again after parsing, because model output is untrusted.
/// </summary>
public static class ResearchResponseSchema
{
    public const int Version = 1;
    public const string Name = "registry_entry_knowledge";

    public static readonly string[] Interpretations =
        ["Boolean", "Enumeration", "IntegerRange", "Bitmask", "FreeFormString", "FilePath", "ExecutablePath", "EnvironmentPath", "Url", "Guid", "MultiString", "BinaryStructure", "ApplicationSpecific", "Number"];

    public static readonly string[] RiskLevels = ["Unknown", "Low", "Medium", "High", "Critical"];

    private const string SchemaJson = """
    {
      "type": "object",
      "additionalProperties": false,
      "required": ["schemaVersion", "recognized", "title", "shortDescription", "plainLanguageDescription", "technicalDescription",
                   "purpose", "category", "scope", "affectedComponents", "interpretation", "supportedValues", "defaultValue",
                   "absentBehavior", "modificationImpact", "deletionImpact", "securityImplications", "restartRequirement",
                   "riskLevel", "examples", "sources", "uncertainty"],
      "properties": {
        "schemaVersion": { "type": "integer", "enum": [1] },
        "recognized": { "type": "boolean", "description": "True when you know what this key or value is for, even if some details are unknown. False when you would have to guess from the name alone." },
        "title": { "type": ["string", "null"] },
        "shortDescription": { "type": ["string", "null"] },
        "plainLanguageDescription": { "type": ["string", "null"] },
        "technicalDescription": { "type": ["string", "null"] },
        "purpose": { "type": ["string", "null"] },
        "category": { "type": ["string", "null"] },
        "scope": { "type": ["string", "null"], "enum": ["CurrentUser", "Machine", "Both", null] },
        "affectedComponents": { "type": "array", "items": { "type": "string" } },
        "interpretation": { "type": ["string", "null"], "enum": [INTERPRETATIONS, null] },
        "supportedValues": {
          "type": "array",
          "items": {
            "type": "object", "additionalProperties": false, "required": ["value", "meaning"],
            "properties": { "value": { "type": "string" }, "meaning": { "type": "string" } }
          }
        },
        "defaultValue": { "type": ["string", "null"] },
        "absentBehavior": { "type": ["string", "null"] },
        "modificationImpact": { "type": ["string", "null"] },
        "deletionImpact": { "type": ["string", "null"] },
        "securityImplications": { "type": ["string", "null"] },
        "restartRequirement": { "type": ["string", "null"] },
        "riskLevel": { "type": "string", "enum": [RISKLEVELS] },
        "examples": {
          "type": "array",
          "items": {
            "type": "object", "additionalProperties": false, "required": ["title", "description"],
            "properties": { "title": { "type": "string" }, "description": { "type": ["string", "null"] } }
          }
        },
        "sources": {
          "type": "array",
          "items": {
            "type": "object", "additionalProperties": false, "required": ["title", "publisher", "url"],
            "properties": { "title": { "type": "string" }, "publisher": { "type": ["string", "null"] }, "url": { "type": ["string", "null"] } }
          }
        },
        "uncertainty": { "type": ["string", "null"] }
      }
    }
    """;

    public static JsonElement Schema { get; } = JsonDocument.Parse(SchemaJson
        .Replace("INTERPRETATIONS", string.Join(", ", Interpretations.Select(i => $"\"{i}\"")), StringComparison.Ordinal)
        .Replace("RISKLEVELS", string.Join(", ", RiskLevels.Select(i => $"\"{i}\"")), StringComparison.Ordinal)).RootElement.Clone();
}

/// <summary>The validated result of parsing a research answer.</summary>
public sealed class ResearchParseResult
{
    /// <summary>The model reported that it does not know this entry. Nothing is stored; the entry stays unknown.</summary>
    public bool Recognized { get; init; }

    /// <summary>The knowledge record to store (AI Inferred), when the answer was valid and recognized.</summary>
    public KnowledgeRecord? Record { get; init; }

    /// <summary>Information that was removed or adjusted during validation, for display.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public string? Uncertainty { get; init; }
}

/// <summary>Parses and validates an answer. Any structural problem rejects the whole answer.</summary>
public static class ResearchResponseParser
{
    private const int MaxText = 4000;
    private const int MaxListItems = 64;

    /// <param name="json">The raw model output.</param>
    /// <param name="plan">The request the answer belongs to.</param>
    /// <param name="providerName">Provider and model, recorded as provenance.</param>
    public static ResearchParseResult Parse(string json, ResearchPlan plan, string providerName, DateTimeOffset now)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException ex)
        {
            throw Invalid(Messages.TheAnswerIsNotValidJSON + ex.Message);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw Invalid(Messages.TheAnswerIsNotAJSON_0885);

            var allowed = ResearchResponseSchema.Schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()!).ToHashSet(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (!allowed.Contains(property.Name)) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.UnexpectedFieldFormat, property.Name));
            }
            foreach (var name in allowed)
            {
                if (!root.TryGetProperty(name, out _)) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MissingFieldFormat, name));
            }

            if (root.GetProperty("schemaVersion") is not { ValueKind: JsonValueKind.Number } version || !version.TryGetInt32(out var v) || v != ResearchResponseSchema.Version)
                throw Invalid(Messages.UnsupportedSchemaVersion);
            if (root.GetProperty("recognized").ValueKind is not (JsonValueKind.True or JsonValueKind.False)) throw Invalid(Messages.RecognizedMustBeTrueOrFalse);

            var notes = new List<string>();
            var uncertainty = Text(root, "uncertainty");
            if (!root.GetProperty("recognized").GetBoolean())
                return new ResearchParseResult { Recognized = false, Uncertainty = uncertainty };

            var identity = plan.Identity;
            KnowledgeRecord record = identity.Kind == KnowledgeEntryKind.Value ? new RegistryValueKnowledge() : new RegistryKeyKnowledge();
            record.Id = plan.RecordId;
            record.Origin = KnowledgeOrigin.AI;
            record.Provenance = "ai:" + providerName;
            record.Target = new KnowledgeTarget
            {
                Path = plan.TargetPath,
                IsPattern = plan.TargetIsPattern,
                ValueName = identity.Kind == KnowledgeEntryKind.Value ? identity.ValueName ?? string.Empty : null,
                View = identity.View == RegistryViewKind.Registry32 ? RegistryViewKind.Registry32 : null,
            };
            if (identity.ValueType is { } type && RegValueTypeInfo.IsKnown(type)) record.Target.ValueTypes.Add(RegValueTypeInfo.Name(type));

            record.Title = Text(root, "title");
            record.ShortDescription = Text(root, "shortDescription");
            record.PlainLanguageDescription = Text(root, "plainLanguageDescription");
            record.TechnicalDescription = Text(root, "technicalDescription");
            record.Purpose = Text(root, "purpose");
            record.Category = Text(root, "category");
            record.Scope = Text(root, "scope");
            record.ModificationImpact = Text(root, "modificationImpact");
            record.DeletionImpact = Text(root, "deletionImpact");
            record.SecurityImplications = Text(root, "securityImplications");
            record.Technical.RestartRequirement = Text(root, "restartRequirement");
            record.AffectedComponents = Strings(root, "affectedComponents");

            var risk = root.GetProperty("riskLevel").GetString();
            record.RiskLevel = Enum.TryParse<RiskLevel>(risk, out var level) && ResearchResponseSchema.RiskLevels.Contains(risk) ? level : throw Invalid(Messages.InvalidRiskLevel);

            foreach (var example in Items(root, "examples"))
            {
                var title = Text(example, "title");
                if (title is null) throw Invalid(Messages.AnExampleHasNoTitle);
                record.Examples.Add(new KnowledgeExample { Title = title, Description = Text(example, "description") });
            }

            foreach (var source in Items(root, "sources"))
            {
                var title = Text(source, "title") ?? throw Invalid(Messages.ASourceHasNoTitle);
                var url = Text(source, "url");
                // URLs are kept only when they were part of the documentation given to the model; anything else
                // could be fabricated and cannot be checked offline.
                if (url is not null && !plan.KnownSourceUrls.Contains(url))
                {
                    notes.Add(string.Format(CultureInfo.CurrentCulture, Messages.RemovedAnUnverifiableLinkCitedForFormat, title));
                    url = null;
                }
                record.Sources.Add(new KnowledgeSource
                {
                    Title = title,
                    Publisher = Text(source, "publisher"),
                    Url = url,
                    Authority = SourceAuthority.AIGenerated,
                    AcquiredOn = now,
                });
            }

            if (record is RegistryValueKnowledge value)
            {
                var interpretation = Text(root, "interpretation");
                if (interpretation is not null && !ResearchResponseSchema.Interpretations.Contains(interpretation)) throw Invalid(Messages.InvalidInterpretation);
                value.Interpretation = interpretation is null ? ValueInterpretation.Unknown : Enum.Parse<ValueInterpretation>(interpretation);
                value.DefaultValue = Text(root, "defaultValue");
                value.AbsentBehavior = Text(root, "absentBehavior");
                foreach (var item in Items(root, "supportedValues"))
                {
                    var data = Text(item, "value");
                    var meaning = Text(item, "meaning");
                    if (data is null || meaning is null) throw Invalid(Messages.ASupportedValueIsIncomplete);
                    value.SupportedValues.Add(new SupportedValueDefinition { Value = data, Meaning = meaning });
                }
            }
            else if (Items(root, "supportedValues").Any() || Text(root, "defaultValue") is not null)
            {
                notes.Add(Messages.ValueSpecificDetailsReturnedForA_e3c4);
            }

            record.Verification = new KnowledgeVerification
            {
                Status = VerificationStatus.AIInferred,
                Notes = "Generated by AI research (" + providerName + ") on " + plan.WindowsVersion + ". Not independently verified."
                        + (uncertainty is null ? string.Empty : " Uncertainty stated by the model: " + uncertainty),
            };
            record.CreatedUtc = record.UpdatedUtc = now;
            VerificationRules.Apply(record);

            if (record.ShortDescription is null && record.PlainLanguageDescription is null && record.TechnicalDescription is null)
                throw Invalid(Messages.TheAnswerContainsNoDescription);

            return new ResearchParseResult { Recognized = true, Record = record, Notes = notes, Uncertainty = uncertainty };
        }
    }

    private static AiProviderException Invalid(string message) => new(AiFailureKind.InvalidResponse, Messages.TheAIAnswerWasRejected2 + message);

    private static string? Text(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null) return null;
        if (element.ValueKind != JsonValueKind.String) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MustBeTextFormat, name));
        var text = element.GetString()!.Trim();
        if (text.Length > MaxText) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.IsTooLongFormat, name));
        if (text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t'))) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.ContainsControlCharactersFormat, name));
        return text.Length == 0 ? null : text;
    }

    private static List<string> Strings(JsonElement parent, string name)
    {
        var element = parent.GetProperty(name);
        if (element.ValueKind != JsonValueKind.Array) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MustBeAListFormat, name));
        if (element.GetArrayLength() > MaxListItems) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.HasTooManyItemsFormat, name));
        var list = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MustContainTextFormat, name));
            var text = item.GetString()!.Trim();
            if (text.Length > 300) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.AnItemOfIsTooLongFormat, name));
            if (text.Length > 0) list.Add(text);
        }
        return list;
    }

    private static IEnumerable<JsonElement> Items(JsonElement parent, string name)
    {
        var element = parent.GetProperty(name);
        if (element.ValueKind != JsonValueKind.Array) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MustBeAListFormat, name));
        if (element.GetArrayLength() > MaxListItems) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.HasTooManyItemsFormat, name));
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw Invalid(string.Format(CultureInfo.CurrentCulture, Messages.MustContainObjectsFormat, name));
            yield return item;
        }
    }
}
