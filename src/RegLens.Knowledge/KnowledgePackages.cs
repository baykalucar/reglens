using System.Globalization;
using RegLens.Knowledge.Resources;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;

namespace RegLens.Knowledge;

public sealed class KnowledgePackageIntegrity
{
    public string Algorithm { get; set; } = "SHA-256";
    /// <summary>Lower-case hex SHA-256 of the canonical JSON serialization of the entries array.</summary>
    public string EntriesHash { get; set; } = string.Empty;
}

public sealed class KnowledgePackageManifest
{
    public const string FormatName = "reglens-knowledge-package";

    public string Format { get; set; } = FormatName;
    public int SchemaVersion { get; set; } = KnowledgeSchema.Version;
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0.0";
    public string? Publisher { get; set; }
    public string? Description { get; set; }
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public int EntryCount { get; set; }
    public KnowledgePackageIntegrity? Integrity { get; set; }
}

public sealed class KnowledgePackage
{
    public KnowledgePackageManifest Manifest { get; set; } = new();
    public List<KnowledgeRecord> Entries { get; set; } = [];
}

public sealed record RejectedEntry(string? Id, string Reason);

/// <summary>A loaded and validated package that has not been committed yet.</summary>
public sealed class KnowledgePackageImportPreview
{
    public required KnowledgePackage Package { get; init; }
    public required IReadOnlyList<KnowledgeRecord> AcceptedEntries { get; init; }
    public required IReadOnlyList<RejectedEntry> RejectedEntries { get; init; }
    public required IReadOnlyList<string> Notices { get; init; }
}

/// <summary>Exports and imports versioned knowledge packages with integrity checking and validation.</summary>
public sealed class KnowledgePackageService(IKnowledgeRepository repository, IKnowledgePackageRegistry registry)
{
    public const long MaxPackageBytes = 100L * 1024 * 1024;

