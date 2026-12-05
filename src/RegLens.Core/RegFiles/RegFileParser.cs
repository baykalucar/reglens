using System.Globalization;
using System.Text;
using RegLens.Core.Registry;

namespace RegLens.Core.RegFiles;

/// <summary>
/// Deterministic parser for Registry Editor (.reg) files. It never executes anything; malformed or
/// unsupported lines are reported as errors instead of being interpreted.
/// </summary>
public static class RegFileParser
{
    public const string Version5Header = "Windows Registry Editor Version 5.00";
    public const string Regedit4Header = "REGEDIT4";
    public const long MaxFileSize = 64L * 1024 * 1024;

    public static RegFileDocument ParseFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxFileSize) throw new InvalidDataException($"The file is larger than {MaxFileSize / (1024 * 1024)} MB.");
        return ParseBytes(File.ReadAllBytes(path));
    }

    public static RegFileDocument ParseBytes(byte[] bytes)
    {
        var (text, encodingName) = Decode(bytes);
        return ParseText(text, encodingName);
    }

    private static (string Text, string EncodingName) Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return (Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 LE");
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return (Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2), "UTF-16 BE");
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return (Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3), "UTF-8");

        // UTF-16 LE without BOM: every second byte of the ASCII header is zero.
        if (bytes.Length >= 4 && bytes[1] == 0 && bytes[3] == 0) return (Encoding.Unicode.GetString(bytes), "UTF-16 LE (no BOM)");

        // No BOM: strict UTF-8 when valid, otherwise the system ANSI code page (REGEDIT4 files).
        try
        {
            return (new UTF8Encoding(false, true).GetString(bytes), "UTF-8 (no BOM)");
        }
        catch (DecoderFallbackException)
        {
            var codePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                return (Encoding.GetEncoding(codePage).GetString(bytes), $"ANSI (code page {codePage})");
            }
            catch (Exception)
            {
                return (Encoding.Latin1.GetString(bytes), "Latin-1");
            }
        }
    }

    public static RegFileDocument ParseText(string text, string encodingName = "text")
    {
        var operations = new List<RegFileOperation>();
        var errors = new List<RegFileError>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');

        var lineIndex = 0;
        // Header: first non-empty line.
        while (lineIndex < lines.Length && lines[lineIndex].Trim().Length == 0) lineIndex++;
        if (lineIndex >= lines.Length)
        {
            errors.Add(new RegFileError(0, "The file is empty.", string.Empty));
            return new RegFileDocument { EncodingName = encodingName, Errors = errors };
        }

        var header = lines[lineIndex].Trim();
        RegFileFormat format;
        if (header.Equals(Version5Header, StringComparison.Ordinal)) format = RegFileFormat.Version5;
        else if (header.Equals(Regedit4Header, StringComparison.Ordinal)) format = RegFileFormat.Regedit4;
        else
        {
            errors.Add(new RegFileError(lineIndex + 1, "The file does not start with a recognized registry file header.", header));
            return new RegFileDocument { EncodingName = encodingName, Errors = errors };
        }
        lineIndex++;

        RegistryPath? currentKey = null;
        var currentKeyIsDeleted = false;

        while (lineIndex < lines.Length)
        {
            var startLine = lineIndex + 1;
            var line = lines[lineIndex];
            lineIndex++;

            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith(';')) continue;

            if (trimmed.StartsWith('['))
            {
                if (!trimmed.EndsWith(']'))
                {
                    errors.Add(new RegFileError(startLine, "A key header is missing its closing bracket.", line));
                    currentKey = null;
                    continue;
                }
                var inner = trimmed[1..^1];
                var delete = inner.StartsWith('-');
                if (delete) inner = inner[1..];
                if (!RegistryPath.TryParse(inner, out var keyPath, out var error) || !inner.TrimStart().StartsWith("HKEY_", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add(new RegFileError(startLine, error ?? "Key paths in registry files must start with a full root key name.", line));
                    currentKey = null;
                    continue;
                }
                currentKey = keyPath;
                currentKeyIsDeleted = delete;
                operations.Add(new RegFileOperation(startLine, delete ? RegFileOperationKind.DeleteKey : RegFileOperationKind.CreateKey, keyPath!));
                continue;
            }

            // Value line, possibly continued with trailing backslashes.
            var logical = new StringBuilder(trimmed);
            while (logical.Length > 0 && logical[^1] == '\\' && lineIndex < lines.Length && IsHexContinuation(logical))
            {
                logical.Length--;
                logical.Append(lines[lineIndex].Trim());
                lineIndex++;
            }

            if (currentKey is null)
            {
                errors.Add(new RegFileError(startLine, "A value appears before any valid key header.", line));
                continue;
            }
            if (currentKeyIsDeleted)
            {
                errors.Add(new RegFileError(startLine, "A value appears beneath a key that is being deleted.", line));
                continue;
            }

            if (!TryParseValueLine(logical.ToString(), format, out var name, out var value, out var isDelete, out var valueError))
            {
                errors.Add(new RegFileError(startLine, valueError!, line));
                continue;
            }

            operations.Add(isDelete
                ? new RegFileOperation(startLine, RegFileOperationKind.DeleteValue, currentKey, name)
                : new RegFileOperation(startLine, RegFileOperationKind.SetValue, currentKey, name, value));
        }

        return new RegFileDocument { Format = format, EncodingName = encodingName, Operations = operations, Errors = errors };
    }

    private static bool IsHexContinuation(StringBuilder logical)
    {
        // Only hex data uses line continuation; a quoted string ending in a backslash is not a continuation.
        var s = logical.ToString();
        var eq = FindAssignment(s);
        if (eq < 0) return false;
        var data = s[(eq + 1)..].TrimStart();
        return data.StartsWith("hex", StringComparison.OrdinalIgnoreCase);
    }

    private static int FindAssignment(string line)
    {
        if (line.StartsWith('@')) return line.IndexOf('=');
        if (!line.StartsWith('"')) return -1;
        var i = 1;
        while (i < line.Length)
        {
            if (line[i] == '\\' && i + 1 < line.Length) { i += 2; continue; }
            if (line[i] == '"') break;
            i++;
        }
        if (i >= line.Length) return -1;
        var rest = line.IndexOf('=', i + 1);
        return rest;
    }

    private static bool TryParseValueLine(string line, RegFileFormat format, out string name, out RegistryValueData? value, out bool isDelete, out string? error)
    {
        name = string.Empty;
        value = null;
        isDelete = false;
        error = null;

        int position;
        if (line.StartsWith('@'))
        {
            name = string.Empty;
            position = 1;
        }
        else if (line.StartsWith('"'))
        {
            if (!TryReadQuoted(line, 0, out name, out position))
            {
                error = "The value name is not a properly terminated quoted string.";
                return false;
            }
        }
        else
        {
            error = "Unrecognized line. Expected a key header, a value assignment or a comment.";
            return false;
        }

        while (position < line.Length && char.IsWhiteSpace(line[position])) position++;
        if (position >= line.Length || line[position] != '=')
        {
            error = "Expected '=' after the value name.";
            return false;
        }
        position++;
        var data = line[position..].Trim();

        if (data == "-")
        {
            isDelete = true;
            return true;
        }

        if (data.StartsWith('"'))
        {
            if (!TryReadQuoted(data, 0, out var str, out var end) || data[end..].Trim().Length != 0)
            {
                error = "The string data is not a properly terminated quoted string.";
                return false;
            }
            value = RegistryValueData.FromString(name, str);
            return true;
        }

        if (data.StartsWith("dword:", StringComparison.OrdinalIgnoreCase))
        {
            var hex = data[6..].Trim();
            if (hex.Length is 0 or > 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var d))
            {
                error = "DWORD data must be one to eight hexadecimal digits.";
                return false;
            }
            value = RegistryValueData.FromDWord(name, d);
            return true;
        }

        if (data.StartsWith("hex", StringComparison.OrdinalIgnoreCase))
        {
            uint type = (uint)RegValueType.Binary;
            var rest = data[3..];
            if (rest.StartsWith('('))
            {
                var close = rest.IndexOf(')');
                if (close < 0 || !uint.TryParse(rest[1..close], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out type))
                {
                    error = "The hex type specifier is malformed. Expected hex(n): with n in hexadecimal.";
                    return false;
                }
                rest = rest[(close + 1)..];
            }
            if (!rest.StartsWith(':'))
            {
                error = "Expected ':' after the hex type.";
                return false;
            }
            var bytesText = rest[1..].Trim();
            byte[] bytes;
            if (bytesText.Length == 0) bytes = [];
            else
            {
                var parts = bytesText.Split(',', StringSplitOptions.TrimEntries);
                bytes = new byte[parts.Length];
                for (var i = 0; i < parts.Length; i++)
                {
                    if (parts[i].Length is 0 or > 2 || !byte.TryParse(parts[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out bytes[i]))
                    {
                        error = $"Invalid byte '{parts[i]}' in hex data.";
                        return false;
                    }
                }
            }

            // In REGEDIT4 files, hex(2) and hex(7) contain ANSI text; convert to UTF-16 so the stored data is correct.
            if (format == RegFileFormat.Regedit4 && type is (uint)RegValueType.ExpandString or (uint)RegValueType.MultiString)
            {
                var ansi = Encoding.Latin1.GetString(bytes);
                bytes = Encoding.Unicode.GetBytes(ansi);
            }

            value = new RegistryValueData(name, type, bytes);
            return true;
        }

        error = "Unsupported data format. Expected a quoted string, dword:, hex: or hex(n):.";
        return false;
    }

    private static bool TryReadQuoted(string text, int start, out string result, out int endExclusive)
    {
        var sb = new StringBuilder();
        var i = start + 1;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length)
            {
                var next = text[i + 1];
                if (next is '\\' or '"') { sb.Append(next); i += 2; continue; }
                // Registry Editor writes only \\ and \" escapes; keep other sequences verbatim.
                sb.Append(c);
                i++;
                continue;
            }
            if (c == '"')
            {
                result = sb.ToString();
                endExclusive = i + 1;
                return true;
            }
            sb.Append(c);
            i++;
        }
        result = string.Empty;
        endExclusive = text.Length;
        return false;
    }
}
