using RegLens.Core.Resources;
using System.Globalization;
using System.Text;

namespace RegLens.Core.Registry;

/// <summary>Formats registry data the way Registry Editor presents it.</summary>
public static class RegistryValueFormatter
{
    public static string DefaultValueName => Strings.DefaultValueName;
    public static string ValueNotSet => Strings.ValueNotSet;

    public static string DisplayName(string valueName) => valueName.Length == 0 ? DefaultValueName : valueName;

    /// <summary>Single-line representation for the value list.</summary>
    public static string FormatForList(RegistryValueData value, int maxLength = 1024)
    {
        var text = Format(value);
        return text.Length > maxLength ? text[..maxLength] + "…" : text;
    }

    public static string Format(RegistryValueData value)
    {
        switch (value.RawType)
        {
            case (uint)RegValueType.String:
            case (uint)RegValueType.ExpandString:
                return value.GetString() ?? string.Empty;
            case (uint)RegValueType.DWord:
            case (uint)RegValueType.DWordBigEndian:
                return value.GetDWord() is { } d ? FormatDWord(d) : Strings.InvalidDWORD32BitValue;
            case (uint)RegValueType.QWord:
                return value.GetQWord() is { } q ? FormatQWord(q) : Strings.InvalidQWORD64BitValue;
            case (uint)RegValueType.MultiString:
                return string.Join(" ", value.GetMultiString() ?? []);
            case (uint)RegValueType.Binary:
                return value.Data.Length == 0 ? Strings.ZeroLengthBinaryValue : FormatHex(value.Data);
            default:
                return value.Data.Length == 0 ? Strings.ZeroLengthBinaryValue : FormatHex(value.Data);
        }
    }

    public static string FormatDWord(uint value) => string.Create(CultureInfo.InvariantCulture, $"0x{value:x8} ({value})");

    public static string FormatQWord(ulong value) => string.Create(CultureInfo.InvariantCulture, $"0x{value:x16} ({value})");

    public static string FormatHex(ReadOnlySpan<byte> data, int maxBytes = 512)
    {
        var count = Math.Min(data.Length, maxBytes);
        var sb = new StringBuilder(count * 3);
        for (var i = 0; i < count; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("x2", CultureInfo.InvariantCulture));
        }
        if (data.Length > maxBytes) sb.Append(" …");
        return sb.ToString();
    }

    /// <summary>Classic hex dump (offset, bytes, ASCII) for binary inspection.</summary>
    public static string HexDump(ReadOnlySpan<byte> data, int bytesPerLine = 8)
    {
        var sb = new StringBuilder();
        for (var offset = 0; offset < data.Length; offset += bytesPerLine)
        {
            sb.Append(offset.ToString("X8", CultureInfo.InvariantCulture)).Append("  ");
            var lineLength = Math.Min(bytesPerLine, data.Length - offset);
            for (var i = 0; i < bytesPerLine; i++)
            {
                sb.Append(i < lineLength ? data[offset + i].ToString("X2", CultureInfo.InvariantCulture) + " " : "   ");
            }
            sb.Append(' ');
            for (var i = 0; i < lineLength; i++)
            {
                var b = data[offset + i];
                sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    /// <summary>Parses hex text such as "01 0a ff", "01,0a,ff" or "010aff".</summary>
    public static bool TryParseHex(string text, out byte[] bytes)
    {
        var digits = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || c == ',' || c == '-') continue;
            if (!Uri.IsHexDigit(c)) { bytes = []; return false; }
            digits.Append(c);
        }
        if (digits.Length % 2 != 0) { bytes = []; return false; }
        bytes = Convert.FromHexString(digits.ToString());
        return true;
    }
}
