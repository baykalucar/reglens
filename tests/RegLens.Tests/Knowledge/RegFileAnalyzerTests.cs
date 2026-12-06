using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class RegFileAnalyzerTests
{
    /// <summary>In-memory registry: key path -> values. Keys under "Denied" throw access denied.</summary>
    private sealed class FakeReader : IRegistryReader
    {
        public Dictionary<string, List<RegistryValueData>> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);

        private void Guard(RegistryPath path)
        {
            if (path.FullPath.Contains("Denied", StringComparison.OrdinalIgnoreCase))
                throw new RegistryOperationException(RegistryErrorKind.AccessDenied, "denied");
        }

        public bool KeyExists(RegistryPath path, RegistryViewKind view)
        {
            Guard(path);
            return path.IsHiveRoot || Keys.ContainsKey(path.FullPath);
        }

        public RegistryValueData? GetValue(RegistryPath path, string valueName, RegistryViewKind view)
        {
            Guard(path);
            return Keys.TryGetValue(path.FullPath, out var values)
                ? values.FirstOrDefault(v => string.Equals(v.Name, valueName, StringComparison.OrdinalIgnoreCase))
                : null;
        }

        public RegistryKeyInfo GetKeyInfo(RegistryPath path, RegistryViewKind view) => new(KeyExists(path, view), false, 0, 0, null);
        public IReadOnlyList<string> GetSubKeyNames(RegistryPath path, RegistryViewKind view) => [];
        public IReadOnlyList<RegistryValueData> GetValues(RegistryPath path, RegistryViewKind view) => Keys.TryGetValue(path.FullPath, out var v) ? v : [];
        public RegistryKeySnapshot Snapshot(RegistryPath path, RegistryViewKind view, bool recursive, int maxKeys = 50000, CancellationToken cancellationToken = default, bool includeSecurity = false) =>
            throw new NotSupportedException();
    }

    private sealed class FakeResolver(Func<RegistryEntryIdentity, KnowledgeRecord?> lookup) : IKnowledgeResolver
    {
        public KnowledgeResolutionResult Resolve(RegistryEntryIdentity identity) => lookup(identity) is { } record
            ? new KnowledgeResolutionResult { Identity = identity, Primary = new ResolvedKnowledge(record, KnowledgeMatchType.Exact, 10, CompatibilityStatus.Compatible, null) }
            : KnowledgeResolutionResult.Empty(identity);

        public void Invalidate() { }
    }

    private const string Key = @"HKEY_CURRENT_USER\Software\Contoso";

    private static IReadOnlyList<RegFileAnalysisRow> Analyze(string body, FakeReader reader, IKnowledgeResolver? resolver = null)
    {
        var document = RegFileParser.ParseText("Windows Registry Editor Version 5.00\r\n\r\n" + body);
        Assert.True(document.IsValid, string.Join("; ", document.Errors.Select(e => e.Message)));
        return new RegFileAnalyzer(reader, resolver ?? new FakeResolver(_ => null)).Analyze(document, RegistryViewKind.Registry64);
    }

    [Fact]
    public void Compares_each_operation_with_the_current_registry()
    {
        var reader = new FakeReader();
        reader.Keys[Key] = [RegistryValueData.FromDWord("Same", 1), RegistryValueData.FromDWord("Changed", 1), RegistryValueData.FromString("Gone", "x")];
        var rows = Analyze($"""
            [{Key}]
            "Same"=dword:00000001
            "Changed"=dword:00000002
            "New"="text"
            "Gone"=-
            "Missing"=-
            """, reader);

        Assert.Equal(
            [RegFileEffect.KeyAlreadyExists, RegFileEffect.ValueUnchanged, RegFileEffect.ModifyValue, RegFileEffect.CreateValue,
             RegFileEffect.DeleteValue, RegFileEffect.ValueAlreadyAbsent],
            rows.Select(r => r.Effect));
        Assert.Equal("REG_DWORD: 0x00000001 (1)", rows[2].ExistingText);
        Assert.False(rows[1].ChangesRegistry);
        Assert.Null(rows[1].ToRegistryOperation(RegistryViewKind.Registry64));
        Assert.Equal(RegistryOperationKind.SetValue, rows[2].ToRegistryOperation(RegistryViewKind.Registry64)!.Kind);
    }

    [Fact]
    public void Simulates_earlier_operations_of_the_same_file()
    {
        var reader = new FakeReader();
        reader.Keys[Key] = [RegistryValueData.FromDWord("Old", 1)];
        var rows = Analyze($"""
            [-{Key}]
            [{Key}]
            "Old"=dword:00000001
            [{Key}\New\Deep]
            "V"="1"
            [-{Key}\Absent]
            """, reader);

        Assert.Equal(
            [RegFileEffect.DeleteKey, RegFileEffect.CreateKey, RegFileEffect.CreateValue, RegFileEffect.CreateKey, RegFileEffect.CreateValue,
             RegFileEffect.KeyAlreadyAbsent],
            rows.Select(r => r.Effect));
    }

    [Fact]
    public void Unreadable_state_is_reported_as_unknown_not_guessed()
    {
        var reader = new FakeReader();
        var rows = Analyze("""
            [HKEY_CURRENT_USER\Software\Denied]
            "A"="1"
            """, reader);
        Assert.All(rows, r => Assert.Equal(RegFileEffect.Unknown, r.Effect));
        Assert.All(rows, r => Assert.True(r.ChangesRegistry));
        Assert.Contains("access denied", rows[1].ExistingText);
    }

    [Fact]
    public void Adds_knowledge_meaning_risk_and_constraint_warnings()
    {
        var record = new RegistryValueKnowledge
        {
            Title = "Mode",
            Interpretation = ValueInterpretation.Enumeration,
            SupportedValues = [new() { Value = "1", Meaning = "Enabled" }],
            RiskLevel = RiskLevel.High,
        };
        record.Verification.Status = VerificationStatus.Verified;
        var resolver = new FakeResolver(id => id.ValueName == "Mode" ? record : null);
        var reader = new FakeReader();
        reader.Keys[Key] = [];

        var rows = Analyze($"""
            [{Key}]
            "Mode"=dword:00000001
            "Other"=dword:00000001
            """, reader, resolver);
        Assert.Equal("Enabled", rows[1].ProposedMeaning);
        Assert.Equal(RiskLevel.High, rows[1].Risk.Level);
        Assert.Empty(rows[1].Warnings);
        Assert.NotEqual(RiskLevel.High, rows[2].Risk.Level);

        var bad = Analyze($"""
            [{Key}]
            "Mode"=dword:00000009
            """, reader, resolver);
        Assert.Null(bad[1].ProposedMeaning);
        Assert.Single(bad[1].Warnings);

        // Unverified knowledge does not raise the risk.
        record.Verification.Status = VerificationStatus.AIInferred;
        Assert.NotEqual(RiskLevel.High, Analyze($"""
            [{Key}]
            "Mode"=dword:00000001
            """, reader, resolver)[1].Risk.Level);
    }
}
