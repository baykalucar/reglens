using RegLens.Knowledge.Resources;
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
        var source = record.Title is { Length: > 0 } t ? string.Format(CultureInfo.CurrentCulture, Strings.VerifiedKnowledgeFormat, t) : Strings.VerifiedKnowledge;

        if (record.Target.ValueTypes.Count > 0
            && !record.Target.ValueTypes.Contains(value.TypeName, StringComparer.OrdinalIgnoreCase))
        {
            warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.DocumentedTypeDiffersFormat, source, string.Join(Strings.OrSeparator, record.Target.ValueTypes), value.TypeName));
        }

        if (record.Interpretation is ValueInterpretation.Enumeration or ValueInterpretation.Boolean
            && record.SupportedValues.Count > 0
            && ValueInterpretationHelper.FindMatch(record, value) is null)
        {
            var documented = string.Join(", ", record.SupportedValues.Select(s => s.Value).Take(12));
            warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheDataIsNotOneOf_25a6Format, documented, source));
        }

        if (ValueInterpretationHelper.IsWithinRange(record, value) == false)
        {
            var min = record.MinValue?.ToString(CultureInfo.CurrentCulture) ?? "-";
            var max = record.MaxValue?.ToString(CultureInfo.CurrentCulture) ?? "-";
            warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheDataIsOutsideTheDocumented_e97bFormat, min, max, source));
        }

        if (record.Interpretation == ValueInterpretation.Bitmask
            && record.BitmaskFlags.Count > 0
            && ValueInterpretationHelper.UndocumentedBits(record, value) is { } bits and not 0)
        {
            warnings.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheDataSetsBitsThatAre_1495Format, bits, source));
        }

        return warnings;
    }
}
