using RegLens.Core.Knowledge;

namespace RegLens.Core.Abstractions;

public sealed record KnowledgeSearchHit(KnowledgeRecord Record, double Rank, string? Snippet);

public sealed record KnowledgeStatistics(int TotalEntries, int KeyEntries, int ValueEntries, int PatternEntries, IReadOnlyDictionary<KnowledgeOrigin, int> ByOrigin, IReadOnlyDictionary<VerificationStatus, int> ByStatus, int Sources);

public sealed record IngestionRecord(string SourcePath, string Hash, DateTimeOffset LastModifiedUtc, DateTimeOffset IngestedUtc, int EntryCount, string Status, string? Error);

/// <summary>Storage of reusable knowledge.</summary>
public interface IKnowledgeRepository
{
    /// <summary>Exact (non-pattern) records for a normalized key path.</summary>
    IReadOnlyList<KnowledgeRecord> GetExact(string normalizedPath, KnowledgeEntryKind kind, string? valueName);

    /// <summary>All pattern records of the given kind.</summary>
    IReadOnlyList<KnowledgeRecord> GetPatterns(KnowledgeEntryKind kind);

    KnowledgeRecord? GetById(string id);

    /// <summary>Inserts or updates a record, keeping the previous version as a revision.</summary>
    void Upsert(KnowledgeRecord record, string changeSource);

    /// <summary>Inserts or updates many records in a single transaction.</summary>
    void UpsertMany(IEnumerable<KnowledgeRecord> records, string changeSource);

    void Delete(string id);

    /// <summary>Deletes all records with the given provenance (used for incremental re-ingestion).</summary>
    int DeleteByProvenance(string provenance);

    IReadOnlyList<KnowledgeSearchHit> Search(string query, int limit = 100);

    IReadOnlyList<KnowledgeRevision> GetRevisions(string id);

    IReadOnlyList<KnowledgeRecord> GetAll(KnowledgeOrigin? origin = null);

    KnowledgeStatistics GetStatistics();

    IngestionRecord? GetIngestionRecord(string sourcePath);

    IReadOnlyList<IngestionRecord> GetIngestionRecords();

    void SaveIngestionRecord(IngestionRecord record);

    void ClearIngestion();

    /// <summary>Raised after any write so that caches can be invalidated.</summary>
    event EventHandler? Changed;
}

public sealed record KnowledgePackageInfo(string Id, string Name, string Version, string? Publisher, DateTimeOffset ImportedUtc, int EntryCount);

public interface IKnowledgePackageRegistry
{
    void RecordPackage(KnowledgePackageInfo package, string manifestJson);
    IReadOnlyList<KnowledgePackageInfo> GetPackages();
}
