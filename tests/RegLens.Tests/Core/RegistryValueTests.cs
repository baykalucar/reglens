using System.Text;
using RegLens.Core.Registry;

namespace RegLens.Tests.Core;

public class RegistryValueTests
{
    [Fact]
    public void Dword_round_trip_and_formatting()
    {
        var v = RegistryValueData.FromDWord("HideFileExt", 1);
        Assert.Equal(1u, v.GetDWord());
        Assert.Equal("REG_DWORD", v.TypeName);
        Assert.Equal("0x00000001 (1)", RegistryValueFormatter.Format(v));
    }

    [Fact]
    public void Big_endian_dword_is_decoded()
    {
        var v = new RegistryValueData("x", (uint)RegValueType.DWordBigEndian, [0x00, 0x00, 0x01, 0x00]);
        Assert.Equal(256u, v.GetDWord());
    }

    [Fact]
    public void Qword_formatting()
    {
        var v = RegistryValueData.FromQWord("q", 0x1_0000_0000);
        Assert.Equal("0x0000000100000000 (4294967296)", RegistryValueFormatter.Format(v));
    }

    [Fact]
    public void Invalid_dword_length_is_reported_like_regedit()
    {
        var v = new RegistryValueData("x", (uint)RegValueType.DWord, [1, 2]);
        Assert.Null(v.GetDWord());
        Assert.Equal("(invalid DWORD (32-bit) value)", RegistryValueFormatter.Format(v));
    }

    [Fact]
    public void Strings_stop_at_first_null_and_tolerate_odd_length()
    {
        var bytes = Encoding.Unicode.GetBytes("abc\0def\0").Concat(new byte[] { 0x41 }).ToArray();
        var v = new RegistryValueData("s", (uint)RegValueType.String, bytes);
        Assert.Equal("abc", v.GetString());
        Assert.False(v.IsCanonicalString());
        Assert.True(RegistryValueData.FromString("s", "abc").IsCanonicalString());
    }

    [Fact]
    public void Multi_string_round_trip_skips_empty_items()
    {
        var v = RegistryValueData.FromMultiString("m", ["one", "", "two"]);
        Assert.Equal(["one", "two"], v.GetMultiString());
        Assert.Equal("one two", RegistryValueFormatter.Format(v));
    }

    [Fact]
    public void Binary_and_unknown_types_are_hex()
    {
        Assert.Equal("01 0a ff", RegistryValueFormatter.Format(new RegistryValueData("b", 3, [1, 10, 255])));
        Assert.Equal("(zero-length binary value)", RegistryValueFormatter.Format(new RegistryValueData("b", 3, [])));
        var custom = new RegistryValueData("c", 0x100012, [0xde, 0xad]);
        Assert.Equal("de ad", RegistryValueFormatter.Format(custom));
        Assert.Equal("REG_0x100012", custom.TypeName);
        Assert.Null(custom.KnownType);
    }

    [Theory]
    [InlineData("01 0a ff", new byte[] { 1, 10, 255 })]
    [InlineData("01,0A,FF", new byte[] { 1, 10, 255 })]
    [InlineData("010aff", new byte[] { 1, 10, 255 })]
    [InlineData("", new byte[0])]
    public void Hex_parsing_accepts_common_separators(string text, byte[] expected)
    {
        Assert.True(RegistryValueFormatter.TryParseHex(text, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("0g")]
    [InlineData("123")]
    public void Hex_parsing_rejects_invalid_input(string text) => Assert.False(RegistryValueFormatter.TryParseHex(text, out _));

    [Fact]
    public void Hex_dump_has_offsets_and_ascii()
    {
        var dump = RegistryValueFormatter.HexDump(Encoding.ASCII.GetBytes("RegLens!AB"));
        Assert.StartsWith("00000000  52 65 67 4C 65 6E 73 21  RegLens!", dump);
        Assert.Contains("00000008  41 42", dump);
    }

    [Theory]
    [InlineData("{01234567-89ab-cdef-0123-456789abcdef}", ObservedFormat.Guid)]
    [InlineData("https://learn.microsoft.com", ObservedFormat.Url)]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" /background", ObservedFormat.ExecutableCommand)]
    [InlineData("%SystemRoot%\\system32\\svchost.exe -k netsvcs", ObservedFormat.ExecutableCommand)]
    [InlineData("%USERPROFILE%\\Documents", ObservedFormat.EnvironmentPath)]
    [InlineData("C:\\Windows\\Web\\wallpaper.jpg", ObservedFormat.FilePath)]
    [InlineData("hello world", ObservedFormat.None)]
    [InlineData("", ObservedFormat.Empty)]
    public void Detects_observed_string_formats(string text, ObservedFormat expected) =>
        Assert.Equal(expected, ValueFormatDetector.Detect(text));

    [Fact]
    public void Snapshot_equality_detects_changes()
    {
        RegistryKeySnapshot Make(uint data) => new()
        {
            Path = @"HKEY_CURRENT_USER\Software\X",
            Exists = true,
            Values = [RegistryValueSnapshot.From(RegistryValueData.FromDWord("a", data))],
            SubKeys = [new RegistryKeySnapshot { Path = @"HKEY_CURRENT_USER\Software\X\Y", Exists = true }],
        };
        Assert.True(Make(1).ContentEquals(Make(1)));
        Assert.False(Make(1).ContentEquals(Make(2)));
        var withExtra = Make(1);
        withExtra.SubKeys.Add(new RegistryKeySnapshot { Path = @"HKEY_CURRENT_USER\Software\X\Z", Exists = true });
        Assert.False(Make(1).ContentEquals(withExtra));
    }
}
