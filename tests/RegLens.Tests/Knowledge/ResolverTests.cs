using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class ResolverTests : IDisposable
{
    private readonly TempDatabase _db = new();

    public void Dispose() => _db.Dispose();

    private KnowledgeResolver Resolver(int? build = 22631) => new(_db.Knowledge, new FixedVersion(build));

    private static RegistryEntryIdentity Value(string path, string name, RegValueType type = RegValueType.DWord) =>
        RegistryEntryIdentity.ForValue(RegistryPath.Parse(path), name, (uint)type);

    [Fact]
    public void Exact_match_wins_and_is_cached_until_repository_changes()
    {
        _db.Knowledge.Upsert(Records.Value("v1", @"HKEY_CURRENT_USER\Software\A", "X"), "test");
        var resolver = Resolver();
        var result = resolver.Resolve(Value(@"HKCU\Software\A", "x"));
        Assert.Equal("v1", result.Record!.Id);
        Assert.Equal(KnowledgeMatchType.Exact, result.MatchType);
        Assert.Same(result, resolver.Resolve(Value(@"HKCU\Software\A", "x")));

        _db.Knowledge.Upsert(Records.Value("v2", @"HKEY_CURRENT_USER\Software\B", "X"), "test");
        Assert.NotSame(result, resolver.Resolve(Value(@"HKCU\Software\A", "x")));
    }

    [Fact]
    public void Verified_pattern_beats_ai_inferred_exact()
    {
        _db.Knowledge.UpsertMany(
        [
            Records.Value("ai", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler", "Start", VerificationStatus.AIInferred, origin: KnowledgeOrigin.AI),
            Records.Value("pattern", @"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\{ServiceName}", "Start", pattern: true, types: "REG_DWORD"),
        ], "test");

        var result = Resolver().Resolve(Value(@"HKLM\SYSTEM\CurrentControlSet\Services\Spooler", "Start"));
        Assert.Equal("pattern", result.Record!.Id);
        Assert.Equal(KnowledgeMatchType.Pattern, result.MatchType);
        Assert.Contains(result.Alternatives, a => a.Record.Id == "ai");
    }

    [Fact]
    public void Exact_verified_beats_verified_pattern_and_specific_pattern_beats_generic()
    {
        _db.Knowledge.UpsertMany(
        [
            Records.Key("generic", @"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\{ServiceName}", pattern: true),
            Records.Key("specific", @"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\Tcpip", pattern: true),
            Records.Key("exact", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\Spooler"),
        ], "test");

        var resolver = Resolver();
        Assert.Equal("exact", resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SYSTEM\CurrentControlSet\Services\Spooler"))).Record!.Id);
        Assert.Equal("specific", resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SYSTEM\CurrentControlSet\Services\Tcpip"))).Record!.Id);
        Assert.Equal("generic", resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SYSTEM\ControlSet001\Services\W32Time"))).Record!.Id);
    }

    [Fact]
    public void Pattern_value_type_constraints_prevent_misleading_matches()
    {
        _db.Knowledge.Upsert(Records.Value("start", @"HKEY_LOCAL_MACHINE\SYSTEM\{ControlSet}\Services\{ServiceName}", "Start", pattern: true, types: "REG_DWORD"), "test");
        var resolver = Resolver();
        Assert.False(resolver.Resolve(Value(@"HKLM\SYSTEM\CurrentControlSet\Services\X", "Start", RegValueType.String)).HasKnowledge);
        Assert.True(resolver.Resolve(Value(@"HKLM\SYSTEM\CurrentControlSet\Services\X", "Start", RegValueType.DWord)).HasKnowledge);
    }

    [Fact]
    public void Exact_type_mismatch_is_a_warning()
    {
        _db.Knowledge.Upsert(Records.Value("v", @"HKEY_CURRENT_USER\Software\A", "X", types: "REG_DWORD"), "test");
        var result = Resolver().Resolve(Value(@"HKCU\Software\A", "X", RegValueType.String));
        Assert.True(result.HasKnowledge);
        Assert.Contains(result.Warnings, w => w.Contains("documented type"));
    }

    [Fact]
    public void Pattern_exceptions_are_honoured()
    {
        var record = Records.Key("p", @"HKEY_CURRENT_USER\Software\{Vendor}", pattern: true);
        record.Target.Exceptions.Add(@"HKEY_CURRENT_USER\Software\Classes");
        _db.Knowledge.Upsert(record, "test");
        var resolver = Resolver();
        Assert.True(resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKCU\Software\Contoso"))).HasKnowledge);
        Assert.False(resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKCU\Software\Classes"))).HasKnowledge);
    }

    [Fact]
    public void Alias_resolution_reports_its_origin()
    {
        _db.Knowledge.Upsert(Records.Key("run", @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run"), "test");
        var result = Resolver().Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run")));
        Assert.Equal(KnowledgeMatchType.Alias, result.MatchType);
        Assert.Contains("WOW64", result.Primary!.MatchNote);
        Assert.DoesNotContain(result.Warnings, w => w.Contains("WOW64"));
    }

    [Fact]
    public void Unknown_entries_get_labelled_parent_context_not_a_description()
    {
        _db.Knowledge.Upsert(Records.Key("services", @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services"), "test");
        var resolver = Resolver();

        var key = resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SYSTEM\CurrentControlSet\Services\Foo\Parameters")));
        Assert.False(key.HasKnowledge);
        Assert.Equal(VerificationStatus.Unknown, key.EffectiveStatus);
        Assert.Equal("services", key.Inherited!.Record.Id);
        Assert.Equal(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", key.Inherited.AncestorPath.FullPath);

        var value = resolver.Resolve(Value(@"HKLM\SYSTEM\CurrentControlSet\Services", "Unknown"));
        Assert.False(value.HasKnowledge);
        Assert.Equal("services", value.Inherited!.Record.Id);
    }

    [Fact]
    public void Incompatible_knowledge_is_ranked_last_and_flagged()
    {
        var newer = Records.Value("win11", @"HKEY_CURRENT_USER\Software\A", "X");
        newer.Compatibility.MinWindowsBuild = 22000;
        _db.Knowledge.Upsert(newer, "test");

        var onWin10 = Resolver(19045).Resolve(Value(@"HKCU\Software\A", "X"));
        Assert.Equal(CompatibilityStatus.Incompatible, onWin10.Compatibility);
        Assert.Contains(onWin10.Warnings, w => w.Contains("different Windows version"));

        var other = Records.Value("generic", @"HKEY_CURRENT_USER\Software\A", "X", VerificationStatus.AIInferred, origin: KnowledgeOrigin.AI);
        _db.Knowledge.Upsert(other, "test");
        Assert.Equal("generic", Resolver(19045).Resolve(Value(@"HKCU\Software\A", "X")).Record!.Id);
        Assert.Equal("win11", Resolver(22631).Resolve(Value(@"HKCU\Software\A", "X")).Record!.Id);
    }

    [Fact]
    public void Conflicting_verified_sources_are_reported()
    {
        var a = Records.Value("a", @"HKEY_CURRENT_USER\Software\A", "X");
        a.SupportedValues = [new SupportedValueDefinition { Value = "0", Meaning = "Off" }, new SupportedValueDefinition { Value = "1", Meaning = "On" }];
        var b = Records.Value("b", @"HKEY_CURRENT_USER\Software\A", "X");
        b.SupportedValues = [new SupportedValueDefinition { Value = "0x0", Meaning = "Off" }, new SupportedValueDefinition { Value = "2", Meaning = "On" }];
        var c = Records.Value("c", @"HKEY_CURRENT_USER\Software\B", "X");
        c.SupportedValues = [new SupportedValueDefinition { Value = "0", Meaning = "Off" }];
        var d = Records.Value("d", @"HKEY_CURRENT_USER\Software\B", "X");
        d.SupportedValues = [new SupportedValueDefinition { Value = "0x0", Meaning = "Disabled" }];
        _db.Knowledge.UpsertMany([a, b, c, d], "test");

        var conflicting = Resolver().Resolve(Value(@"HKCU\Software\A", "X"));
        Assert.True(conflicting.IsConflicting);
        Assert.Equal(VerificationStatus.Conflicting, conflicting.EffectiveStatus);
        Assert.False(Resolver().Resolve(Value(@"HKCU\Software\B", "X")).IsConflicting);
    }

    [Fact]
    public void View_constraints_apply()
    {
        var record = Records.Key("v32", @"HKEY_LOCAL_MACHINE\SOFTWARE\Contoso");
        record.Target.View = RegistryViewKind.Registry32;
        _db.Knowledge.Upsert(record, "test");
        var resolver = Resolver();
        Assert.False(resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SOFTWARE\Contoso"), RegistryViewKind.Registry64)).HasKnowledge);
        Assert.True(resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SOFTWARE\Contoso"), RegistryViewKind.Registry32)).HasKnowledge);
    }

    [Fact]
    public void Default_value_and_named_value_are_distinct()
    {
        _db.Knowledge.Upsert(Records.Value("def", @"HKEY_CLASSES_ROOT\{Ext}", "", pattern: true), "test");
        var resolver = Resolver();
        Assert.True(resolver.Resolve(Value(@"HKCR\.txt", "", RegValueType.String)).HasKnowledge);
        Assert.False(resolver.Resolve(Value(@"HKCR\.txt", "Other", RegValueType.String)).HasKnowledge);
    }
}
