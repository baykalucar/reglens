using System.Globalization;
using RegLens.Persistence.Resources;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace RegLens.Persistence;

/// <summary>
/// A SQLite database file with versioned, transactional migrations tracked in <c>PRAGMA user_version</c>.
/// A corrupt database file is moved aside and recreated; the event is reported through <see cref="RecoveryNotice"/>.
/// </summary>
public abstract class SqliteDatabase
{
    private readonly string _connectionString;

    protected SqliteDatabase(string filePath, ILogger? logger)
    {
        FilePath = filePath;
        Logger = logger ?? NullLogger.Instance;
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = filePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = true,
        }.ToString();
    }

    public string FilePath { get; }

    /// <summary>Set when the database had to be recreated because it was unreadable.</summary>
    public string? RecoveryNotice { get; private set; }

    protected ILogger Logger { get; }

    /// <summary>Ordered schema migrations; index 0 upgrades version 0 to 1.</summary>
    protected abstract IReadOnlyList<string> Migrations { get; }

    public int SchemaVersion => Migrations.Count;

    public void Initialize()
    {
        try
        {
            Migrate();
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 11 or 26) // SQLITE_CORRUPT, SQLITE_NOTADB
        {
            Logger.LogError(ex, "Database {File} is corrupt; recreating it", Path.GetFileName(FilePath));
            SqliteConnection.ClearAllPools();
            var aside = FilePath + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", System.Globalization.CultureInfo.InvariantCulture);
            File.Move(FilePath, aside);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                if (File.Exists(FilePath + suffix)) File.Delete(FilePath + suffix);
            }
            RecoveryNotice = string.Format(CultureInfo.CurrentCulture, Strings.TheDatabaseWasUnreadableAndHas_c143Format, Path.GetFileName(FilePath), Path.GetFileName(aside));
            Migrate();
        }
    }

    private void Migrate()
    {
        using var connection = Open();
        using (var check = connection.CreateCommand())
        {
            check.CommandText = "PRAGMA quick_check;";
            var result = check.ExecuteScalar() as string;
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new SqliteException("Database integrity check failed: " + result, 11);
        }

        var version = GetUserVersion(connection);
        if (version > Migrations.Count)
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, Strings.WasCreatedByANewerVersion_69a3Format, Path.GetFileName(FilePath), version));

        for (var i = version; i < Migrations.Count; i++)
        {
            using var tx = connection.BeginTransaction();
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = Migrations[i];
                cmd.ExecuteNonQuery();
            }
            using (var cmd = connection.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = $"PRAGMA user_version = {i + 1};";
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            Logger.LogInformation("Migrated {File} to schema version {Version}", Path.GetFileName(FilePath), i + 1);
        }
    }

    private static int GetUserVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA synchronous = NORMAL; PRAGMA busy_timeout = 5000;";
            cmd.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            // Release the file handle so that a damaged file can be moved aside.
            connection.Dispose();
            SqliteConnection.ClearPool(connection);
            throw;
        }
    }

    /// <summary>Runs VACUUM and ANALYZE.</summary>
    public void Compact()
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA optimize; VACUUM; ANALYZE;";
        cmd.ExecuteNonQuery();
    }

    protected static object Db(object? value) => value ?? DBNull.Value;

    protected static string? GetStringOrNull(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}
