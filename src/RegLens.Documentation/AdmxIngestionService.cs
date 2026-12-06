using RegLens.Documentation.Resources;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;

namespace RegLens.Documentation;

public sealed record AdmxIngestionProgress(int Processed, int Total, string CurrentFile);

public sealed record AdmxIngestionSummary(int FilesFound, int FilesIngested, int FilesUnchanged, int FilesFailed, int FilesRemoved, int RecordsWritten,
    IReadOnlyList<string> Errors, TimeSpan Duration)
{
    public bool ChangedAnything => FilesIngested > 0 || FilesRemoved > 0;
}

/// <summary>
/// Incremental ingestion of administrative templates into the knowledge base. A file is re-processed only when the
/// SHA-256 of its ADMX and selected ADML (plus the language and generator version) changes. Runs on the caller's
/// thread; call it from a background task. Read-only with respect to the template files.
/// </summary>
public sealed class AdmxIngestionService(IKnowledgeRepository repository, Func<KnowledgeRecord, IReadOnlyList<string>>? validator = null,
    ILogger<AdmxIngestionService>? logger = null)
{
    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;

    public const string ChangeSource = "admx-ingestion";

    /// <summary>Chooses the ADML for <paramref name="admxPath"/>: requested culture, its parent, then en-US.</summary>
    public static (string Path, string Language)? FindAdml(string admxPath, CultureInfo culture)
    {
        var directory = Path.GetDirectoryName(admxPath)!;
        var fileName = Path.GetFileNameWithoutExtension(admxPath) + ".adml";
        foreach (var language in LanguageCandidates(culture))
        {
            var candidate = Path.Combine(directory, language, fileName);
            if (File.Exists(candidate)) return (candidate, language);
        }
        return null;
    }

    public static IEnumerable<string> LanguageCandidates(CultureInfo culture)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var c = culture; !string.IsNullOrEmpty(c.Name); c = c.Parent)
        {
            if (seen.Add(c.Name)) yield return c.Name;
        }
        if (seen.Add("en-US")) yield return "en-US";
    }

    public AdmxIngestionSummary Ingest(IEnumerable<string> directories, CultureInfo language, IProgress<AdmxIngestionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;
        var errors = new List<string>();

        var admxFiles = directories
            .Where(d => !string.IsNullOrWhiteSpace(d) && Directory.Exists(d))
            .SelectMany(d => SafeEnumerate(d, errors))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Pass 1: hash every file and decide what changed.
        var plan = new List<(string Admx, (string Path, string Language)? Adml, string Hash, bool Changed)>();
        foreach (var admx in admxFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var adml = FindAdml(admx, language);
            string hash;
            try
            {
                hash = ComputeHash(admx, adml);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                errors.Add($"{Path.GetFileName(admx)}: {ex.Message}");
                continue;
            }
            var previous = repository.GetIngestionRecord(Key(admx));
            var changed = previous is null || previous.Hash != hash || previous.Status != "OK";
            plan.Add((admx, adml, hash, changed));
        }

        // Files ingested before but no longer present are removed from the knowledge base.
        var present = new HashSet<string>(admxFiles.Select(Key), StringComparer.OrdinalIgnoreCase);
        var removed = 0;
        foreach (var record in repository.GetIngestionRecords())
        {
            if (record.Status == "Removed" || present.Contains(record.SourcePath)) continue;
            if (!record.SourcePath.EndsWith(".ADMX", StringComparison.OrdinalIgnoreCase)) continue;
            repository.DeleteByProvenance(AdmxKnowledgeGenerator.ProvenanceFor(record.SourcePath));
            repository.SaveIngestionRecord(record with { Status = "Removed", EntryCount = 0, IngestedUtc = DateTimeOffset.UtcNow, Error = null });
            removed++;
        }

        var toIngest = plan.Where(p => p.Changed).ToList();
        if (toIngest.Count == 0 && removed == 0)
        {
            return new AdmxIngestionSummary(admxFiles.Count, 0, plan.Count, errors.Count, removed, 0, errors, DateTime.UtcNow - started);
        }

        // Pass 2: categories and supportedOn definitions are shared across files, so every file contributes context.
        var parsed = new Dictionary<string, (AdmxFile File, AdmlResources Adml)>(StringComparer.OrdinalIgnoreCase);
        var context = new AdmxContext();
        var processed = 0;
        var estimatedTotal = plan.Count + toIngest.Count;
        foreach (var (admx, adml, _, _) in plan)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new AdmxIngestionProgress(processed, estimatedTotal, Path.GetFileName(admx)));
            processed++;
            try
            {
                var file = AdmxParser.ParseAdmxFile(admx);
                var resources = adml is { } a ? AdmxParser.ParseAdmlFile(a.Path, a.Language) : AdmlResources.Empty;
                parsed[admx] = (file, resources);
                context.Add(file, resources);
            }
            catch (Exception ex) when (ex is AdmxParseException or IOException or UnauthorizedAccessException)
            {
                // Recorded as a failure in pass 3 if the file needed ingestion.
                _logger.LogDebug("Template could not be parsed: {File}", Path.GetFileName(admx));
            }
        }

        // Unchanged files that reference a namespace declared by a changed file use its categories and supportedOn
        // texts, so they are generated again. After a removal, files referencing a namespace that no present file
        // declares any more are generated again too (the removed file's namespace is not known without parsing it).
        var dependents = FindDependents(plan.Where(p => !p.Changed).Select(p => p.Admx), toIngest.Select(p => p.Admx), parsed, removed > 0);
        if (dependents.Count > 0)
        {
            _logger.LogInformation("Re-indexing {Count} administrative templates that use definitions from changed templates", dependents.Count);
            toIngest.AddRange(plan.Where(p => dependents.Contains(p.Admx)));
        }
        if (toIngest.Count == 0)
        {
            return new AdmxIngestionSummary(admxFiles.Count, 0, plan.Count, errors.Count, removed, 0, errors, DateTime.UtcNow - started);
        }

        // Pass 3: generate and store records for changed files and their dependents.
        int ingested = 0, failed = 0, written = 0;
        var total = plan.Count + toIngest.Count;
        foreach (var (admx, adml, hash, _) in toIngest)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new AdmxIngestionProgress(processed++, total, Path.GetFileName(admx)));
            var lastWrite = new DateTimeOffset(File.GetLastWriteTimeUtc(admx), TimeSpan.Zero);
            if (!parsed.TryGetValue(admx, out var entry))
            {
                failed++;
                var message = string.Format(CultureInfo.CurrentCulture, Strings.CouldNotBeParsedFormat, Path.GetFileName(admx));
                errors.Add(message);
                repository.SaveIngestionRecord(new IngestionRecord(Key(admx), hash, lastWrite, DateTimeOffset.UtcNow, 0, "Error", message));
                continue;
            }
            try
            {
                var records = AdmxKnowledgeGenerator.Generate(entry.File, entry.Adml, context, lastWrite);
                var valid = new List<KnowledgeRecord>(records.Count);
                foreach (var r in records)
                {
                    var problems = validator?.Invoke(r) ?? [];
                    if (problems.Count == 0) valid.Add(r);
                    else _logger.LogDebug("Skipped generated record {Id}: {Problem}", r.Id, problems[0]);
                }
                repository.DeleteByProvenance(AdmxKnowledgeGenerator.ProvenanceFor(admx));
                repository.UpsertMany(valid, ChangeSource);
                written += valid.Count;
                ingested++;
                var note = adml is null ? Strings.NoADMLFileWasFoundNames_1f2d : null;
                repository.SaveIngestionRecord(new IngestionRecord(Key(admx), hash, lastWrite, DateTimeOffset.UtcNow, valid.Count, "OK", note));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failed++;
                errors.Add($"{Path.GetFileName(admx)}: {ex.Message}");
                _logger.LogWarning(ex, "Ingestion failed for {File}", Path.GetFileName(admx));
                repository.SaveIngestionRecord(new IngestionRecord(Key(admx), hash, lastWrite, DateTimeOffset.UtcNow, 0, "Error", ex.Message));
            }
        }

        progress?.Report(new AdmxIngestionProgress(total, total, string.Empty));
        var summary = new AdmxIngestionSummary(admxFiles.Count, ingested, plan.Count - toIngest.Count, failed, removed, written, errors, DateTime.UtcNow - started);
        _logger.LogInformation("Administrative templates: {Ingested} ingested, {Unchanged} unchanged, {Failed} failed, {Removed} removed, {Records} records in {Seconds:F1}s",
            summary.FilesIngested, summary.FilesUnchanged, summary.FilesFailed, summary.FilesRemoved, summary.RecordsWritten, summary.Duration.TotalSeconds);
        return summary;
    }

    /// <summary>Removes all administrative-template knowledge and ingestion state so the next run rebuilds it.</summary>
    public int Reset()
    {
        var removed = 0;
        foreach (var record in repository.GetIngestionRecords())
        {
            if (record.SourcePath.EndsWith(".ADMX", StringComparison.OrdinalIgnoreCase))
                removed += repository.DeleteByProvenance(AdmxKnowledgeGenerator.ProvenanceFor(record.SourcePath));
        }
        repository.ClearIngestion();
        return removed;
    }

    private static HashSet<string> FindDependents(IEnumerable<string> unchanged, IEnumerable<string> changed,
        Dictionary<string, (AdmxFile File, AdmlResources Adml)> parsed, bool anyRemoved)
    {
        var changedNamespaces = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var admx in changed)
        {
            if (parsed.TryGetValue(admx, out var entry)) changedNamespaces.Add(entry.File.TargetNamespace);
        }
        var declared = new HashSet<string>(parsed.Values.Select(p => p.File.TargetNamespace), StringComparer.OrdinalIgnoreCase);
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var admx in unchanged)
        {
            if (!parsed.TryGetValue(admx, out var entry)) continue;
            var file = entry.File;
            foreach (var ns in file.Namespaces.Values)
            {
                if (string.Equals(ns, file.TargetNamespace, StringComparison.OrdinalIgnoreCase)) continue;
                if (changedNamespaces.Contains(ns) || (anyRemoved && !declared.Contains(ns)))
                {
                    result.Add(admx);
                    break;
                }
            }
        }
        return result;
    }

    private static string Key(string admxPath) => Path.GetFullPath(admxPath).ToUpperInvariant();

    private static IEnumerable<string> SafeEnumerate(string directory, List<string> errors)
    {
        try
        {
            return Directory.EnumerateFiles(directory, "*.admx", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"{directory}: {ex.Message}");
            return [];
        }
    }

    private static string ComputeHash(string admx, (string Path, string Language)? adml)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(File.ReadAllBytes(admx));
        if (adml is { } a)
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes("|" + a.Language + "|"));
            hash.AppendData(File.ReadAllBytes(a.Path));
        }
        hash.AppendData(System.Text.Encoding.UTF8.GetBytes("|v" + AdmxKnowledgeGenerator.GeneratorVersion.ToString(CultureInfo.InvariantCulture)));
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
