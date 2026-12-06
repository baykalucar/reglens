using System.Globalization;
using System.Text;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Documentation;
using RegLens.Knowledge;

namespace RegLens.Tests.Documentation;

public sealed class AdmxTests : IDisposable
{
    private const string Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";

    private const string BaseAdmx = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <policyDefinitions revision="1.0" schemaVersion="1.0" xmlns="{Ns}">
          <policyNamespaces><target prefix="windows" namespace="Microsoft.Policies.Windows" /></policyNamespaces>
          <resources minRequiredRevision="1.0" />
          <supportedOn><definitions><definition name="SUPPORTED_Win10" displayName="$(string.SUPPORTED_Win10)" /></definitions></supportedOn>
          <categories><category name="WindowsComponents" displayName="$(string.WindowsComponents)" /></categories>
        </policyDefinitions>
        """;

    private const string BaseAdml = """
        <?xml version="1.0" encoding="utf-8"?>
        <policyDefinitionResources revision="1.0" schemaVersion="1.0" xmlns="http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions">
          <displayName /><description />
          <resources><stringTable>
            <string id="SUPPORTED_Win10">At least Windows 10</string>
            <string id="WindowsComponents">Windows Components</string>
          </stringTable></resources>
        </policyDefinitionResources>
        """;

    private const string ContosoAdmx = $"""
        <?xml version="1.0" encoding="utf-8"?>
        <policyDefinitions revision="1.0" schemaVersion="1.0" xmlns="{Ns}">
          <policyNamespaces>
            <target prefix="contoso" namespace="Microsoft.Policies.Contoso" />
            <using prefix="windows" namespace="Microsoft.Policies.Windows" />
          </policyNamespaces>
          <resources minRequiredRevision="1.0" />
          <categories><category name="Contoso" displayName="$(string.Contoso)"><parentCategory ref="windows:WindowsComponents" /></category></categories>
          <policies>
            <policy name="Updates" class="Machine" displayName="$(string.Updates)" explainText="$(string.Updates_Help)" presentation="$(presentation.Updates)"
                    key="Software\Policies\Contoso\Updates" valueName="NoUpdates">
              <parentCategory ref="Contoso" />
              <supportedOn ref="windows:SUPPORTED_Win10" />
              <enabledValue><decimal value="0" /></enabledValue>
              <disabledValue><decimal value="1" /></disabledValue>
              <elements>
                <enum id="Mode" valueName="Mode" required="true">
                  <item displayName="$(string.ModeNotify)"><value><decimal value="2" /></value></item>
                  <item displayName="$(string.ModeAuto)"><value><decimal value="4" /></value></item>
                </enum>
                <boolean id="Maintenance" valueName="UseMaintenance" />
                <decimal id="Delay" valueName="DelayDays" minValue="0" maxValue="30" />
                <text id="Server" valueName="Server" expandable="true" />
                <list id="Hosts" key="Software\Policies\Contoso\Updates\Hosts" valuePrefix="" />
              </elements>
            </policy>
            <policy name="Banner" class="Both" displayName="$(string.Banner)" key="Software\Policies\Contoso\UI">
              <parentCategory ref="Contoso" />
              <enabledList><item valueName="ShowBanner"><value><decimal value="1" /></value></item></enabledList>
              <disabledList><item valueName="ShowBanner"><value><delete /></value></item></disabledList>
            </policy>
          </policies>
        </policyDefinitions>
        """;

    private const string ContosoAdml = """
        <?xml version="1.0" encoding="utf-8"?>
        <policyDefinitionResources revision="1.0" schemaVersion="1.0" xmlns="http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions">
          <displayName /><description />
          <resources>
            <stringTable>
              <string id="Contoso">Contoso Updates</string>
              <string id="Updates">Configure Contoso updates</string>
              <string id="Updates_Help">Controls how Contoso updates are installed.</string>
              <string id="ModeNotify">Notify before download</string>
              <string id="ModeAuto">Install automatically</string>
              <string id="Banner">Show the banner</string>
            </stringTable>
            <presentationTable>
              <presentation id="Updates">
                <dropdownList refId="Mode">Update mode:</dropdownList>
                <checkBox refId="Maintenance">Install during maintenance</checkBox>
                <decimalTextBox refId="Delay">Delay (days)</decimalTextBox>
                <textBox refId="Server"><label>Update server:</label></textBox>
                <listBox refId="Hosts">Allowed hosts</listBox>
              </presentation>
            </presentationTable>
          </resources>
        </policyDefinitionResources>
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "RegLensAdmxTests", Guid.NewGuid().ToString("N"));
    private readonly TempDatabase _db = new();

    public AdmxTests()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "en-US"));
        File.WriteAllText(Path.Combine(_dir, "Windows.admx"), BaseAdmx);
        File.WriteAllText(Path.Combine(_dir, "en-US", "Windows.adml"), BaseAdml);
        File.WriteAllText(Path.Combine(_dir, "Contoso.admx"), ContosoAdmx);
        File.WriteAllText(Path.Combine(_dir, "en-US", "Contoso.adml"), ContosoAdml);
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            Directory.Delete(_dir, true);
        }
        catch (IOException)
        {
        }
    }

    private List<KnowledgeRecord> Generate()
    {
        var context = new AdmxContext();
        var windows = AdmxParser.ParseAdmxFile(Path.Combine(_dir, "Windows.admx"));
        context.Add(windows, AdmxParser.ParseAdmlFile(Path.Combine(_dir, "en-US", "Windows.adml"), "en-US"));
        var contoso = AdmxParser.ParseAdmxFile(Path.Combine(_dir, "Contoso.admx"));
        var adml = AdmxParser.ParseAdmlFile(Path.Combine(_dir, "en-US", "Contoso.adml"), "en-US");
        context.Add(contoso, adml);
        return AdmxKnowledgeGenerator.Generate(contoso, adml, context);
    }

    private static RegistryValueKnowledge Value(List<KnowledgeRecord> records, string key, string valueName) =>
        records.OfType<RegistryValueKnowledge>().Single(r => r.Target.Path.Equals(key, StringComparison.OrdinalIgnoreCase) && r.Target.ValueName == valueName);

    [Fact]
    public void Parses_policies_elements_and_presentation_labels()
    {
        var file = AdmxParser.ParseAdmxFile(Path.Combine(_dir, "Contoso.admx"));
        Assert.Equal("Microsoft.Policies.Contoso", file.TargetNamespace);
        var policy = Assert.Single(file.Policies, p => p.Name == "Updates");
        Assert.Equal(AdmxPolicyClass.Machine, policy.Class);
        Assert.Equal(new AdmxValue(AdmxValueKind.Decimal, "0"), policy.EnabledValue);
        Assert.Equal(5, policy.Elements.Count);
        Assert.Equal(30, policy.Elements.Single(e => e.Id == "Delay").MaxValue);

        var adml = AdmxParser.ParseAdmlFile(Path.Combine(_dir, "en-US", "Contoso.adml"), "en-US");
        Assert.Equal("Update server", adml.ResolveLabel("$(presentation.Updates)", "Server"));
        Assert.Equal("Update mode", adml.ResolveLabel("$(presentation.Updates)", "Mode"));
        Assert.Null(adml.ResolveString("$(string.Missing)"));
    }

    [Fact]
    public void Rejects_documents_with_a_dtd()
    {
        var xml = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e \"boom\">]><policyDefinitions xmlns=\"" + Ns + "\">&e;</policyDefinitions>";
        Assert.Throws<AdmxParseException>(() => AdmxParser.ParseAdmx(new MemoryStream(Encoding.UTF8.GetBytes(xml)), "evil.admx"));
    }

    [Fact]
    public void Generates_the_policy_value_with_states_category_and_support()
    {
        var records = Generate();
        var main = Value(records, @"HKEY_LOCAL_MACHINE\Software\Policies\Contoso\Updates", "NoUpdates");
        Assert.Equal("Configure Contoso updates", main.Title);
        Assert.Equal("Controls how Contoso updates are installed.", main.PlainLanguageDescription);
        Assert.Contains(main.SupportedValues, v => v.Value == "0" && v.Meaning == "Policy enabled");
        Assert.Contains(main.SupportedValues, v => v.Value == "1" && v.Meaning == "Policy disabled");
        Assert.Equal(["REG_DWORD"], main.Target.ValueTypes);
        Assert.Equal("Group Policy > Windows Components > Contoso Updates", main.Category);
        Assert.Equal("At least Windows 10", main.Compatibility.WindowsVersions);
        Assert.Equal("Computer Configuration > Administrative Templates > Windows Components > Contoso Updates > Configure Contoso updates", main.Technical.GroupPolicy);
        Assert.Equal(KnowledgeOrigin.AdministrativeTemplate, main.Origin);
        Assert.Equal(VerificationStatus.Verified, main.Verification.Status);
        Assert.Equal(SourceAuthority.Official, Assert.Single(main.Sources).Authority);
    }

    [Fact]
    public void Generates_element_records_without_inventing_boolean_data()
    {
        var records = Generate();
        const string key = @"HKEY_LOCAL_MACHINE\Software\Policies\Contoso\Updates";

        var mode = Value(records, key, "Mode");
        Assert.Equal(ValueInterpretation.Enumeration, mode.Interpretation);
        Assert.Contains(mode.SupportedValues, v => v.Value == "4" && v.Meaning == "Install automatically");
        Assert.Contains("Required", mode.Constraints);

        var maintenance = Value(records, key, "UseMaintenance");
        Assert.Equal(ValueInterpretation.Boolean, maintenance.Interpretation);
        Assert.Empty(maintenance.SupportedValues);
        Assert.Contains("does not state", maintenance.Constraints);

        var delay = Value(records, key, "DelayDays");
        Assert.Equal((0L, 30L), (delay.MinValue!.Value, delay.MaxValue!.Value));
        Assert.Equal("Configure Contoso updates: Delay (days)", delay.Title);

        var server = Value(records, key, "Server");
        Assert.Equal(["REG_EXPAND_SZ"], server.Target.ValueTypes);

        Assert.Contains(records.OfType<RegistryKeyKnowledge>(), r => r.Target.Path.EndsWith(@"Updates\Hosts", StringComparison.Ordinal) && r.Title!.Contains("Allowed hosts"));
    }

    [Fact]
    public void Both_class_policies_produce_machine_and_user_records_and_lists_merge_states()
    {
        var records = Generate();
        foreach (var hive in new[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER" })
        {
            var banner = Value(records, hive + @"\Software\Policies\Contoso\UI", "ShowBanner");
            Assert.Contains(banner.SupportedValues, v => v.Value == "1" && v.Meaning == "Written when the policy is enabled");
            Assert.Contains("value is deleted", banner.Constraints);
        }
        var keyRecord = records.OfType<RegistryKeyKnowledge>().Single(r => r.Target.Path == @"HKEY_LOCAL_MACHINE\Software\Policies\Contoso\Updates");
        Assert.Contains("NoUpdates", keyRecord.CommonValues);
    }

    [Fact]
    public void Generated_records_are_valid_and_uniquely_identified()
    {
        var records = Generate();
        Assert.All(records, r => Assert.Empty(KnowledgeRecordValidator.Validate(r)));
        Assert.Equal(records.Count, records.Select(r => r.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Language_fallback_uses_parent_then_en_us()
    {
        Assert.Equal(["tr-TR", "tr", "en-US"], AdmxIngestionService.LanguageCandidates(new CultureInfo("tr-TR")));
        var found = AdmxIngestionService.FindAdml(Path.Combine(_dir, "Contoso.admx"), new CultureInfo("tr-TR"));
        Assert.Equal("en-US", found!.Value.Language);
    }

    [Fact]
    public void Ingestion_is_incremental_and_removes_deleted_templates()
    {
        var service = new AdmxIngestionService(_db.Knowledge, KnowledgeRecordValidator.Validate);
        var first = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(2, first.FilesIngested);
        Assert.True(first.RecordsWritten > 5);
        Assert.Empty(first.Errors);

        var second = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(0, second.FilesIngested);
        Assert.Equal(2, second.FilesUnchanged);

        File.WriteAllText(Path.Combine(_dir, "Contoso.admx"), ContosoAdmx.Replace("Contoso\\UI", "Contoso\\UI2", StringComparison.Ordinal));
        var third = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(1, third.FilesIngested);
        Assert.Empty(_db.Knowledge.GetExact(@"HKEY_LOCAL_MACHINE\SOFTWARE\POLICIES\CONTOSO\UI", KnowledgeEntryKind.Value, "SHOWBANNER"));
        Assert.NotEmpty(_db.Knowledge.GetExact(@"HKEY_LOCAL_MACHINE\SOFTWARE\POLICIES\CONTOSO\UI2", KnowledgeEntryKind.Value, "SHOWBANNER"));

        File.Delete(Path.Combine(_dir, "Contoso.admx"));
        var fourth = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(1, fourth.FilesRemoved);
        Assert.DoesNotContain(_db.Knowledge.GetAll(KnowledgeOrigin.AdministrativeTemplate), r => r.Target.Path.Contains("Contoso", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Changing_a_declaring_template_reindexes_the_templates_that_use_it()
    {
        var service = new AdmxIngestionService(_db.Knowledge, KnowledgeRecordValidator.Validate);
        service.Ingest([_dir], new CultureInfo("en-US"));
        RegistryValueKnowledge Main() => _db.Knowledge.GetExact(@"HKEY_LOCAL_MACHINE\SOFTWARE\POLICIES\CONTOSO\UPDATES", KnowledgeEntryKind.Value, "NOUPDATES")
            .OfType<RegistryValueKnowledge>().Single();
        Assert.Equal("At least Windows 10", Main().Compatibility.WindowsVersions);

        // Only Windows.adml changes; Contoso.admx uses its supportedOn and category texts.
        File.WriteAllText(Path.Combine(_dir, "en-US", "Windows.adml"), BaseAdml
            .Replace("At least Windows 10", "At least Windows 10 version 1809", StringComparison.Ordinal)
            .Replace(">Windows Components<", ">Windows Components (renamed)<", StringComparison.Ordinal));
        var summary = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(2, summary.FilesIngested);
        Assert.Equal("At least Windows 10 version 1809", Main().Compatibility.WindowsVersions);
        Assert.Equal("Group Policy > Windows Components (renamed) > Contoso Updates", Main().Category);

        // Removing the declaring template re-indexes its users without the shared texts.
        File.Delete(Path.Combine(_dir, "Windows.admx"));
        var removal = service.Ingest([_dir], new CultureInfo("en-US"));
        Assert.Equal(1, removal.FilesRemoved);
        Assert.Equal(1, removal.FilesIngested);
        Assert.DoesNotContain("1809", Main().Compatibility.WindowsVersions ?? string.Empty);

        // Nothing changed: nothing is re-indexed, even though a referenced namespace is missing.
        Assert.Equal(0, service.Ingest([_dir], new CultureInfo("en-US")).FilesIngested);
    }

    [Fact]
    public void Curated_verified_knowledge_outranks_template_knowledge_without_conflict()
    {
        new AdmxIngestionService(_db.Knowledge, KnowledgeRecordValidator.Validate).Ingest([_dir], new CultureInfo("en-US"));
        var curated = Records.Value("curated.noupdates", @"HKEY_LOCAL_MACHINE\Software\Policies\Contoso\{Name}", "NoUpdates", pattern: true);
        curated.SupportedValues.Add(new SupportedValueDefinition { Value = "5", Meaning = "Something else" });
        _db.Knowledge.Upsert(curated, "test");

        var result = new KnowledgeResolver(_db.Knowledge, new FixedVersion(26100)).Resolve(
            RegistryEntryIdentity.ForValue(RegistryPath.Parse(@"HKLM\Software\Policies\Contoso\Updates"), "NoUpdates", 4));
        Assert.Equal("curated.noupdates", result.Record!.Id);
        Assert.False(result.IsConflicting);
        Assert.Contains(result.Alternatives, a => a.Record.Origin == KnowledgeOrigin.AdministrativeTemplate);
    }

    [Fact]
    public void Real_windows_update_template_maps_auto_update_policy()
    {
        var admx = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PolicyDefinitions", "WindowsUpdate.admx");
        if (!File.Exists(admx)) return; // Not available on this machine.
        var adml = AdmxIngestionService.FindAdml(admx, new CultureInfo("en-US"));
        var file = AdmxParser.ParseAdmxFile(admx);
        var resources = adml is { } a ? AdmxParser.ParseAdmlFile(a.Path, a.Language) : AdmlResources.Empty;
        var context = new AdmxContext();
        context.Add(file, resources);
        var records = AdmxKnowledgeGenerator.Generate(file, resources, context);

        var noAutoUpdate = records.OfType<RegistryValueKnowledge>().FirstOrDefault(r =>
            r.Target.Path.Equals(@"HKEY_LOCAL_MACHINE\Software\Policies\Microsoft\Windows\WindowsUpdate\AU", StringComparison.OrdinalIgnoreCase) &&
            r.Target.ValueName == "NoAutoUpdate" && r.Id.Contains("autoupdatecfg", StringComparison.Ordinal));
        Assert.NotNull(noAutoUpdate);
        Assert.Contains(noAutoUpdate.SupportedValues, v => v.Value == "0" && v.Meaning == "Policy enabled");
        Assert.Contains(noAutoUpdate.SupportedValues, v => v.Value == "1" && v.Meaning == "Policy disabled");
        Assert.All(records, r => Assert.Empty(KnowledgeRecordValidator.Validate(r)));
    }
}
