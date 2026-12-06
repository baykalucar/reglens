using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Persistence;

/// <summary>Operational user data (favorites, history, change log, preferences) in <c>userdata.db</c>.</summary>
public sealed class UserDataRepository : SqliteDatabase, IUserDataRepository
{
    private const int MaxHistoryRows = 2000;

    public UserDataRepository(string filePath, ILogger<UserDataRepository>? logger = null) : base(filePath, logger)
    {
    }

    protected override IReadOnlyList<string> Migrations { get; } =
    [
        """
        CREATE TABLE favorite (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            path TEXT NOT NULL,
            folder TEXT NULL,
            created_utc TEXT NOT NULL
        );
        CREATE TABLE history (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            path TEXT NOT NULL,
            visited_utc TEXT NOT NULL
        );
        CREATE INDEX ix_history_visited ON history(visited_utc);
        CREATE TABLE change_history (
            id TEXT PRIMARY KEY,
            batch_id TEXT NULL,
            timestamp_utc TEXT NOT NULL,
            operation INTEGER NOT NULL,
            key_path TEXT NOT NULL,
            value_name TEXT NULL,
            view INTEGER NOT NULL,
            description TEXT NOT NULL,
            before_summary TEXT NULL,
            after_summary TEXT NULL,
            risk INTEGER NOT NULL,
            backup_id TEXT NULL,
            backup_file TEXT NULL,
            status INTEGER NOT NULL,
            error TEXT NULL,
            undone_utc TEXT NULL
        );
        CREATE INDEX ix_change_time ON change_history(timestamp_utc);
        CREATE TABLE preference (key TEXT PRIMARY KEY, value TEXT NOT NULL);
        CREATE TABLE counter (key TEXT PRIMARY KEY, value INTEGER NOT NULL);
        """,
    ];

    private static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseIso(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    public IReadOnlyList<Favorite> GetFavorites()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id, name, path, folder, created_utc FROM favorite ORDER BY folder COLLATE NOCASE, name COLLATE NOCASE;";
        using var r = cmd.ExecuteReader();
        var list = new List<Favorite>();
        while (r.Read()) list.Add(new Favorite(r.GetInt64(0), r.GetString(1), r.GetString(2), GetStringOrNull(r, 3), ParseIso(r.GetString(4))));
        return list;
    }

    public Favorite AddFavorite(string name, string path, string? folder)
    {
        var created = DateTimeOffset.UtcNow;
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO favorite(name, path, folder, created_utc) VALUES ($n, $p, $f, $c); SELECT last_insert_rowid();";
        cmd.Parameters.AddWithValue("$n", name);
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$f", Db(string.IsNullOrWhiteSpace(folder) ? null : folder.Trim()));
        cmd.Parameters.AddWithValue("$c", Iso(created));
        var id = (long)cmd.ExecuteScalar()!;
        return new Favorite(id, name, path, folder, created);
    }

