using System.Globalization;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>
/// Compares data the user is about to write with documented constraints. Only verified knowledge produces
/// warnings, and warnings never block a change: the knowledge base may be incomplete.
/// </summary>
public static class ValueConstraintChecker
{
    public static IReadOnlyList<string> Check(KnowledgeResolutionResult? knowledge, RegistryValueData value)
    {
        if (knowledge?.Record is not RegistryValueKnowledge record || knowledge.EffectiveStatus != VerificationStatus.Verified) return [];
        var warnings = new List<string>();
        var source = record.Title is { Length: > 0 } t ? $"verified knowledge (\"{t}\")" : "verified knowledge";

        if (record.Target.ValueTypes.Count > 0
            && !record.Target.ValueTypes.Contains(value.TypeName, StringComparer.OrdinalIgnoreCase))
        {
            warnings.Add($"According to {source}, this value is of type {string.Join(" or ", record.Target.ValueTypes)}, not {value.TypeName}.");
        }

        if (record.Interpretation is ValueInterpretation.Enumeration or ValueInterpretation.Boolean
            && record.SupportedValues.Count > 0
            && ValueInterpretationHelper.FindMatch(record, value) is null)
        {
            var documented = string.Join(", ", record.SupportedValues.Select(s => s.Value).Take(12));
            warnings.Add($"The data is not one of the documented values ({documented}) in {source}. The effect of other data is unknown.");
        }

        if (ValueInterpretationHelper.IsWithinRange(record, value) == false)
        {
            var min = record.MinValue?.ToString(CultureInfo.CurrentCulture) ?? "-";
            var max = record.MaxValue?.ToString(CultureInfo.CurrentCulture) ?? "-";
            warnings.Add($"The data is outside the documented range ({min} to {max}) in {source}.");
        }

        if (record.Interpretation == ValueInterpretation.Bitmask
            && record.BitmaskFlags.Count > 0
            && ValueInterpretationHelper.UndocumentedBits(record, value) is { } bits and not 0)
        {
            warnings.Add(string.Create(CultureInfo.InvariantCulture, $"The data sets bits that are not documented (0x{bits:x}) in {source}."));
        }

        return warnings;
    }
}
