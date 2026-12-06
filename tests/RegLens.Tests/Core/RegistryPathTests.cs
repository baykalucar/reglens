using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Tests.Core;

public class RegistryPathTests
{
    [Theory]
    [InlineData(@"HKLM\SOFTWARE\Microsoft", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft")]
    [InlineData(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft")]
    [InlineData(@"Computer\HKEY_CURRENT_USER\Software", @"HKEY_CURRENT_USER\Software")]
    [InlineData(@"Bilgisayar\HKEY_CURRENT_USER\Software", @"HKEY_CURRENT_USER\Software")]
    [InlineData(@"HKCU:\Software\Classes", @"HKEY_CURRENT_USER\Software\Classes")]
    [InlineData(@"Registry::HKEY_USERS\.DEFAULT", @"HKEY_USERS\.DEFAULT")]
    [InlineData(@"Microsoft.PowerShell.Core\Registry::HKEY_CLASSES_ROOT\.txt", @"HKEY_CLASSES_ROOT\.txt")]
    [InlineData("\"HKCC\\System\"", @"HKEY_CURRENT_CONFIG\System")]
    [InlineData("hklm/software/microsoft", @"HKEY_LOCAL_MACHINE\software\microsoft")]
    [InlineData(@"HKLM\\SOFTWARE\\\Microsoft", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft")]
    [InlineData("HKU", "HKEY_USERS")]
    public void Parse_normalizes_common_forms(string input, string expected)
    {
        var path = RegistryPath.Parse(input);
        Assert.Equal(expected, path.FullPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"HKEY_NOWHERE\Software")]
    [InlineData(@"C:\Windows\System32")]
    public void Parse_rejects_invalid_paths(string input)
    {
        Assert.False(RegistryPath.TryParse(input, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void Parse_rejects_overlong_key_names()
    {
        var input = @"HKLM\" + new string('a', 256);
        Assert.False(RegistryPath.TryParse(input, out _, out _));
    }

    [Fact]
    public void Equality_is_case_insensitive()
    {
        var a = RegistryPath.Parse(@"HKLM\Software\Microsoft");
        var b = RegistryPath.Parse(@"HKEY_LOCAL_MACHINE\SOFTWARE\MICROSOFT");
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(a.NormalizedKey, b.NormalizedKey);
    }

    [Fact]
    public void Parent_append_and_name_behave_consistently()
    {
        var path = RegistryPath.Parse(@"HKCU\Software\Microsoft\Windows");
        Assert.Equal("Windows", path.Name);
        Assert.Equal(@"HKEY_CURRENT_USER\Software\Microsoft", path.Parent!.FullPath);
        Assert.Equal(path, path.Parent!.Append("Windows"));
        Assert.Equal(@"HKCU\Software\Microsoft\Windows", path.ShortPath);
        Assert.Null(RegistryPath.Root(RegistryHive.Users).Parent);
        Assert.Equal("HKEY_USERS", RegistryPath.Root(RegistryHive.Users).Name);
    }

    [Fact]
    public void Ancestors_and_descendant_checks()
    {
        var path = RegistryPath.Parse(@"HKLM\SYSTEM\CurrentControlSet\Services");
        Assert.Equal(4, path.SelfAndAncestors().Count());
        Assert.True(path.IsSameOrDescendantOf(RegistryPath.Parse(@"HKLM\system")));
        Assert.False(path.IsSameOrDescendantOf(RegistryPath.Parse(@"HKLM\SOFTWARE")));
        Assert.False(RegistryPath.Parse(@"HKLM\SYSTEMX").IsSameOrDescendantOf(RegistryPath.Parse(@"HKLM\SYSTEM")));
    }

    [Fact]
    public void Append_rejects_backslash_in_name()
    {
        Assert.Throws<ArgumentException>(() => RegistryPath.Parse("HKCU").Append(@"a\b"));
    }

    [Fact]
    public void Address_bar_text_matches_regedit_format()
    {
        Assert.Equal(@"Computer\HKEY_CURRENT_USER\Software", RegistryPath.Parse(@"HKCU\Software").ToAddressBarText());
    }

    [Fact]
    public void Identity_cache_key_accounts_for_kind_name_type_and_view()
    {
        var path = RegistryPath.Parse(@"HKCU\Software\Test");
        var key = RegistryEntryIdentity.ForKey(path).CacheKey("22631");
        var value = RegistryEntryIdentity.ForValue(path, "Name", 4).CacheKey("22631");
        var valueOtherType = RegistryEntryIdentity.ForValue(path, "Name", 1).CacheKey("22631");
        var value32 = RegistryEntryIdentity.ForValue(path, "Name", 4, RegistryViewKind.Registry32).CacheKey("22631");
        var otherBuild = RegistryEntryIdentity.ForValue(path, "Name", 4).CacheKey("19045");
        Assert.Equal(5, new[] { key, value, valueOtherType, value32, otherBuild }.Distinct().Count());
        Assert.Equal(value, RegistryEntryIdentity.ForValue(RegistryPath.Parse(@"hkcu\software\test"), "NAME", 4).CacheKey("22631"));
        Assert.Contains(KnowledgeSchema.Version.ToString(), value);
    }

    [Fact]
    public void Address_completion_lists_matching_subkeys_keeping_typed_text()
    {
        var query = RegistryAddressCompletion.Analyze(@"Computer\HKCU\Software\mic", "Computer");
        Assert.NotNull(query);
        Assert.Equal(RegistryPath.Parse(@"HKEY_CURRENT_USER\Software"), query.Parent);
        Assert.Equal("mic", query.Prefix);

        var suggestions = RegistryAddressCompletion.Complete(query, ["Policies", "Microsoft", "Mozilla", "MICROS"]);
        Assert.Equal([@"Computer\HKCU\Software\MICROS", @"Computer\HKCU\Software\Microsoft"], suggestions);
    }

    [Fact]
    public void Address_completion_offers_root_keys_and_all_children_after_a_backslash()
    {
        var roots = RegistryAddressCompletion.Analyze("HKEY_C", "Computer")!;
        Assert.True(roots.CompletesRootKeys);
        Assert.Equal(["HKEY_CLASSES_ROOT", "HKEY_CURRENT_CONFIG", "HKEY_CURRENT_USER"],
            RegistryAddressCompletion.Complete(roots, RegistryAddressCompletion.RootKeyNames));

        var afterComputer = RegistryAddressCompletion.Analyze(@"computer\HKEY_U", "Computer")!;
        Assert.True(afterComputer.CompletesRootKeys);
        Assert.Equal([@"computer\HKEY_USERS"], RegistryAddressCompletion.Complete(afterComputer, RegistryAddressCompletion.RootKeyNames));

        var all = RegistryAddressCompletion.Analyze(@"HKLM\SOFTWARE\", "Computer")!;
        Assert.Equal("", all.Prefix);
        Assert.Equal(3, RegistryAddressCompletion.Complete(all, ["a", "b", "c"]).Count);
        Assert.Equal(2, RegistryAddressCompletion.Complete(all, ["a", "b", "c"], maxSuggestions: 2).Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(@"NotARoot\Software\x")]
    [InlineData(@"""HKCU\Software")]
    public void Address_completion_ignores_text_it_cannot_complete(string text) =>
        Assert.Null(RegistryAddressCompletion.Analyze(text, "Computer"));
}
