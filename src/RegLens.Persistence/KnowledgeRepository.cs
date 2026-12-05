using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;

namespace RegLens.Persistence;

/// <summary>
/// Replaceable knowledge content in <c>knowledge.db</c>. Each record is stored as versioned JSON (the source of
/// truth for reads) together with indexed columns, normalized supported values, examples and shared sources, a
/// revision history and an FTS5 index for local knowledge search.
/// </summary>
public sealed class KnowledgeRepository : SqliteDatabase, IKnowledgeRepository, IKnowledgePackageRegistry
{
    public KnowledgeRepository(string filePath, ILogger<KnowledgeRepository>? logger = null) : base(filePath, logger)
    {
    }

    public event EventHandler? Changed;

    protected override IReadOnlyList<string> Migrations { get; } =
    [
        """
        CREATE TABLE entry (
            id TEXT PRIMARY KEY,
            kind INTEGER NOT NULL,
            path TEXT NOT NULL,
            path_norm TEXT NOT NULL,
            is_pattern INTEGER NOT NULL,
            value_name TEXT NULL,
            value_name_norm TEXT NULL,
            origin INTEGER NOT NULL,
            status INTEGER NOT NULL,
            risk INTEGER NOT NULL,
            category TEXT NULL,
            title TEXT NULL,
            short_description TEXT NULL,
            priority INTEGER NOT NULL DEFAULT 0,
            min_build INTEGER NULL,
            max_build INTEGER NULL,
            provenance TEXT NULL,
            revision INTEGER NOT NULL,
            created_utc TEXT NOT NULL,
            updated_utc TEXT NOT NULL,
            schema_version INTEGER NOT NULL,
            data_json TEXT NOT NULL
        );
        CREATE INDEX ix_entry_lookup ON entry(path_norm, kind, value_name_norm) WHERE is_pattern = 0;
        CREATE INDEX ix_entry_pattern ON entry(is_pattern, kind);
        CREATE INDEX ix_entry_provenance ON entry(provenance);
        CREATE INDEX ix_entry_origin ON entry(origin);

        CREATE TABLE source (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            identity TEXT NOT NULL UNIQUE,
            title TEXT NOT NULL,
            publisher TEXT NULL,
            url TEXT NULL,
            local_reference TEXT NULL,
            section TEXT NULL,
            authority INTEGER NOT NULL,
            acquired_on TEXT NULL,
            verified_on TEXT NULL
        );
        CREATE TABLE entry_source (
            entry_id TEXT NOT NULL REFERENCES entry(id) ON DELETE CASCADE,
            source_id INTEGER NOT NULL REFERENCES source(id),
            PRIMARY KEY (entry_id, source_id)
        );
        CREATE TABLE supported_value (
            entry_id TEXT NOT NULL REFERENCES entry(id) ON DELETE CASCADE,
            ordinal INTEGER NOT NULL,
            value TEXT NOT NULL,
            meaning TEXT NOT NULL,
            PRIMARY KEY (entry_id, ordinal)
        );
        CREATE TABLE example (
            entry_id TEXT NOT NULL REFERENCES entry(id) ON DELETE CASCADE,
            ordinal INTEGER NOT NULL,
            title TEXT NOT NULL,
            description TEXT NULL,
            setting TEXT NULL,
            outcome TEXT NULL,
            PRIMARY KEY (entry_id, ordinal)
        );
        CREATE TABLE revision (
            entry_id TEXT NOT NULL,
            revision INTEGER NOT NULL,
            changed_utc TEXT NOT NULL,
            change_source TEXT NOT NULL,
            snapshot_json TEXT NOT NULL,
            PRIMARY KEY (entry_id, revision)
        );
        CREATE TABLE ingestion (
            source_path TEXT PRIMARY KEY,
            hash TEXT NOT NULL,
            last_modified_utc TEXT NOT NULL,
            ingested_utc TEXT NOT NULL,
            entry_count INTEGER NOT NULL,
            status TEXT NOT NULL,
            error TEXT NULL
        );
        CREATE TABLE package (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            version TEXT NOT NULL,
            publisher TEXT NULL,
            imported_utc TEXT NOT NULL,
            entry_count INTEGER NOT NULL,
            manifest_json TEXT NOT NULL
        );
        CREATE VIRTUAL TABLE entry_fts USING fts5(
            entry_id UNINDEXED, title, path, value_name, descriptions, category, components, examples, meanings,
            tokenize = 'porter unicode61 remove_diacritics 2'
        );
        """,
        // Version 2: contentless full-text index keyed by a stable integer, so description text is not stored twice
        // and index rows are deleted by key instead of by scanning. Snippets are produced from the record instead.
        """
        ALTER TABLE entry ADD COLUMN fts_rowid INTEGER NULL;
        UPDATE entry SET fts_rowid = rowid;
        CREATE UNIQUE INDEX ix_entry_fts_rowid ON entry(fts_rowid);
        CREATE VIRTUAL TABLE entry_fts2 USING fts5(
            title, path, value_name, descriptions, category, components, examples, meanings,
            content = '', contentless_delete = 1,
            tokenize = 'porter unicode61 remove_diacritics 2'
        );
        INSERT INTO entry_fts2(rowid, title, path, value_name, descriptions, category, components, examples, meanings)
            SELECT e.fts_rowid, f.title, f.path, f.value_name, f.descriptions, f.category, f.components, f.examples, f.meanings
            FROM entry_fts f JOIN entry e ON e.id = f.entry_id;
        DROP TABLE entry_fts;
        ALTER TABLE entry_fts2 RENAME TO entry_fts;
        """,
    ];

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseIso(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    public static string NormalizePath(string path) => path.Trim().ToUpperInvariant();

    public static string? NormalizeValueName(string? name) => name?.ToUpperInvariant();

    public IReadOnlyList<KnowledgeRecord> GetExact(string normalizedPath, KnowledgeEntryKind kind, string? valueName)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = kind == KnowledgeEntryKind.Key
            ? "SELECT data_json FROM entry WHERE is_pattern = 0 AND path_norm = $p AND kind = $k;"
            : "SELECT data_json FROM entry WHERE is_pattern = 0 AND path_norm = $p AND kind = $k AND value_name_norm = $v;";
        cmd.Parameters.AddWithValue("$p", normalizedPath);
        cmd.Parameters.AddWithValue("$k", (int)kind);
        if (kind == KnowledgeEntryKind.Value) cmd.Parameters.AddWithValue("$v", NormalizeValueName(valueName ?? string.Empty));
        return ReadRecords(cmd);
    }

