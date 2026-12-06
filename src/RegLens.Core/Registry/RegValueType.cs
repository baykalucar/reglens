using RegLens.Core.Resources;
namespace RegLens.Core.Registry;

/// <summary>Registry value types as defined in winnt.h.</summary>
public enum RegValueType : uint
{
    None = 0,
    String = 1,
    ExpandString = 2,
    Binary = 3,
    DWord = 4,
    DWordBigEndian = 5,
    Link = 6,
    MultiString = 7,
    ResourceList = 8,
    FullResourceDescriptor = 9,
    ResourceRequirementsList = 10,
    QWord = 11,
}

public static class RegValueTypeInfo
{
    public static bool IsKnown(uint rawType) => rawType <= (uint)RegValueType.QWord;

    public static string Name(uint rawType) => rawType switch
    {
        0 => "REG_NONE",
        1 => "REG_SZ",
        2 => "REG_EXPAND_SZ",
        3 => "REG_BINARY",
        4 => "REG_DWORD",
        5 => "REG_DWORD_BIG_ENDIAN",
        6 => "REG_LINK",
        7 => "REG_MULTI_SZ",
        8 => "REG_RESOURCE_LIST",
        9 => "REG_FULL_RESOURCE_DESCRIPTOR",
        10 => "REG_RESOURCE_REQUIREMENTS_LIST",
        11 => "REG_QWORD",
        _ => $"REG_0x{rawType:x}",
    };

    public static string Name(this RegValueType type) => Name((uint)type);

    public static bool TryParseName(string? text, out RegValueType type)
    {
        type = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        for (uint i = 0; i <= 11; i++)
        {
            if (string.Equals(Name(i), text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                type = (RegValueType)i;
                return true;
            }
        }
        return false;
    }

    /// <summary>Documented description of a registry value type.</summary>
    public static string Describe(uint rawType) => rawType switch
    {
        0 => Strings.NoDefinedValueType,
        1 => Strings.ANullTerminatedString,
        2 => Strings.ANullTerminatedStringThatContains_2858,
        3 => Strings.BinaryDataInAnyForm,
        4 => Strings.A32BitNumber,
        5 => Strings.A32BitNumberInBig_3b61,
        6 => Strings.ANullTerminatedUnicodeStringThat_d297,
        7 => Strings.ASequenceOfNullTerminatedStrings_4fd9,
        8 => Strings.ADeviceDriverResourceList,
        9 => Strings.AHardwareResourceDescriptor,
        10 => Strings.AHardwareResourceRequirementsList,
        11 => Strings.A64BitNumber,
        _ => Strings.AnApplicationDefinedValueTypeThat_7547,
    };

    public static bool IsStringType(uint rawType) => rawType is 1 or 2 or 6;
}
