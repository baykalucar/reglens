using System.Buffers.Binary;
using System.Text;

namespace RegLens.Core.Registry;

/// <summary>
/// A registry value captured as its raw type and bytes. Preserving the raw representation allows
/// exact backups and round-tripping of uncommon or malformed data.
/// </summary>
public sealed class RegistryValueData : IEquatable<RegistryValueData>
{
    public RegistryValueData(string name, uint rawType, byte[] data)
    {
        Name = name ?? string.Empty;
        RawType = rawType;
        Data = data ?? [];
    }

    /// <summary>Value name. An empty string denotes the key's default value.</summary>
    public string Name { get; }

    public uint RawType { get; }

    public byte[] Data { get; }

    public bool IsDefault => Name.Length == 0;

    public RegValueType? KnownType => RegValueTypeInfo.IsKnown(RawType) ? (RegValueType)RawType : null;

    public string TypeName => RegValueTypeInfo.Name(RawType);

    public RegistryValueData WithName(string newName) => new(newName, RawType, Data);

    public static RegistryValueData FromString(string name, string value, RegValueType type = RegValueType.String)
    {
        if (type is not (RegValueType.String or RegValueType.ExpandString or RegValueType.Link))
            throw new ArgumentException("Type must be a string type.", nameof(type));
        return new RegistryValueData(name, (uint)type, EncodeString(value));
    }

    public static RegistryValueData FromDWord(string name, uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return new RegistryValueData(name, (uint)RegValueType.DWord, bytes);
    }

    public static RegistryValueData FromQWord(string name, ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return new RegistryValueData(name, (uint)RegValueType.QWord, bytes);
    }

    public static RegistryValueData FromMultiString(string name, IEnumerable<string> values)
    {
        var sb = new StringBuilder();
        foreach (var v in values)
        {
            if (v.Length == 0) continue; // Empty strings would terminate the list prematurely.
            sb.Append(v).Append('\0');
        }
        sb.Append('\0');
        return new RegistryValueData(name, (uint)RegValueType.MultiString, Encoding.Unicode.GetBytes(sb.ToString()));
    }

    public static byte[] EncodeString(string value) => Encoding.Unicode.GetBytes(value + "\0");

    /// <summary>Decodes UTF-16LE string data, stopping at the first terminating null.</summary>
    public string? GetString()
    {
        if (!RegValueTypeInfo.IsStringType(RawType)) return null;
        return DecodeString(Data);
    }

    public static string DecodeString(byte[] data)
    {
        var length = data.Length - data.Length % 2;
        var text = Encoding.Unicode.GetString(data, 0, length);
        var nul = text.IndexOf('\0');
        return nul >= 0 ? text[..nul] : text;
    }

    public uint? GetDWord()
    {
        if (Data.Length != 4) return null;
        return RawType switch
        {
            (uint)RegValueType.DWord => BinaryPrimitives.ReadUInt32LittleEndian(Data),
            (uint)RegValueType.DWordBigEndian => BinaryPrimitives.ReadUInt32BigEndian(Data),
            _ => null,
        };
    }

    public ulong? GetQWord() =>
        RawType == (uint)RegValueType.QWord && Data.Length == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(Data) : null;

    /// <summary>Numeric value for DWORD/QWORD types, otherwise null.</summary>
    public ulong? GetNumber() => GetDWord() is { } d ? d : GetQWord();

    public IReadOnlyList<string>? GetMultiString()
    {
        if (RawType != (uint)RegValueType.MultiString) return null;
        var length = Data.Length - Data.Length % 2;
        var text = Encoding.Unicode.GetString(Data, 0, length);
        var parts = new List<string>();
        foreach (var part in text.Split('\0'))
        {
            if (part.Length == 0) break;
            parts.Add(part);
        }
        return parts;
    }

    /// <summary>True when the string data is well-formed: even length and null terminated.</summary>
    public bool IsCanonicalString()
    {
        if (!RegValueTypeInfo.IsStringType(RawType)) return false;
        if (Data.Length < 2 || Data.Length % 2 != 0) return false;
        if (Data[^1] != 0 || Data[^2] != 0) return false;
        var text = Encoding.Unicode.GetString(Data, 0, Data.Length - 2);
        return !text.Contains('\0');
    }

    public bool DataEquals(RegistryValueData? other) =>
        other is not null && RawType == other.RawType && Data.AsSpan().SequenceEqual(other.Data);

    public bool Equals(RegistryValueData? other) =>
        other is not null && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase) && DataEquals(other);

    public override bool Equals(object? obj) => Equals(obj as RegistryValueData);

    public override int GetHashCode() => HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(Name), RawType, Data.Length);
}
