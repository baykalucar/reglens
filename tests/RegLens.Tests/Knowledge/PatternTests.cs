using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class PatternTests
{
    private static RegistryPath P(string s) => RegistryPath.Parse(s);

    [Fact]
    public void Single_parameter_matches_exactly_one_segment()
    {
        var pattern = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\{ServiceName}");
        var captures = pattern.Match(P(@"HKLM\SYSTEM\CurrentControlSet\Services\Spooler"));
        Assert.NotNull(captures);
        Assert.Equal("Spooler", captures!["ServiceName"]);
        Assert.False(pattern.IsMatch(P(@"HKLM\SYSTEM\CurrentControlSet\Services")));
        Assert.False(pattern.IsMatch(P(@"HKLM\SYSTEM\CurrentControlSet\Services\Spooler\Parameters")));
        Assert.False(pattern.IsMatch(P(@"HKCU\SYSTEM\CurrentControlSet\Services\Spooler")));
    }

    [Fact]
    public void Macros_and_constraints_have_explicit_boundaries()
    {
        var pattern = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\{ServiceName}");
        Assert.True(pattern.IsMatch(P(@"HKLM\SYSTEM\ControlSet001\Services\X")));
        Assert.True(pattern.IsMatch(P(@"HKLM\SYSTEM\CurrentControlSet\Services\X")));
        Assert.False(pattern.IsMatch(P(@"HKLM\SYSTEM\ControlSet01\Services\X")));
        Assert.False(pattern.IsMatch(P(@"HKLM\SYSTEM\MyCurrentControlSetX\Services\X")));

        var ext = KnowledgePattern.Compile(@"HKEY_CLASSES_ROOT\{Ext}");
        Assert.True(ext.IsMatch(P(@"HKCR\.txt")));
        Assert.False(ext.IsMatch(P(@"HKCR\txtfile")));
        Assert.False(ext.IsMatch(P(@"HKCR\.a.b")));

        var guid = KnowledgePattern.Compile(@"HKEY_CLASSES_ROOT\CLSID\{GUID}");
        Assert.True(guid.IsMatch(P(@"HKCR\CLSID\{00021401-0000-0000-C000-000000000046}")));
        Assert.False(guid.IsMatch(P(@"HKCR\CLSID\00021401-0000-0000-C000-000000000046")));

        var regex = KnowledgePattern.Compile(@"HKEY_USERS\{X:S-1-\d+(-\d+)+_Classes}");
        Assert.True(regex.IsMatch(P(@"HKU\S-1-5-21-1-2-3-1001_Classes")));
        Assert.False(regex.IsMatch(P(@"HKU\S-1-5-21-1-2-3-1001")));
    }

    [Fact]
    public void Multi_segment_parameter_backtracks()
    {
        var pattern = KnowledgePattern.Compile(@"HKEY_CURRENT_USER\Software\{Path*}\Settings");
        var captures = pattern.Match(P(@"HKCU\Software\Contoso\App\v2\Settings"));
        Assert.Equal(@"Contoso\App\v2", captures!["Path"]);
        Assert.False(pattern.IsMatch(P(@"HKCU\Software\Settings")));
    }

    [Fact]
    public void Regex_segments_may_contain_backslashes()
    {
        var pattern = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\{CS:ControlSet\d{3}}");
        Assert.True(pattern.IsMatch(P(@"HKLM\SYSTEM\ControlSet002")));
    }

    [Fact]
    public void Specificity_prefers_literal_segments()
    {
        var generic = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\{ServiceName}");
        var specific = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\Tcpip");
        var multi = KnowledgePattern.Compile(@"HKEY_LOCAL_MACHINE\SYSTEM\{Rest*}");
        Assert.True(specific.Specificity > generic.Specificity);
        Assert.True(generic.Specificity > multi.Specificity);
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"SOFTWARE\Microsoft")]
    [InlineData(@"HKEY_LOCAL_MACHINE\{bad name}")]
    [InlineData(@"HKEY_LOCAL_MACHINE\prefix{X}")]
    [InlineData(@"HKEY_LOCAL_MACHINE\{X:[unclosed}")]
    public void Invalid_patterns_are_rejected(string pattern) =>
        Assert.False(KnowledgePattern.TryCompile(pattern, out _, out _));

    [Theory]
    [InlineData("Start", "Start", true)]
    [InlineData("Start", "start", true)]
    [InlineData("Start", "StartX", false)]
    [InlineData("{Any}", "Whatever", true)]
    [InlineData("{N:.+}", "", false)]
    [InlineData("{N:.+}", "x", true)]
    [InlineData(null, "x", false)]
    public void Value_name_patterns(string? pattern, string name, bool expected) =>
        Assert.Equal(expected, KnowledgePattern.ValueNameMatches(pattern, name));

    [Fact]
    public void Aliases_cover_wow64_user_hives_classes_and_control_sets()
    {
        string[] Candidates(string path) => KnowledgePathAliases.GetCandidates(P(path)).Select(a => a.Path.FullPath).ToArray();

        Assert.Contains(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run",
            Candidates(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run"));
        Assert.Contains(@"HKEY_CURRENT_USER\Software\Microsoft",
            Candidates(@"HKU\S-1-5-21-1-2-3-1001\Software\Microsoft"));
        Assert.Contains(@"HKEY_CURRENT_USER\Software\Classes\.txt",
            Candidates(@"HKU\S-1-5-21-1-2-3-1001_Classes\.txt"));
        Assert.Contains(@"HKEY_CLASSES_ROOT\.txt", Candidates(@"HKU\S-1-5-21-1-2-3-1001_Classes\.txt"));
        Assert.Contains(@"HKEY_CLASSES_ROOT\CLSID", Candidates(@"HKLM\SOFTWARE\Classes\CLSID"));
        Assert.Contains(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", Candidates(@"HKLM\SYSTEM\ControlSet001\Services"));
        Assert.Single(Candidates(@"HKCU\Software\Contoso"));
    }
}
