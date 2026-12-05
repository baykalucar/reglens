using RegLens.Core.Registry;

namespace RegLens.Tests.Core;

public class ValueEditingTests
{
    [Theory]
    [InlineData("ff", true, 255UL)]
    [InlineData("0xFF", true, 255UL)]
    [InlineData("255", false, 255UL)]
    [InlineData("FFFFFFFF", true, 4294967295UL)]
    public void Parses_numbers_in_the_selected_base(string text, bool hex, ulong expected)
    {
        Assert.True(RegistryValueEditing.TryParseNumber(text, hex, qword: false, out var n, out _));
        Assert.Equal(expected, n);
    }

    [Theory]
    [InlineData("100000000", true, false)]
    [InlineData("4294967296", false, false)]
    [InlineData("ff", false, false)]
    [InlineData("-1", false, false)]
    [InlineData("", true, false)]
    public void Rejects_invalid_or_out_of_range_dword_text(string text, bool hex, bool qword)
    {
        Assert.False(RegistryValueEditing.TryParseNumber(text, hex, qword, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Qword_accepts_64_bit_values()
    {
        Assert.True(RegistryValueEditing.TryParseNumber("FFFFFFFFFFFFFFFF", true, qword: true, out var n, out _));
        Assert.Equal(ulong.MaxValue, n);
    }

    [Fact]
    public void Builds_each_editor_kind_with_correct_types()
    {
        Assert.True(RegistryValueEditing.TryBuild("S", (uint)RegValueType.ExpandString, "%windir%", false, out var s, out _));
        Assert.Equal((uint)RegValueType.ExpandString, s!.RawType);
        Assert.Equal("%windir%", s.GetString());

        Assert.True(RegistryValueEditing.TryBuild("D", (uint)RegValueType.DWord, "10", true, out var d, out _));
        Assert.Equal(16u, d!.GetDWord());

        Assert.True(RegistryValueEditing.TryBuild("Q", (uint)RegValueType.QWord, "5000000000", false, out var q, out _));
        Assert.Equal(5_000_000_000UL, q!.GetQWord());

        Assert.True(RegistryValueEditing.TryBuild("M", (uint)RegValueType.MultiString, "a\r\n\r\nb", false, out var m, out _));
        Assert.Equal(["a", "b"], m!.GetMultiString());

        Assert.True(RegistryValueEditing.TryBuild("B", (uint)RegValueType.Binary, "01 a0 ff", false, out var b, out _));
        Assert.Equal(new byte[] { 0x01, 0xa0, 0xff }, b!.Data);

        Assert.False(RegistryValueEditing.TryBuild("B", (uint)RegValueType.Binary, "0g", false, out _, out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void Unknown_types_are_edited_as_binary_and_keep_their_type()
    {
        Assert.Equal(ValueEditorKind.Binary, RegistryValueEditing.EditorFor(8));
        Assert.True(RegistryValueEditing.TryBuild("R", 8, "00 01", false, out var r, out _));
        Assert.Equal(8u, r!.RawType);
    }

    [Fact]
    public void Edit_text_round_trips_and_non_canonical_strings_fall_back_to_hex()
    {
        var dword = RegistryValueData.FromDWord("D", 255);
        Assert.Equal("ff", RegistryValueEditing.ToEditText(dword, hex: true));
        Assert.Equal("255", RegistryValueEditing.ToEditText(dword, hex: false));

        var multi = RegistryValueData.FromMultiString("M", ["x", "y"]);
        Assert.Equal("x" + Environment.NewLine + "y", RegistryValueEditing.ToEditText(multi, false));

        var odd = new RegistryValueData("S", (uint)RegValueType.String, [0x41, 0x00, 0x42]);
        Assert.Equal("41 00 42", RegistryValueEditing.ToEditText(odd, false));
    }

    [Fact]
    public void Detects_empty_lines_and_generates_unique_names()
    {
        Assert.True(RegistryValueEditing.HasEmptyLines("a\n\nb"));
        Assert.False(RegistryValueEditing.HasEmptyLines("a\nb\n"));
        Assert.Equal("New Value #2", RegistryValueEditing.UniqueName("New Value", ["new value #1", "Other"]));
    }
}
