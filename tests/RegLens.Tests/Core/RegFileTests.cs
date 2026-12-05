using System.Text;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;

namespace RegLens.Tests.Core;

public class RegFileTests
{
    private const string Sample = """
        Windows Registry Editor Version 5.00

        ; A comment
        [HKEY_CURRENT_USER\Software\RegLensTest]
        @="Default value"
        "String"="Quote \" and backslash \\ here"
        "Dword"=dword:0000002a
        "Binary"=hex:01,02,ff
        "Expand"=hex(2):25,00,54,00,45,00,4d,00,50,00,25,00,00,00
        "Multi"=hex(7):61,00,00,00,62,00,00,00,00,00
        "Qword"=hex(b):01,00,00,00,00,00,00,00
        "Long"=hex:00,01,02,03,04,05,06,07,08,09,0a,0b,0c,0d,0e,0f,10,11,12,13,14,15,16,\
          17,18,19
        "Removed"=-

        [-HKEY_CURRENT_USER\Software\RegLensTest\Old]
        """;

    [Fact]
    public void Parses_all_supported_operations()
    {
        var doc = RegFileParser.ParseText(Sample);
        Assert.True(doc.IsValid, string.Join("; ", doc.Errors.Select(e => e.Message)));
        Assert.Equal(RegFileFormat.Version5, doc.Format);

        var ops = doc.Operations;
        Assert.Equal(RegFileOperationKind.CreateKey, ops[0].Kind);
        Assert.Equal(@"HKEY_CURRENT_USER\Software\RegLensTest", ops[0].KeyPath.FullPath);

        var values = ops.Where(o => o.Kind == RegFileOperationKind.SetValue).ToDictionary(o => o.ValueName!, o => o.Value!);
        Assert.Equal("Default value", values[""].GetString());
        Assert.Equal("Quote \" and backslash \\ here", values["String"].GetString());
        Assert.Equal(42u, values["Dword"].GetDWord());
        Assert.Equal(new byte[] { 1, 2, 255 }, values["Binary"].Data);
        Assert.Equal((uint)RegValueType.ExpandString, values["Expand"].RawType);
        Assert.Equal("%TEMP%", values["Expand"].GetString());
        Assert.Equal(["a", "b"], values["Multi"].GetMultiString());
        Assert.Equal(1ul, values["Qword"].GetQWord());
        Assert.Equal(26, values["Long"].Data.Length);

        Assert.Contains(ops, o => o.Kind == RegFileOperationKind.DeleteValue && o.ValueName == "Removed");
        Assert.Contains(ops, o => o.Kind == RegFileOperationKind.DeleteKey && o.KeyPath.Name == "Old");
    }

    [Theory]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_CURRENT_USER\\Software\\A]\n\"x\"=dword:123456789", "DWORD")]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_CURRENT_USER\\Software\\A]\n\"x\"=hex:zz", "Invalid byte")]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_CURRENT_USER\\Software\\A\n", "closing bracket")]
    [InlineData("Windows Registry Editor Version 5.00\n\"x\"=\"y\"", "before any valid key")]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_BOGUS\\A]", "root key")]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_CURRENT_USER\\A]\n\"x\"=unknown:1", "Unsupported data format")]
    [InlineData("Windows Registry Editor Version 5.00\n[HKEY_CURRENT_USER\\A]\n\"x\"=\"unterminated", "string")]
    [InlineData("Not a registry file", "header")]
    public void Malformed_lines_are_errors_not_guesses(string text, string expectedFragment)
    {
        var doc = RegFileParser.ParseText(text);
        Assert.False(doc.IsValid);
        Assert.Contains(doc.Errors, e => e.Message.Contains(expectedFragment, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Abbreviated_root_names_are_rejected_in_files()
    {
        var doc = RegFileParser.ParseText("Windows Registry Editor Version 5.00\n[HKCU\\Software\\A]");
        Assert.False(doc.IsValid);
    }

    [Fact]
    public void Values_under_deleted_keys_are_errors()
    {
        var doc = RegFileParser.ParseText("Windows Registry Editor Version 5.00\n[-HKEY_CURRENT_USER\\Software\\A]\n\"x\"=\"y\"");
        Assert.Contains(doc.Errors, e => e.Message.Contains("being deleted"));
    }

    [Fact]
    public void Decodes_utf16_with_bom_and_regedit4_ansi()
    {
        var utf16 = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("Windows Registry Editor Version 5.00\r\n[HKEY_CURRENT_USER\\Software\\Ä]\r\n")).ToArray();
        var doc = RegFileParser.ParseBytes(utf16);
        Assert.True(doc.IsValid);
        Assert.Equal("Ä", doc.Operations[0].KeyPath.Name);
        Assert.Equal("UTF-16 LE", doc.EncodingName);

        var regedit4 = Encoding.ASCII.GetBytes("REGEDIT4\r\n\r\n[HKEY_CURRENT_USER\\Software\\A]\r\n\"e\"=hex(2):25,54,4d,50,25,00\r\n");
        var doc4 = RegFileParser.ParseBytes(regedit4);
        Assert.True(doc4.IsValid);
        Assert.Equal(RegFileFormat.Regedit4, doc4.Format);
        Assert.Equal("%TMP%", doc4.Operations[1].Value!.GetString());
    }

    [Fact]
    public void Writer_output_round_trips_through_parser()
    {
        var snapshot = new RegistryKeySnapshot
        {
            Path = @"HKEY_CURRENT_USER\Software\RegLensTest",
            Exists = true,
            Values =
            [
                RegistryValueSnapshot.From(RegistryValueData.FromString("", "default")),
                RegistryValueSnapshot.From(RegistryValueData.FromString("Path", "C:\\a \"b\"")),
                RegistryValueSnapshot.From(RegistryValueData.FromDWord("D", 7)),
                RegistryValueSnapshot.From(RegistryValueData.FromQWord("Q", 99)),
                RegistryValueSnapshot.From(RegistryValueData.FromMultiString("M", ["x", "y"])),
                RegistryValueSnapshot.From(RegistryValueData.FromString("E", "%TEMP%", RegValueType.ExpandString)),
                RegistryValueSnapshot.From(new RegistryValueData("B", 3, Enumerable.Range(0, 100).Select(i => (byte)i).ToArray())),
                RegistryValueSnapshot.From(new RegistryValueData("NonCanonical", 1, [0x41, 0x00])),
                RegistryValueSnapshot.From(new RegistryValueData("Custom", 0x100012, [1, 2])),
            ],
            SubKeys = [new RegistryKeySnapshot { Path = @"HKEY_CURRENT_USER\Software\RegLensTest\Child", Exists = true }],
        };

        var text = RegFileWriter.Write([snapshot]);
        var doc = RegFileParser.ParseText(text);
        Assert.True(doc.IsValid, string.Join("; ", doc.Errors.Select(e => e.Message + " :: " + e.LineText)));

        var parsed = doc.Operations.Where(o => o.Kind == RegFileOperationKind.SetValue).ToDictionary(o => o.ValueName!, o => o.Value!);
        foreach (var original in snapshot.Values.Select(v => v.ToData()))
        {
            Assert.True(original.DataEquals(parsed[original.Name]), $"Value '{original.Name}' did not round-trip.");
        }
        Assert.Contains(doc.Operations, o => o.Kind == RegFileOperationKind.CreateKey && o.KeyPath.Name == "Child");
        Assert.All(text.Split("\r\n"), line => Assert.True(line.Length <= 80, line));
    }
}