    public void RemoveFavorite(long id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM favorite WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void UpdateFavorite(long id, string name, string? folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE favorite SET name = $n, folder = $f WHERE id = $id;";
        cmd.Parameters.AddWithValue("$n", name.Trim());
        cmd.Parameters.AddWithValue("$f", Db(string.IsNullOrWhiteSpace(folder) ? null : folder.Trim()));
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void AddHistory(string path)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO history(path, visited_utc) VALUES ($p, $t);
            DELETE FROM history WHERE id <= (SELECT MAX(id) FROM history) - $max;
            """;
        cmd.Parameters.AddWithValue("$p", path);
        cmd.Parameters.AddWithValue("$t", Iso(DateTimeOffset.UtcNow));
        cmd.Parameters.AddWithValue("$max", MaxHistoryRows);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<HistoryEntry> GetRecentHistory(int limit = 25)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT path, MAX(visited_utc) AS last FROM history
            GROUP BY path COLLATE NOCASE ORDER BY last DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", limit);
        using var r = cmd.ExecuteReader();
        var list = new List<HistoryEntry>();
        while (r.Read()) list.Add(new HistoryEntry(r.GetString(0), ParseIso(r.GetString(1))));
        return list;
    }

    public void ClearHistory()
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM history;";
        cmd.ExecuteNonQuery();
    }

    public void AddChange(RegistryChange change)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO change_history(id, batch_id, timestamp_utc, operation, key_path, value_name, view, description,
                before_summary, after_summary, risk, backup_id, backup_file, status, error, undone_utc)
            VALUES ($id, $batch, $ts, $op, $path, $vn, $view, $desc, $before, $after, $risk, $bid, $bfile, $status, $err, $undone);
            """;
        Bind(cmd, change);
        cmd.ExecuteNonQuery();
    }

    public void UpdateChange(RegistryChange change)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE change_history SET status = $status, error = $err, undone_utc = $undone WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", change.Id.ToString());
        cmd.Parameters.AddWithValue("$status", (int)change.Status);
        cmd.Parameters.AddWithValue("$err", Db(change.Error));
        cmd.Parameters.AddWithValue("$undone", Db(change.UndoneUtc is { } u ? Iso(u) : null));
        cmd.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand cmd, RegistryChange change)
    {
        cmd.Parameters.AddWithValue("$id", change.Id.ToString());
        cmd.Parameters.AddWithValue("$batch", Db(change.BatchId?.ToString()));
        cmd.Parameters.AddWithValue("$ts", Iso(change.TimestampUtc));
        cmd.Parameters.AddWithValue("$op", (int)change.Operation);
        cmd.Parameters.AddWithValue("$path", change.KeyPath);
        cmd.Parameters.AddWithValue("$vn", Db(change.ValueName));
        cmd.Parameters.AddWithValue("$view", (int)change.View);
        cmd.Parameters.AddWithValue("$desc", change.Description);
        cmd.Parameters.AddWithValue("$before", Db(change.BeforeSummary));
        cmd.Parameters.AddWithValue("$after", Db(change.AfterSummary));
        cmd.Parameters.AddWithValue("$risk", (int)change.Risk);
        cmd.Parameters.AddWithValue("$bid", Db(change.BackupId?.ToString()));
        cmd.Parameters.AddWithValue("$bfile", Db(change.BackupFile));
        cmd.Parameters.AddWithValue("$status", (int)change.Status);
        cmd.Parameters.AddWithValue("$err", Db(change.Error));
        cmd.Parameters.AddWithValue("$undone", Db(change.UndoneUtc is { } u ? Iso(u) : null));
    }

    public IReadOnlyList<RegistryChange> GetChanges(int limit = 500)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = SelectChanges + " ORDER BY timestamp_utc DESC LIMIT $limit;";
        cmd.Parameters.AddWithValue("$limit", limit);
        return ReadChanges(cmd);
    }

    public RegistryChange? GetChange(Guid id)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = SelectChanges + " WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id.ToString());
        return ReadChanges(cmd).FirstOrDefault();
    }

    private const string SelectChanges = """
        SELECT id, batch_id, timestamp_utc, operation, key_path, value_name, view, description, before_summary, after_summary,
               risk, backup_id, backup_file, status, error, undone_utc FROM change_history
        """;

    private static List<RegistryChange> ReadChanges(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<RegistryChange>();
        while (r.Read())
        {
            list.Add(new RegistryChange
            {
                Id = Guid.Parse(r.GetString(0)),
                BatchId = r.IsDBNull(1) ? null : Guid.Parse(r.GetString(1)),
                TimestampUtc = ParseIso(r.GetString(2)),
                Operation = (RegistryOperationKind)r.GetInt32(3),
                KeyPath = r.GetString(4),
                ValueName = GetStringOrNull(r, 5),
                View = (RegistryViewKind)r.GetInt32(6),
                Description = r.GetString(7),
                BeforeSummary = GetStringOrNull(r, 8),
                AfterSummary = GetStringOrNull(r, 9),
                Risk = (RiskLevel)r.GetInt32(10),
                BackupId = r.IsDBNull(11) ? null : Guid.Parse(r.GetString(11)),
                BackupFile = GetStringOrNull(r, 12),
                Status = (RegistryChangeStatus)r.GetInt32(13),
                Error = GetStringOrNull(r, 14),
                UndoneUtc = r.IsDBNull(15) ? null : ParseIso(r.GetString(15)),
            });
        }
        return list;
    }

    public string? GetPreference(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM preference WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetPreference(string key, string value)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO preference(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }

    public long GetCounter(string key)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT value FROM counter WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() is long v ? v : 0;
    }

    public void SetCounter(string key, long value)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO counter(key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }
}
