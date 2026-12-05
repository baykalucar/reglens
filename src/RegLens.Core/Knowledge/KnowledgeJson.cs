using System.Text.Json;
using System.Text.Json.Serialization;

namespace RegLens.Core.Knowledge;

/// <summary>Shared JSON settings for knowledge records, packages and AI output.</summary>
public static class KnowledgeJson
{
    public static readonly JsonSerializerOptions Options = Create(indented: false);

    public static readonly JsonSerializerOptions Indented = Create(indented: true);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = indented,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            PropertyNameCaseInsensitive = true,
            AllowOutOfOrderMetadataProperties = true,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    public static string Serialize(KnowledgeRecord record) => JsonSerializer.Serialize(record, Options);

    public static KnowledgeRecord Deserialize(string json) =>
        JsonSerializer.Deserialize<KnowledgeRecord>(json, Options) ?? throw new JsonException("The knowledge record is empty.");

    /// <summary>Deep copy via serialization.</summary>
    public static T Clone<T>(T record) where T : KnowledgeRecord => (T)Deserialize(Serialize(record));
}
