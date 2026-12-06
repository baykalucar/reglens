using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.Knowledge;

public class UndescribedEntryScannerTests
{
    /// <summary>In-memory tree: key path -> (subkeys, values). Keys whose name contains "Denied" throw access denied.</summary>
    private sealed class TreeReader : IRegistryReader
    {
        public Dictionary<string, (List<string> Keys, List<RegistryValueData> Values)> Tree { get; } = new(StringComparer.OrdinalIgnoreCase);
        public int ValueReads { get; private set; }

        public void Add(string path, string[] keys, params string[] values) =>
            Tree[path] = ([.. keys], [.. values.Select(v => new RegistryValueData(v, 4, [1, 0, 0, 0]))]);

        private (List<string> Keys, List<RegistryValueData> Values) Get(RegistryPath path)
        {
            if (path.Name.Contains("Denied", StringComparison.OrdinalIgnoreCase))
                throw new RegistryOperationException(RegistryErrorKind.AccessDenied, "denied");
            return Tree.TryGetValue(path.FullPath, out var node) ? node : ([], []);
        }

        public IReadOnlyList<string> GetSubKeyNames(RegistryPath path, RegistryViewKind view) => Get(path).Keys;

        public IReadOnlyList<RegistryValueData> GetValues(RegistryPath path, RegistryViewKind view)
        {
            ValueReads++;
            return Get(path).Values;
        }

        public RegistryKeyInfo GetKeyInfo(RegistryPath path, RegistryViewKind view) => throw new NotSupportedException();
        public bool KeyExists(RegistryPath path, RegistryViewKind view) => throw new NotSupportedException();
        public RegistryValueData? GetValue(RegistryPath path, string valueName, RegistryViewKind view) => throw new NotSupportedException();
        public RegistryKeySnapshot Snapshot(RegistryPath path, RegistryViewKind view, bool recursive, int maxKeys = 50000, CancellationToken cancellationToken = default, bool includeSecurity = false) =>
            throw new NotSupportedException();
    }

    /// <summary>Describes entries whose display name starts with "Known"; reports "Root" as the documented parent of the rest.</summary>
    private sealed class NameResolver : IKnowledgeResolver
    {
        private static readonly KnowledgeRecord Parent = new RegistryKeyKnowledge { Id = "root", Target = new KnowledgeTarget { Path = Root }, Title = "Contoso" };

        public KnowledgeResolutionResult Resolve(RegistryEntryIdentity identity) => identity.DisplayName.StartsWith("Known", StringComparison.Ordinal)
            ? new KnowledgeResolutionResult
            {
                Identity = identity,
                Primary = new ResolvedKnowledge(Parent, KnowledgeMatchType.Exact, 10, CompatibilityStatus.Compatible, null),
            }
            : new KnowledgeResolutionResult
            {
                Identity = identity,
                Inherited = new InheritedKnowledge(RegistryPath.Parse(Root), Parent, KnowledgeMatchType.Exact),
            };

        public void Invalidate() { }
    }

    private const string Root = @"HKEY_CURRENT_USER\Software\Contoso";

    private static TreeReader Sample()
    {
        var reader = new TreeReader();
        reader.Add(Root, ["KnownKey", "App", "DeniedKey"], "KnownValue", "Mystery", "");
        reader.Add(Root + @"\App", ["Deep"], "Setting");
        reader.Add(Root + @"\App\Deep", ["Deeper"], "Flag");
        reader.Add(Root + @"\App\Deep\Deeper", [], "Bottom");
        return reader;
    }

    private static (List<UndescribedEntry> Found, UndescribedScanResult Result) Scan(TreeReader reader, UndescribedScanOptions options)
    {
        var found = new List<UndescribedEntry>();
        var result = new UndescribedEntryScanner(reader, new NameResolver()).Scan(RegistryPath.Parse(Root), RegistryViewKind.Registry64, options, found.Add);
        return (found, result);
    }

    private static string Describe(UndescribedEntry e) =>
        e.Identity.Kind == KnowledgeEntryKind.Key ? e.Identity.KeyPath.FullPath[(Root.Length)..] : e.Identity.KeyPath.FullPath[(Root.Length)..] + ":" + e.Identity.ValueName;

    [Fact]
    public void Reports_only_entries_without_knowledge_and_skips_the_default_value()
    {
        var (found, result) = Scan(Sample(), new UndescribedScanOptions(IncludeSubkeys: false, IncludeValues: true));

        Assert.Equal([":Mystery", @"\App", @"\DeniedKey"], found.Select(Describe));
        Assert.Equal(1, result.KeysVisited);
        Assert.False(result.Truncated);
    }

    [Fact]
    public void Walks_subkeys_to_the_requested_depth_and_counts_unreadable_keys()
    {
        var (found, result) = Scan(Sample(), new UndescribedScanOptions(IncludeSubkeys: true, IncludeValues: true, MaxDepth: 2));

        Assert.Equal([":Mystery", @"\App", @"\DeniedKey", @"\App:Setting", @"\App\Deep", @"\App\Deep:Flag", @"\App\Deep\Deeper"], found.Select(Describe));
        Assert.DoesNotContain(found, e => e.Identity.ValueName == "Bottom");
        Assert.Equal(1, result.AccessDenied);
    }

    [Fact]
    public void Keys_only_never_reads_values()
    {
        var reader = Sample();
        var (found, _) = Scan(reader, new UndescribedScanOptions(IncludeSubkeys: true, IncludeValues: false, MaxDepth: 5));

        Assert.All(found, e => Assert.Equal(KnowledgeEntryKind.Key, e.Identity.Kind));
        Assert.Equal(0, reader.ValueReads);
    }

    [Fact]
    public void Stops_at_the_entry_limit_and_reports_truncation()
    {
        var (found, result) = Scan(Sample(), new UndescribedScanOptions(IncludeSubkeys: true, IncludeValues: true, MaxDepth: 5, MaxEntries: 2));

        Assert.Equal(2, found.Count);
        Assert.True(result.Truncated);
    }

    [Fact]
    public void Carries_the_documented_parent_as_context_and_honours_cancellation()
    {
        var (found, _) = Scan(Sample(), new UndescribedScanOptions(IncludeSubkeys: false, IncludeValues: false));
        Assert.All(found, e => Assert.Equal("Contoso", e.ParentContext?.Record.Title));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => new UndescribedEntryScanner(Sample(), new NameResolver())
            .Scan(RegistryPath.Parse(Root), RegistryViewKind.Registry64, new UndescribedScanOptions(true, true), _ => { }, cancellationToken: cts.Token));
    }
}
