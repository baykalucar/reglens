using System.Text.Json;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class PackageTests : IDisposable
{
    private readonly TempDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Export_then_import_round_trips_and_records_package()
    {
        var service = new KnowledgePackageService(_db.Knowledge, _db.Knowledge);
        var file = Path.Combine(_db.Directory, "pkg.json");
        service.Export(file, new KnowledgePackageManifest { Id = "test.pkg", Name = "Test", Publisher = "Tests" },
            [Records.Key("k1", @"HKEY_CURRENT_USER\Software\A"), Records.Value("v1", @"HKEY_CURRENT_USER\Software\A", "X")]);

        var preview = service.LoadFile(file);
        Assert.Equal(2, preview.AcceptedEntries.Count);
        Assert.Empty(preview.RejectedEntries);
        Assert.Equal(2, service.Commit(preview));
        Assert.Equal("package:test.pkg", _db.Knowledge.GetById("k1")!.Provenance);
        Assert.Single(_db.Knowledge.GetPackages());
    }

    [Fact]
    public void Tampered_package_is_rejected()
    {
        var package = KnowledgePackageService.CreatePackage(new KnowledgePackageManifest { Id = "p", Name = "P" }, [Records.Key("k1", @"HKEY_CURRENT_USER\Software\A")]);
        package.Entries[0].ShortDescription = "Tampered";
        var json = JsonSerializer.Serialize(package, KnowledgeJson.Options);
        Assert.Throws<InvalidDataException>(() => KnowledgePackageService.Load(json, trusted: false));
    }

    [Fact]
    public void Untrusted_package_without_integrity_is_rejected()
    {
        var package = new KnowledgePackage { Manifest = new KnowledgePackageManifest { Id = "p", Name = "P" }, Entries = [Records.Key("k", @"HKEY_CURRENT_USER\A")] };
        var json = JsonSerializer.Serialize(package, KnowledgeJson.Options);
        Assert.Throws<InvalidDataException>(() => KnowledgePackageService.Load(json, trusted: false));
        Assert.Single(KnowledgePackageService.Load(json, trusted: true).AcceptedEntries);
    }

    [Theory]
    [InlineData("{\"manifest\":{\"format\":\"other\",\"id\":\"p\",\"name\":\"P\"},\"entries\":[]}")]
    [InlineData("{\"manifest\":{\"format\":\"reglens-knowledge-package\",\"schemaVersion\":99,\"id\":\"p\",\"name\":\"P\"},\"entries\":[]}")]
    [InlineData("not json")]
    public void Invalid_packages_are_rejected(string json) =>
        Assert.Throws<InvalidDataException>(() => KnowledgePackageService.Load(json, trusted: true));

    [Fact]
    public void Invalid_entries_are_rejected_individually_and_status_is_rederived()
    {
        var badPath = Records.Key("bad", @"NOT_A_HIVE\X");
        var badUrl = Records.Key("badurl", @"HKEY_CURRENT_USER\X");
        badUrl.Sources.Add(new KnowledgeSource { Title = "x", Url = "javascript:alert(1)", Authority = SourceAuthority.Official });
        var noDescription = Records.Key("nodesc", @"HKEY_CURRENT_USER\Y");
        noDescription.ShortDescription = null;
        var unverifiable = Records.Key("claims", @"HKEY_CURRENT_USER\Z", VerificationStatus.Verified);
        unverifiable.Sources.Clear();
        var valueWithoutName = new RegistryValueKnowledge { Id = "noname", Target = new KnowledgeTarget { Path = @"HKEY_CURRENT_USER\Q" }, ShortDescription = "d" };
        var good = Records.Key("good", @"hkcu\software\good");

        var package = KnowledgePackageService.CreatePackage(new KnowledgePackageManifest { Id = "p", Name = "P" },
            [badPath, badUrl, noDescription, unverifiable, valueWithoutName, good, Records.Key("good", @"HKEY_CURRENT_USER\Dup")]);
        var preview = KnowledgePackageService.Load(JsonSerializer.Serialize(package, KnowledgeJson.Options), trusted: false);

        Assert.Equal(["claims", "good"], preview.AcceptedEntries.Select(e => e.Id).ToArray());
        Assert.Equal(VerificationStatus.Unknown, preview.AcceptedEntries[0].Verification.Status);
        Assert.Equal(@"HKEY_CURRENT_USER\software\good", preview.AcceptedEntries[1].Target.Path);
        Assert.Equal(5, preview.RejectedEntries.Count);
        Assert.Contains(preview.RejectedEntries, r => r.Id == "good" && r.Reason.Contains("Duplicate"));
    }

    [Fact]
    public void Embedded_seed_packages_are_valid_and_install_once()
    {
        var previews = SeedKnowledge.LoadEmbedded();
        Assert.True(previews.Count >= 5);
        foreach (var preview in previews)
        {
            Assert.Empty(preview.RejectedEntries.Select(r => $"{r.Id}: {r.Reason}"));
            // Curated entries must not lose their claimed status: claims must be backed by evidence.
            Assert.Empty(preview.Notices);
            Assert.Equal(preview.Package.Manifest.EntryCount, preview.Package.Entries.Count);
        }

        var seed = new SeedKnowledge(_db.Knowledge, _db.Knowledge);
        Assert.Equal(previews.Count, seed.EnsureInstalled());
        Assert.Equal(0, seed.EnsureInstalled());

        var ids = previews.SelectMany(p => p.AcceptedEntries).Select(e => e.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(ids.Count, _db.Knowledge.GetStatistics().TotalEntries);
    }

    [Fact]
    public void Seed_resolves_the_specification_examples()
    {
        new SeedKnowledge(_db.Knowledge, _db.Knowledge).EnsureInstalled();
        var resolver = new KnowledgeResolver(_db.Knowledge, new FixedVersion(22631));

        var hide = resolver.Resolve(RegistryEntryIdentity.ForValue(
            RegistryPath.Parse(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"), "HideFileExt", (uint)RegValueType.DWord));
        var hideRecord = Assert.IsType<RegistryValueKnowledge>(hide.Record);
        Assert.Equal(["0", "1"], hideRecord.SupportedValues.Select(v => v.Value).ToArray());

        var run = resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Run")));
        Assert.Equal(VerificationStatus.Verified, run.EffectiveStatus);
        Assert.Contains("does not uninstall", run.Record!.ModificationImpact);

        var start = resolver.Resolve(RegistryEntryIdentity.ForValue(
            RegistryPath.Parse(@"HKLM\SYSTEM\ControlSet001\Services\Spooler"), "Start", (uint)RegValueType.DWord));
        Assert.Equal(KnowledgeMatchType.Pattern, start.MatchType);
        Assert.Equal(5, ((RegistryValueKnowledge)start.Record!).SupportedValues.Count);

        var runEntry = resolver.Resolve(RegistryEntryIdentity.ForValue(
            RegistryPath.Parse(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run"), "OneDrive", (uint)RegValueType.String));
        Assert.Equal("startup.run.value.hkcu", runEntry.Record!.Id);

        foreach (var path in new[] { "HKCR", "HKCU", "HKLM", "HKU", "HKCC" })
        {
            Assert.True(resolver.Resolve(RegistryEntryIdentity.ForKey(RegistryPath.Parse(path))).HasKnowledge, path);
        }
    }

    [Fact]
    public void Packages_never_replace_knowledge_from_other_sources()
    {
        var verified = Records.Value("shared.id", @"HKEY_CURRENT_USER\Software\A", "X");
        verified.Provenance = "admx:test";
        _db.Knowledge.Upsert(verified, "test");
        var service = new KnowledgePackageService(_db.Knowledge, _db.Knowledge);
        var imposter = Records.Value("shared.id", @"HKEY_CURRENT_USER\Software\A", "X");
        imposter.ShortDescription = "Replaced";
        var package = KnowledgePackageService.CreatePackage(new KnowledgePackageManifest { Id = "other", Name = "Other" },
            [imposter, Records.Key("fresh.id", @"HKEY_CURRENT_USER\Software\B")]);
        var preview = KnowledgePackageService.Load(JsonSerializer.Serialize(package, KnowledgeJson.Options), trusted: false);

        Assert.Equal(["shared.id"], service.FindConflicts(preview));
        Assert.Equal(1, service.Commit(preview));
        Assert.Equal("Value shared.id", _db.Knowledge.GetById("shared.id")!.ShortDescription);
        Assert.NotNull(_db.Knowledge.GetById("fresh.id"));

        // Re-importing the same package replaces only its own entries.
        Assert.Empty(service.FindConflicts(KnowledgePackageService.Load(JsonSerializer.Serialize(
            KnowledgePackageService.CreatePackage(new KnowledgePackageManifest { Id = "other", Name = "Other" }, [Records.Key("fresh.id", @"HKEY_CURRENT_USER\Software\B")]),
            KnowledgeJson.Options), trusted: false)));
    }
}
