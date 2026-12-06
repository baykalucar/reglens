using System.Globalization;
using RegLens.Registry.Resources;
using System.Text.Json;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;

namespace RegLens.Registry;

/// <summary>Persists backups as JSON (exact raw data) plus a companion .reg file for key backups.</summary>
public sealed class RegistryBackupStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public RegistryBackupStore(string directory)
    {
        Directory = directory;
    }

    public string Directory { get; }

    /// <summary>Writes the backup and verifies that it can be read back. Throws on failure.</summary>
    public string Save(RegistryBackup backup)
    {
        try
        {
            var folder = Path.Combine(Directory, backup.CreatedUtc.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
            System.IO.Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, backup.Id.ToString("N") + ".json");
            backup.FilePath = file;
            var json = JsonSerializer.Serialize(backup, JsonOptions);
            var temp = file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, file, overwrite: true);

            // Read back to make sure the backup is usable before any modification happens.
            var roundTrip = Load(file);
            if (roundTrip.Id != backup.Id) throw new IOException(Strings.TheBackupFileCouldNotBe_7772);

            if (backup.KeyBefore is { Exists: true } snapshot)
            {
                RegFileWriter.WriteFile(Path.ChangeExtension(file, ".reg"), [snapshot]);
            }
            return file;
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw new RegistryOperationException(RegistryErrorKind.BackupFailed, string.Format(CultureInfo.CurrentCulture, Strings.TheBackupCouldNotBeCreatedFormat, ex.Message), inner: ex);
        }
    }

    public RegistryBackup Load(string file)
    {
        var json = File.ReadAllText(file);
        return JsonSerializer.Deserialize<RegistryBackup>(json, JsonOptions)
               ?? throw new InvalidDataException(Strings.TheBackupFileIsEmpty);
    }

    /// <summary>Deletes backup files older than the retention period. Returns the number of files removed.</summary>
    public int Prune(TimeSpan retention)
    {
        if (!System.IO.Directory.Exists(Directory)) return 0;
        var removed = 0;
        var cutoff = DateTime.UtcNow - retention;
        foreach (var file in System.IO.Directory.EnumerateFiles(Directory, "*.*", SearchOption.AllDirectories))
        {
            if (File.GetLastWriteTimeUtc(file) < cutoff)
            {
                try { File.Delete(file); removed++; } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return removed;
    }
}
