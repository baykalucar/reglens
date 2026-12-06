using RegLens.Knowledge.Resources;
using System.Globalization;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

/// <summary>
/// Relates a value's current data to documented knowledge (supported values, bitmask flags, ranges).
/// It only compares against what the knowledge record states; it never guesses a meaning.
/// </summary>
public static class ValueInterpretationHelper
{
    /// <summary>Parses "16", "0x10", "-1" or "0x0000000a" into a number.</summary>
    public static bool TryParseNumber(string? text, out ulong number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(t.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out number);
        if (ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out number)) return true;
        if (long.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var signed))
        {
            number = unchecked((ulong)signed);
            return true;
        }
        return false;
    }

    /// <summary>True when the documented supported value equals the current data.</summary>
    public static bool Matches(SupportedValueDefinition definition, RegistryValueData value)
    {
        if (value.GetNumber() is { } current)
        {
            if (!TryParseNumber(definition.Value, out var documented)) return false;
            // A DWORD documented as -1 must match 0xFFFFFFFF.
            if (value.RawType is 4 or 5 && documented > uint.MaxValue && (long)documented < 0) documented &= uint.MaxValue;
            return current == documented;
        }
        if (value.GetString() is { } text)
            return string.Equals(text, definition.Value, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    public static SupportedValueDefinition? FindMatch(RegistryValueKnowledge knowledge, RegistryValueData value) =>
        knowledge.SupportedValues.FirstOrDefault(d => Matches(d, value));

    /// <summary>True when every bit of the flag's mask is set. Null when the value is not numeric or the mask is invalid.</summary>
    public static bool? IsFlagSet(BitmaskFlagDefinition flag, RegistryValueData value)
    {
        if (value.GetNumber() is not { } current) return null;
        if (!TryParseNumber(flag.Mask, out var mask) || mask == 0) return null;
        return (current & mask) == mask;
    }

    /// <summary>Bits set in the current value that no documented flag covers. Null when not applicable.</summary>
    public static ulong? UndocumentedBits(RegistryValueKnowledge knowledge, RegistryValueData value)
    {
        if (knowledge.BitmaskFlags.Count == 0 || value.GetNumber() is not { } current) return null;
        ulong documented = 0;
        foreach (var flag in knowledge.BitmaskFlags)
        {
            if (TryParseNumber(flag.Mask, out var mask)) documented |= mask;
        }
        return current & ~documented;
    }

    /// <summary>Range check against documented limits. Null when no range is documented or the value is not numeric.</summary>
    public static bool? IsWithinRange(RegistryValueKnowledge knowledge, RegistryValueData value)
    {
        if (knowledge.MinValue is null && knowledge.MaxValue is null) return null;
        if (value.GetNumber() is not { } current) return null;
        // Interpret DWORDs as unsigned unless the documented range is negative.
        var signed = value.RawType is 4 or 5 && knowledge.MinValue < 0 ? (long)(int)(uint)current : (long)current;
        if (knowledge.MinValue is { } min && signed < min) return false;
        if (knowledge.MaxValue is { } max && signed > max) return false;
        return true;
    }

    public static string DisplayName(this ValueInterpretation interpretation) => interpretation switch
    {
        ValueInterpretation.Boolean => Strings.BooleanOnOff,
        ValueInterpretation.Enumeration => Strings.Enumeration,
        ValueInterpretation.IntegerRange => Strings.IntegerRange,
        ValueInterpretation.Bitmask => Strings.Bitmask,
        ValueInterpretation.FreeFormString => Strings.FreeFormText,
        ValueInterpretation.FilePath => Strings.FilePath,
        ValueInterpretation.ExecutablePath => Strings.ExecutablePathOrCommandLine,
        ValueInterpretation.EnvironmentPath => Strings.PathWithEnvironmentVariables,
        ValueInterpretation.Url => "URL",
        ValueInterpretation.Guid => "GUID",
        ValueInterpretation.MultiString => Strings.ListOfStrings,
        ValueInterpretation.BinaryStructure => Strings.BinaryStructure,
        ValueInterpretation.ApplicationSpecific => "Application-specific",
        ValueInterpretation.Number => Strings.Number,
        _ => Strings.Unknown,
    };
}