    public IReadOnlyList<KnowledgeRecord> GetPatterns(KnowledgeEntryKind kind)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT data_json FROM entry WHERE is_pattern = 1 AND kind = $k;";
        cmd.Parameters.AddWithValue("$k", (int)kind);
        return ReadRecords(cmd);
    }

    public KnowledgeRecord? GetById(string id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT data_json FROM entry WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        return ReadRecords(cmd).FirstOrDefault();
    }

    public IReadOnlyList<KnowledgeRecord> GetAll(KnowledgeOrigin? origin = null)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = origin is null ? "SELECT data_json FROM entry ORDER BY path_norm;" : "SELECT data_json FROM entry WHERE origin = $o ORDER BY path_norm;";
        if (origin is not null) cmd.Parameters.AddWithValue("$o", (int)origin);
        return ReadRecords(cmd);
    }

    private List<KnowledgeRecord> ReadRecords(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<KnowledgeRecord>();
        while (r.Read())
        {
            try
            {
                list.Add(KnowledgeJson.Deserialize(r.GetString(0)));
            }
            catch (System.Text.Json.JsonException ex)
            {
                Logger.LogWarning(ex, "Skipping an unreadable knowledge record");
            }
        }
        return list;
    }

    public void Upsert(KnowledgeRecord record, string changeSource) => UpsertMany([record], changeSource);

    public void UpsertMany(IEnumerable<KnowledgeRecord> records, string changeSource)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        foreach (var record in records) UpsertCore(c, tx, record, changeSource);
        tx.Commit();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static void UpsertCore(SqliteConnection c, SqliteTransaction tx, KnowledgeRecord record, string changeSource)
    {
        if (string.IsNullOrWhiteSpace(record.Id)) record.Id = Guid.NewGuid().ToString("N");

        // Keep the previous version as a revision.
        using (var existing = c.CreateCommand())
        {
            existing.Transaction = tx;
            existing.CommandText = "SELECT revision, data_json FROM entry WHERE id = $id;";
            existing.Parameters.AddWithValue("$id", record.Id);
            using var r = existing.ExecuteReader();
            if (r.Read())
            {
                var oldRevision = r.GetInt32(0);
                var oldJson = r.GetString(1);
                r.Close();
                using var rev = c.CreateCommand();
                rev.Transaction = tx;
                rev.CommandText = "INSERT OR REPLACE INTO revision(entry_id, revision, changed_utc, change_source, snapshot_json) VALUES ($id, $rev, $t, $src, $json);";
                rev.Parameters.AddWithValue("$id", record.Id);
                rev.Parameters.AddWithValue("$rev", oldRevision);
                rev.Parameters.AddWithValue("$t", Iso(DateTimeOffset.UtcNow));
                rev.Parameters.AddWithValue("$src", changeSource);
                rev.Parameters.AddWithValue("$json", oldJson);
                rev.ExecuteNonQuery();
                record.Revision = Math.Max(record.Revision, oldRevision + 1);
                DeleteRows(c, tx, record.Id);
            }
        }

        record.UpdatedUtc = DateTimeOffset.UtcNow;
        var json = KnowledgeJson.Serialize(record);
        var value = record as RegistryValueKnowledge;

        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO entry(id, kind, path, path_norm, is_pattern, value_name, value_name_norm, origin, status, risk, category, title,
                    short_description, priority, min_build, max_build, provenance, revision, created_utc, updated_utc, schema_version, data_json, fts_rowid)
                VALUES ($id, $kind, $path, $pnorm, $pat, $vn, $vnorm, $origin, $status, $risk, $cat, $title, $short, $prio, $min, $max, $prov,
                    $rev, $created, $updated, $schema, $json, (SELECT COALESCE(MAX(fts_rowid), 0) + 1 FROM entry));
                """;
            cmd.Parameters.AddWithValue("$id", record.Id);
            cmd.Parameters.AddWithValue("$kind", (int)record.Kind);
            cmd.Parameters.AddWithValue("$path", record.Target.Path);
            cmd.Parameters.AddWithValue("$pnorm", NormalizePath(record.Target.Path));
            cmd.Parameters.AddWithValue("$pat", record.Target.IsPattern ? 1 : 0);
            cmd.Parameters.AddWithValue("$vn", Db(record.Target.ValueName));
            cmd.Parameters.AddWithValue("$vnorm", Db(NormalizeValueName(record.Target.ValueName)));
            cmd.Parameters.AddWithValue("$origin", (int)record.Origin);
            cmd.Parameters.AddWithValue("$status", (int)record.Verification.Status);
            cmd.Parameters.AddWithValue("$risk", (int)record.RiskLevel);
            cmd.Parameters.AddWithValue("$cat", Db(record.Category));
            cmd.Parameters.AddWithValue("$title", Db(record.Title));
            cmd.Parameters.AddWithValue("$short", Db(record.ShortDescription));
            cmd.Parameters.AddWithValue("$prio", record.Target.Priority);
            cmd.Parameters.AddWithValue("$min", Db(record.Compatibility.MinWindowsBuild));
            cmd.Parameters.AddWithValue("$max", Db(record.Compatibility.MaxWindowsBuild));
            cmd.Parameters.AddWithValue("$prov", Db(record.Provenance));
            cmd.Parameters.AddWithValue("$rev", record.Revision);
            cmd.Parameters.AddWithValue("$created", Iso(record.CreatedUtc));
            cmd.Parameters.AddWithValue("$updated", Iso(record.UpdatedUtc));
            cmd.Parameters.AddWithValue("$schema", KnowledgeSchema.Version);
            cmd.Parameters.AddWithValue("$json", json);
            cmd.ExecuteNonQuery();
        }

        if (value is not null)
        {
            for (var i = 0; i < value.SupportedValues.Count; i++)
            {
                using var sv = c.CreateCommand();
                sv.Transaction = tx;
                sv.CommandText = "INSERT INTO supported_value(entry_id, ordinal, value, meaning) VALUES ($id, $o, $v, $m);";
                sv.Parameters.AddWithValue("$id", record.Id);
                sv.Parameters.AddWithValue("$o", i);
                sv.Parameters.AddWithValue("$v", value.SupportedValues[i].Value);
                sv.Parameters.AddWithValue("$m", value.SupportedValues[i].Meaning);
                sv.ExecuteNonQuery();
            }
        }

        for (var i = 0; i < record.Examples.Count; i++)
        {
            var ex = record.Examples[i];
            using var e = c.CreateCommand();
            e.Transaction = tx;
            e.CommandText = "INSERT INTO example(entry_id, ordinal, title, description, setting, outcome) VALUES ($id, $o, $t, $d, $s, $out);";
            e.Parameters.AddWithValue("$id", record.Id);
            e.Parameters.AddWithValue("$o", i);
            e.Parameters.AddWithValue("$t", ex.Title);
            e.Parameters.AddWithValue("$d", Db(ex.Description));
            e.Parameters.AddWithValue("$s", Db(ex.Setting));
            e.Parameters.AddWithValue("$out", Db(ex.Outcome));
            e.ExecuteNonQuery();
        }

        foreach (var source in record.Sources)
        {
            var sourceId = UpsertSource(c, tx, source);
            using var link = c.CreateCommand();
            link.Transaction = tx;
            link.CommandText = "INSERT OR IGNORE INTO entry_source(entry_id, source_id) VALUES ($e, $s);";
            link.Parameters.AddWithValue("$e", record.Id);
            link.Parameters.AddWithValue("$s", sourceId);
            link.ExecuteNonQuery();
        }

        using (var fts = c.CreateCommand())
        {
            fts.Transaction = tx;
            fts.CommandText = """
                INSERT INTO entry_fts(rowid, title, path, value_name, descriptions, category, components, examples, meanings)
                VALUES ((SELECT fts_rowid FROM entry WHERE id = $id), $title, $path, $vn, $desc, $cat, $comp, $ex, $mean);
                """;
            fts.Parameters.AddWithValue("$id", record.Id);
            fts.Parameters.AddWithValue("$title", record.Title ?? string.Empty);
            fts.Parameters.AddWithValue("$path", SplitPathForIndex(record.Target.Path));
            fts.Parameters.AddWithValue("$vn", SplitIdentifier(record.Target.ValueName ?? string.Empty));
            fts.Parameters.AddWithValue("$desc", string.Join("\n", new[]
            {
                record.ShortDescription, record.PlainLanguageDescription, record.TechnicalDescription, record.Purpose,
                record.ModificationImpact, record.Technical.GroupPolicy,
            }.Where(s => !string.IsNullOrWhiteSpace(s))));
            fts.Parameters.AddWithValue("$cat", (record.Category ?? string.Empty) + " " + (record.Owner ?? string.Empty));
            fts.Parameters.AddWithValue("$comp", string.Join("\n", record.AffectedComponents));
            fts.Parameters.AddWithValue("$ex", string.Join("\n", record.Examples.Select(e => $"{e.Title} {e.Description} {e.Setting} {e.Outcome}")));
            fts.Parameters.AddWithValue("$mean", value is null ? string.Empty : string.Join("\n", value.SupportedValues.Select(s => s.Meaning)));
            fts.ExecuteNonQuery();
        }
    }

    /// <summary>Indexes path segments and their CamelCase parts so that "file ext" finds "FileExts".</summary>
    private static string SplitPathForIndex(string path) =>
        string.Join(' ', path.Split('\\', StringSplitOptions.RemoveEmptyEntries).Select(s => s + " " + SplitIdentifier(s)));

    private static string SplitIdentifier(string identifier)
    {
        if (identifier.Length == 0) return identifier;
        var sb = new StringBuilder(identifier.Length + 8);
        for (var i = 0; i < identifier.Length; i++)
        {
            var ch = identifier[i];
            if (i > 0 && char.IsUpper(ch) && char.IsLower(identifier[i - 1])) sb.Append(' ');
            sb.Append(ch);
        }
        return identifier + " " + sb;
    }

    private static long UpsertSource(SqliteConnection c, SqliteTransaction tx, KnowledgeSource s)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO source(identity, title, publisher, url, local_reference, section, authority, acquired_on, verified_on)
            VALUES ($id, $title, $pub, $url, $local, $section, $auth, $acq, $ver)
            ON CONFLICT(identity) DO UPDATE SET title = excluded.title, publisher = excluded.publisher,
                authority = excluded.authority, verified_on = COALESCE(excluded.verified_on, source.verified_on);
            SELECT id FROM source WHERE identity = $id;
            """;
        cmd.Parameters.AddWithValue("$id", s.Identity);
        cmd.Parameters.AddWithValue("$title", s.Title);
        cmd.Parameters.AddWithValue("$pub", Db(s.Publisher));
        cmd.Parameters.AddWithValue("$url", Db(s.Url));
        cmd.Parameters.AddWithValue("$local", Db(s.LocalReference));
        cmd.Parameters.AddWithValue("$section", Db(s.Section));
        cmd.Parameters.AddWithValue("$auth", (int)s.Authority);
        cmd.Parameters.AddWithValue("$acq", Db(s.AcquiredOn is { } a ? Iso(a) : null));
        cmd.Parameters.AddWithValue("$ver", Db(s.VerifiedOn is { } v ? Iso(v) : null));
        return (long)cmd.ExecuteScalar()!;
    }

    private static void DeleteRows(SqliteConnection c, SqliteTransaction tx, string id)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM entry_fts WHERE rowid = (SELECT fts_rowid FROM entry WHERE id = $id); DELETE FROM entry WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        DeleteRows(c, tx, id);
        tx.Commit();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public int DeleteByProvenance(string provenance)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var fts = c.CreateCommand())
        {
            fts.Transaction = tx;
            fts.CommandText = "DELETE FROM entry_fts WHERE rowid IN (SELECT fts_rowid FROM entry WHERE provenance = $p);";
            fts.Parameters.AddWithValue("$p", provenance);
            fts.ExecuteNonQuery();
        }
        int count;
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "DELETE FROM entry WHERE provenance = $p; SELECT changes();";
            cmd.Parameters.AddWithValue("$p", provenance);
            count = Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        tx.Commit();
        if (count > 0) Changed?.Invoke(this, EventArgs.Empty);
        return count;
    }

    /// <summary>
    /// Full-text search. All terms must match; if nothing matches, any term may match. Terms are quoted, so
    /// user input cannot inject FTS5 query syntax.
    /// </summary>
    public IReadOnlyList<KnowledgeSearchHit> Search(string query, int limit = 100)
    {
        var terms = Tokenize(query);
        if (terms.Count == 0) return [];
        var words = terms.Select(t => t.Trim('"', '*')).ToList();
        var hits = SearchCore(string.Join(" AND ", terms), limit, words);
        if (hits.Count == 0 && terms.Count > 1) hits = SearchCore(string.Join(" OR ", terms), limit, words);
        return hits;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "how", "can", "i", "do", "does", "to", "of", "in", "on", "for", "is", "are", "which", "what", "where",
        "my", "me", "and", "or", "with", "by", "be", "it", "this", "that", "registry", "setting", "settings", "windows", "stored", "control", "controls",
    };

    private static List<string> Tokenize(string query)
    {
        var words = new List<string>();
        var sb = new StringBuilder();
        void Flush()
        {
            if (sb.Length == 0) return;
            var w = sb.ToString();
            sb.Clear();
            if (!StopWords.Contains(w)) words.Add("\"" + w.Replace("\"", string.Empty, StringComparison.Ordinal) + "\"*");
        }
        foreach (var ch in query)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            else Flush();
        }
        Flush();
        if (words.Count == 0)
        {
            // Query consisted only of stop words; search them anyway.
            foreach (var w in query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var clean = new string(w.Where(ch => char.IsLetterOrDigit(ch) || ch == '_').ToArray());
                if (clean.Length > 0) words.Add("\"" + clean + "\"*");
            }
        }
        return words.Take(16).ToList();
    }

    private List<KnowledgeSearchHit> SearchCore(string match, int limit, IReadOnlyList<string> words)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT e.data_json, bm25(entry_fts, 6.0, 3.0, 4.0, 2.0, 1.5, 1.5, 1.0, 1.5) AS rank
            FROM entry_fts JOIN entry e ON e.fts_rowid = entry_fts.rowid
            WHERE entry_fts MATCH $q
            ORDER BY e.is_pattern ASC, rank ASC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$q", match);
        cmd.Parameters.AddWithValue("$limit", limit);
        using var r = cmd.ExecuteReader();
        var hits = new List<KnowledgeSearchHit>();
        while (r.Read())
        {
            try
            {
                var record = KnowledgeJson.Deserialize(r.GetString(0));
                hits.Add(new KnowledgeSearchHit(record, r.GetDouble(1), MakeSnippet(record, words)));
            }
            catch (System.Text.Json.JsonException)
            {
            }
        }
        // Prefer exact entries, then best rank; patterns stay in the result list.
        return hits.OrderBy(h => h.Rank).ToList();
    }

    /// <summary>About 16 words of description around the first query word, or the start of the description.</summary>
    public static string? MakeSnippet(KnowledgeRecord record, IReadOnlyList<string> words)
    {
        var text = record.ShortDescription ?? record.PlainLanguageDescription ?? record.TechnicalDescription;
        foreach (var candidate in new[] { record.ShortDescription, record.PlainLanguageDescription, record.TechnicalDescription, record.Purpose })
        {
            if (candidate is not null && words.Any(w => candidate.Contains(w, StringComparison.CurrentCultureIgnoreCase)))
            {
                text = candidate;
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tokens = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var index = Array.FindIndex(tokens, t => words.Any(w => t.Contains(w, StringComparison.CurrentCultureIgnoreCase)));
        var start = Math.Max(0, index < 0 ? 0 : index - 6);
        var take = Math.Min(16, tokens.Length - start);
        var snippet = string.Join(' ', tokens, start, take);
        if (start > 0) snippet = "…" + snippet;
        if (start + take < tokens.Length) snippet += "…";
        return snippet;
    }

    public IReadOnlyList<KnowledgeRevision> GetRevisions(string id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT entry_id, revision, changed_utc, change_source, snapshot_json FROM revision WHERE entry_id = $id ORDER BY revision DESC;";
        cmd.Parameters.AddWithValue("$id", id);
        using var r = cmd.ExecuteReader();
        var list = new List<KnowledgeRevision>();
        while (r.Read()) list.Add(new KnowledgeRevision(r.GetString(0), r.GetInt32(1), ParseIso(r.GetString(2)), r.GetString(3), r.GetString(4)));
        return list;
    }

    public KnowledgeStatistics GetStatistics()
    {
        using var c = Open();
        int Scalar(string sql)
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
        Dictionary<T, int> Group<T>(string column) where T : struct, Enum
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"SELECT {column}, COUNT(*) FROM entry GROUP BY {column};";
            using var r = cmd.ExecuteReader();
            var d = new Dictionary<T, int>();
            while (r.Read()) d[(T)Enum.ToObject(typeof(T), r.GetInt32(0))] = r.GetInt32(1);
            return d;
        }
        return new KnowledgeStatistics(
            Scalar("SELECT COUNT(*) FROM entry;"),
            Scalar("SELECT COUNT(*) FROM entry WHERE kind = 0;"),
            Scalar("SELECT COUNT(*) FROM entry WHERE kind = 1;"),
            Scalar("SELECT COUNT(*) FROM entry WHERE is_pattern = 1;"),
            Group<KnowledgeOrigin>("origin"),
            Group<VerificationStatus>("status"),
            Scalar("SELECT COUNT(*) FROM source;"));
    }

    public IngestionRecord? GetIngestionRecord(string sourcePath)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT source_path, hash, last_modified_utc, ingested_utc, entry_count, status, error FROM ingestion WHERE source_path = $p COLLATE NOCASE;";
        cmd.Parameters.AddWithValue("$p", sourcePath);
        return ReadIngestion(cmd).FirstOrDefault();
    }

    public IReadOnlyList<IngestionRecord> GetIngestionRecords()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT source_path, hash, last_modified_utc, ingested_utc, entry_count, status, error FROM ingestion ORDER BY source_path;";
        return ReadIngestion(cmd);
    }

    private static List<IngestionRecord> ReadIngestion(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<IngestionRecord>();
        while (r.Read())
        {
            list.Add(new IngestionRecord(r.GetString(0), r.GetString(1), ParseIso(r.GetString(2)), ParseIso(r.GetString(3)), r.GetInt32(4), r.GetString(5), GetStringOrNull(r, 6)));
        }
        return list;
    }

    public void SaveIngestionRecord(IngestionRecord record)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ingestion(source_path, hash, last_modified_utc, ingested_utc, entry_count, status, error)
            VALUES ($p, $h, $m, $i, $n, $s, $e)
            ON CONFLICT(source_path) DO UPDATE SET hash = excluded.hash, last_modified_utc = excluded.last_modified_utc,
                ingested_utc = excluded.ingested_utc, entry_count = excluded.entry_count, status = excluded.status, error = excluded.error;
            """;
        cmd.Parameters.AddWithValue("$p", record.SourcePath);
        cmd.Parameters.AddWithValue("$h", record.Hash);
        cmd.Parameters.AddWithValue("$m", Iso(record.LastModifiedUtc));
        cmd.Parameters.AddWithValue("$i", Iso(record.IngestedUtc));
        cmd.Parameters.AddWithValue("$n", record.EntryCount);
        cmd.Parameters.AddWithValue("$s", record.Status);
        cmd.Parameters.AddWithValue("$e", Db(record.Error));
        cmd.ExecuteNonQuery();
    }

    public void ClearIngestion()
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"""
            DELETE FROM entry_fts WHERE rowid IN (SELECT fts_rowid FROM entry WHERE origin = {(int)KnowledgeOrigin.AdministrativeTemplate});
            DELETE FROM entry WHERE origin = {(int)KnowledgeOrigin.AdministrativeTemplate};
            DELETE FROM ingestion;
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RecordPackage(KnowledgePackageInfo package, string manifestJson)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO package(id, name, version, publisher, imported_utc, entry_count, manifest_json)
            VALUES ($id, $n, $v, $p, $t, $c, $m)
            ON CONFLICT(id) DO UPDATE SET name = excluded.name, version = excluded.version, publisher = excluded.publisher,
                imported_utc = excluded.imported_utc, entry_count = excluded.entry_count, manifest_json = excluded.manifest_json;
            """;
        cmd.Parameters.AddWithValue("$id", package.Id);
        cmd.Parameters.AddWithValue("$n", package.Name);
        cmd.Parameters.AddWithValue("$v", package.Version);
        cmd.Parameters.AddWithValue("$p", Db(package.Publisher));
        cmd.Parameters.AddWithValue("$t", Iso(package.ImportedUtc));
        cmd.Parameters.AddWithValue("$c", package.EntryCount);
        cmd.Parameters.AddWithValue("$m", manifestJson);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<KnowledgePackageInfo> GetPackages()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, version, publisher, imported_utc, entry_count FROM package ORDER BY name;";
        using var r = cmd.ExecuteReader();
        var list = new List<KnowledgePackageInfo>();
        while (r.Read()) list.Add(new KnowledgePackageInfo(r.GetString(0), r.GetString(1), r.GetString(2), GetStringOrNull(r, 3), ParseIso(r.GetString(4)), r.GetInt32(5)));
        return list;
    }
}
