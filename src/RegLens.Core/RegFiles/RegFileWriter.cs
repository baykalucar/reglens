using System.Globalization;
using System.Text;
using RegLens.Core.Registry;

namespace RegLens.Core.RegFiles;

/// <summary>Writes key snapshots in Registry Editor Version 5.00 format (UTF-16 LE with BOM).</summary>
public static class RegFileWriter
{
    private const int MaxLineLength = 80;

    public static void WriteFile(string path, IEnumerable<RegistryKeySnapshot> snapshots)
    {
        var text = Write(snapshots);
        File.WriteAllText(path, text, new UnicodeEncoding(bigEndian: false, byteOrderMark: true));
    }

    public static string Write(IEnumerable<RegistryKeySnapshot> snapshots)
    {
        var sb = new StringBuilder();
        sb.Append(RegFileParser.Version5Header).Append("\r\n");
        foreach (var snapshot in snapshots) WriteKey(sb, snapshot);
        return sb.ToString();
    }

    private static void WriteKey(StringBuilder sb, RegistryKeySnapshot key)
    {
        if (!key.Exists) return;
        sb.Append("\r\n[").Append(key.Path).Append("]\r\n");
        foreach (var value in key.Values.OrderBy(v => v.Name.Length == 0 ? 0 : 1).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase))
        {
            sb.Append(FormatValueLine(value.ToData())).Append("\r\n");
        }
        foreach (var sub in key.SubKeys.OrderBy(k => k.Path, StringComparer.OrdinalIgnoreCase)) WriteKey(sb, sub);
    }

    public static string FormatValueLine(RegistryValueData value)
    {
        var prefix = value.IsDefault ? "@=" : "\"" + Escape(value.Name) + "\"=";

        if (value.RawType == (uint)RegValueType.String && value.IsCanonicalString())
            return prefix + "\"" + Escape(value.GetString() ?? string.Empty) + "\"";

        if (value.RawType == (uint)RegValueType.DWord && value.Data.Length == 4)
            return prefix + "dword:" + value.GetDWord()!.Value.ToString("x8", CultureInfo.InvariantCulture);

        var typeToken = value.RawType == (uint)RegValueType.Binary
            ? "hex:"
            : "hex(" + value.RawType.ToString("x", CultureInfo.InvariantCulture) + "):";
        return WrapHex(prefix + typeToken, value.Data);
    }

    private static string WrapHex(string head, byte[] data)
    {
        var sb = new StringBuilder(head);
        var lineLength = head.Length;
        for (var i = 0; i < data.Length; i++)
        {
            var token = data[i].ToString("x2", CultureInfo.InvariantCulture) + (i < data.Length - 1 ? "," : string.Empty);
            if (lineLength + token.Length > MaxLineLength - 1 && i < data.Length)
            {
                sb.Append("\\\r\n  ");
                lineLength = 2;
            }
            sb.Append(token);
            lineLength += token.Length;
        }
        return sb.ToString();
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