    public static string ComputeEntriesHash(IReadOnlyList<KnowledgeRecord> entries)
    {
        var json = JsonSerializer.Serialize(entries, KnowledgeJson.Options);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    public static KnowledgePackage CreatePackage(KnowledgePackageManifest manifest, IEnumerable<KnowledgeRecord> records)
    {
        var entries = records.Select(KnowledgeJson.Clone).ToList();
        manifest.Format = KnowledgePackageManifest.FormatName;
        manifest.SchemaVersion = KnowledgeSchema.Version;
        manifest.EntryCount = entries.Count;
        manifest.CreatedUtc = DateTimeOffset.UtcNow;
        manifest.Integrity = new KnowledgePackageIntegrity { EntriesHash = ComputeEntriesHash(entries) };
        return new KnowledgePackage { Manifest = manifest, Entries = entries };
    }

    public void Export(string path, KnowledgePackageManifest manifest, IEnumerable<KnowledgeRecord> records)
    {
        var package = CreatePackage(manifest, records);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(package, KnowledgeJson.Indented), new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    public KnowledgePackageImportPreview LoadFile(string path)
    {
        var info = new FileInfo(path);
        if (info.Length > MaxPackageBytes) throw new InvalidDataException(Strings.TheKnowledgePackageIsTooLarge);
        return Load(File.ReadAllText(path), trusted: false);
    }

    /// <summary>
    /// Parses and validates a package. Untrusted packages must carry a matching integrity hash. Records are
    /// validated individually and their verification status is re-derived from their evidence.
    /// </summary>
    public static KnowledgePackageImportPreview Load(string json, bool trusted)
    {
        KnowledgePackage? package;
        try
        {
            package = JsonSerializer.Deserialize<KnowledgePackage>(json, KnowledgeJson.Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException(Strings.TheFileIsNotAValid_1fde + ex.Message, ex);
        }
        if (package is null) throw new InvalidDataException(Strings.TheKnowledgePackageIsEmpty);

        var m = package.Manifest;
        if (!string.Equals(m.Format, KnowledgePackageManifest.FormatName, StringComparison.Ordinal))
            throw new InvalidDataException(Strings.TheFileIsNotARegLens_35ec);
        if (m.SchemaVersion < 1 || m.SchemaVersion > KnowledgeSchema.Version)
            throw new InvalidDataException(string.Format(CultureInfo.CurrentCulture, Strings.KnowledgeSchemaVersionIsNotSupported_01baFormat, m.SchemaVersion, KnowledgeSchema.Version));
        if (string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Name))
            throw new InvalidDataException(Strings.ThePackageManifestMustSpecifyAn_b89b);

        var notices = new List<string>();
        if (m.Integrity is null || string.IsNullOrWhiteSpace(m.Integrity.EntriesHash))
        {
            if (!trusted) throw new InvalidDataException(Strings.ThePackageDoesNotContainIntegrity_e49a);
        }
        else
        {
            if (!string.Equals(m.Integrity.Algorithm, "SHA-256", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(string.Format(CultureInfo.CurrentCulture, Strings.UnsupportedIntegrityAlgorithmFormat, m.Integrity.Algorithm));
            var actual = ComputeEntriesHash(package.Entries);
            if (!string.Equals(actual, m.Integrity.EntriesHash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Strings.ThePackageContentDoesNotMatch_f7a1);
        }
        if (m.EntryCount != package.Entries.Count)
            notices.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheManifestListsEntriesButThe_85c7Format, m.EntryCount, package.Entries.Count));

        var accepted = new List<KnowledgeRecord>();
        var rejected = new List<RejectedEntry>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in package.Entries)
        {
            var errors = KnowledgeRecordValidator.Validate(record);
            if (errors.Count > 0)
            {
                rejected.Add(new RejectedEntry(record.Id, string.Join(" ", errors)));
                continue;
            }
            if (!ids.Add(record.Id))
            {
                rejected.Add(new RejectedEntry(record.Id, Strings.DuplicateIdentifier));
                continue;
            }
            var before = record.Verification.Status;
            VerificationRules.Apply(record);
            if (record.Verification.Status != before)
                notices.Add(string.Format(CultureInfo.CurrentCulture, Strings.VerificationStatusChangedFromToBased_4a8eFormat, record.Id, before.DisplayName(), record.Verification.Status.DisplayName()));
            record.Provenance = ProvenanceFor(m.Id);
            accepted.Add(record);
        }

        return new KnowledgePackageImportPreview { Package = package, AcceptedEntries = accepted, RejectedEntries = rejected, Notices = notices };
    }

    public static string ProvenanceFor(string packageId) => "package:" + packageId;

    /// <summary>
    /// Accepted entries whose identifier already belongs to other knowledge (another package, administrative
    /// templates, AI research or the user). They are skipped on import so a package never replaces other knowledge.
    /// </summary>
    public IReadOnlyList<string> FindConflicts(KnowledgePackageImportPreview preview)
    {
        var own = ProvenanceFor(preview.Package.Manifest.Id);
        return preview.AcceptedEntries
            .Where(e => repository.GetById(e.Id) is { } existing && !string.Equals(existing.Provenance, own, StringComparison.Ordinal))
            .Select(e => e.Id)
            .ToList();
    }

    /// <summary>Replaces any previous content of the same package, skips conflicting entries and records the import.</summary>
    public int Commit(KnowledgePackageImportPreview preview)
    {
        var m = preview.Package.Manifest;
        var conflicts = FindConflicts(preview).ToHashSet(StringComparer.Ordinal);
        var entries = preview.AcceptedEntries.Where(e => !conflicts.Contains(e.Id)).ToList();
        repository.DeleteByProvenance(ProvenanceFor(m.Id));
        repository.UpsertMany(entries, "package:" + m.Id + "@" + m.Version);
        var manifestJson = JsonSerializer.Serialize(m, KnowledgeJson.Options);
        registry.RecordPackage(new KnowledgePackageInfo(m.Id, m.Name, m.Version, m.Publisher, DateTimeOffset.UtcNow, entries.Count), manifestJson);
        return entries.Count;
    }
}
