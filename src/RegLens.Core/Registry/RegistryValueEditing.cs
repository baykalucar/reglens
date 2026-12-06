using RegLens.Core.Resources;
using System.Globalization;
using System.Text;

namespace RegLens.Core.Registry;

/// <summary>How the data of a value is edited, following Registry Editor's editors.</summary>
public enum ValueEditorKind
{
    String,
    MultiString,
    Number,
    Binary,
}

/// <summary>Converts between editable text and raw value data. Pure functions; used by the edit dialogs and tests.</summary>
public static class RegistryValueEditing
{
    public static ValueEditorKind EditorFor(uint rawType) => rawType switch
    {
        (uint)RegValueType.String or (uint)RegValueType.ExpandString => ValueEditorKind.String,
        (uint)RegValueType.MultiString => ValueEditorKind.MultiString,
        (uint)RegValueType.DWord or (uint)RegValueType.QWord => ValueEditorKind.Number,
        _ => ValueEditorKind.Binary,
    };

    /// <summary>Text shown in the editor for existing data.</summary>
    public static string ToEditText(RegistryValueData value, bool hex)
    {
        switch (EditorFor(value.RawType))
        {
            case ValueEditorKind.String:
                // Non-canonical strings (missing terminator, odd length) are edited as binary to avoid data loss.
                return value.IsCanonicalString() ? value.GetString() ?? string.Empty : RegistryValueFormatter.FormatHex(value.Data, int.MaxValue);
            case ValueEditorKind.MultiString:
                return string.Join(Environment.NewLine, value.GetMultiString() ?? []);
            case ValueEditorKind.Number:
                var n = value.GetNumber();
                if (n is null) return RegistryValueFormatter.FormatHex(value.Data, int.MaxValue);
                return hex ? n.Value.ToString("x", CultureInfo.InvariantCulture) : n.Value.ToString(CultureInfo.InvariantCulture);
            default:
                return RegistryValueFormatter.FormatHex(value.Data, int.MaxValue);
        }
    }

    /// <summary>Parses a number the way Registry Editor does: hexadecimal digits in Hexadecimal base, digits otherwise.</summary>
    public static bool TryParseNumber(string text, bool hex, bool qword, out ulong value, out string? error)
    {
        value = 0;
        var t = text.Trim();
        if (hex && t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        if (t.Length == 0)
        {
            error = Strings.EnterANumber;
            return false;
        }
        var ok = hex
            ? ulong.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : ulong.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        if (!ok)
        {
            error = hex ? Strings.EnterHexadecimalDigits09A_74b5 : Strings.EnterDecimalDigits09;
            return false;
        }
        if (!qword && value > uint.MaxValue)
        {
            error = hex ? Strings.ADWORDValueCannotExceedFFFFFFFF : Strings.ADWORDValueCannotExceed4294967295;
            return false;
        }
        error = null;
        return true;
    }

    /// <summary>Builds value data from editor text. Returns false with a message when the text is invalid.</summary>
    public static bool TryBuild(string name, uint rawType, string text, bool hex, out RegistryValueData? value, out string? error)
    {
        value = null;
        switch (EditorFor(rawType))
        {
            case ValueEditorKind.String:
                value = RegistryValueData.FromString(name, text, (RegValueType)rawType);
                error = null;
                return true;
            case ValueEditorKind.MultiString:
                value = RegistryValueData.FromMultiString(name, SplitMultiString(text));
                error = null;
                return true;
            case ValueEditorKind.Number:
                var qword = rawType == (uint)RegValueType.QWord;
                if (!TryParseNumber(text, hex, qword, out var n, out error)) return false;
                value = qword ? RegistryValueData.FromQWord(name, n) : RegistryValueData.FromDWord(name, (uint)n);
                return true;
            default:
                if (!RegistryValueFormatter.TryParseHex(text, out var bytes))
                {
                    error = Strings.EnterPairsOfHexadecimalDigitsFor_dab7;
                    return false;
                }
                value = new RegistryValueData(name, rawType, bytes);
                error = null;
                return true;
        }
    }

    /// <summary>
    /// Splits multi-string editor text into strings. Empty lines are dropped because REG_MULTI_SZ cannot contain
    /// empty strings (an empty string terminates the list), which is also what Registry Editor does.
    /// </summary>
    public static List<string> SplitMultiString(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Where(s => s.Length > 0).ToList();

    public static bool HasEmptyLines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n').Split('\n');
        return lines.Length > 1 && lines.Any(l => l.Length == 0);
    }

    /// <summary>A name that does not exist yet, such as "New Value #1" or "New Key #2".</summary>
    public static string UniqueName(string baseName, IEnumerable<string> existing)
    {
        var set = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
        for (var i = 1; ; i++)
        {
            var candidate = string.Create(CultureInfo.InvariantCulture, $"{baseName} #{i}");
            if (!set.Contains(candidate)) return candidate;
        }
    }

    public static string EditorTitle(uint rawType) => rawType switch
    {
        (uint)RegValueType.String => Strings.EditString,
        (uint)RegValueType.ExpandString => Strings.EditExpandableString,
        (uint)RegValueType.MultiString => Strings.EditMultiString,
        (uint)RegValueType.DWord => Strings.EditDWORD32BitValue,
        (uint)RegValueType.QWord => Strings.EditQWORD64BitValue,
        (uint)RegValueType.Binary => Strings.EditBinaryValue,
        _ => string.Format(CultureInfo.CurrentCulture, Strings.EditValueFormat, RegValueTypeInfo.Name(rawType)),
    };

    /// <summary>Formats bytes as a readable offset / hex / text table for the binary editor preview.</summary>
    public static string Preview(byte[] data) => data.Length == 0 ? Strings.ZeroLengthBinaryValue : RegistryValueFormatter.HexDump(data);

    internal static string Ascii(byte[] data) => new(data.Select(b => b is >= 0x20 and < 0x7f ? (char)b : '.').ToArray());

    internal static string Utf16(byte[] data) => Encoding.Unicode.GetString(data);
}
