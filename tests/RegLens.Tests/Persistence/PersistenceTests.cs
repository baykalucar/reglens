using Microsoft.Data.Sqlite;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Persistence;

namespace RegLens.Tests.Persistence;

public class PersistenceTests : IDisposable
{
    private readonly TempDatabase _db = new();

    public void Dispose() => _db.Dispose();

    [Fact]
    public void Migrations_set_schema_version_and_are_idempotent()
    {
        using (var c = _db.Knowledge.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "PRAGMA user_version;";
            Assert.Equal((long)_db.Knowledge.SchemaVersion, (long)cmd.ExecuteScalar()!);
        }
        _db.Knowledge.Initialize(); // Second run must not fail or re-apply.
        _db.UserData.Initialize();
    }

    [Fact]
    public void Round_trips_polymorphic_records_with_all_details()
    {
        var record = Records.Value("hide", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", types: "REG_DWORD");
        record.Interpretation = ValueInterpretation.Boolean;
        record.SupportedValues = [new() { Value = "0", Meaning = "Show" }, new() { Value = "1", Meaning = "Hide" }];
        record.Examples = [new() { Title = "Shown", Setting = "Value = 0", Outcome = "Report.pdf" }];
        record.BitmaskFlags = [new() { Mask = "0x1", Meaning = "Flag" }];
        record.DefaultValue = null;
        record.Compatibility = new KnowledgeCompatibility { MinWindowsBuild = 10240 };
        _db.Knowledge.Upsert(record, "test");

        var loaded = Assert.IsType<RegistryValueKnowledge>(_db.Knowledge.GetById("hide"));
        Assert.Equal(ValueInterpretation.Boolean, loaded.Interpretation);
        Assert.Equal(2, loaded.SupportedValues.Count);
        Assert.Equal("Report.pdf", loaded.Examples[0].Outcome);
        Assert.Null(loaded.DefaultValue);
        Assert.Equal(10240, loaded.Compatibility.MinWindowsBuild);
        Assert.Equal(KnowledgeEntryKind.Value, loaded.Kind);

        var exact = _db.Knowledge.GetExact(@"HKEY_CURRENT_USER\SOFTWARE\MICROSOFT\WINDOWS\CURRENTVERSION\EXPLORER\ADVANCED", KnowledgeEntryKind.Value, "hidefileext");
        Assert.Single(exact);
        Assert.Empty(_db.Knowledge.GetExact(@"HKEY_CURRENT_USER\SOFTWARE\MICROSOFT\WINDOWS\CURRENTVERSION\EXPLORER\ADVANCED", KnowledgeEntryKind.Key, null));
    }

    [Fact]
    public void Updates_keep_revisions()
    {
        var record = Records.Key("k", @"HKEY_CURRENT_USER\Software\A");
        _db.Knowledge.Upsert(record, "first");
        record.ShortDescription = "Changed";
        _db.Knowledge.Upsert(record, "second");

        var loaded = _db.Knowledge.GetById("k")!;
        Assert.Equal("Changed", loaded.ShortDescription);
        Assert.Equal(2, loaded.Revision);
        var revisions = _db.Knowledge.GetRevisions("k");
        Assert.Single(revisions);
        Assert.Equal(1, revisions[0].Revision);
        Assert.Contains("Key k", revisions[0].SnapshotJson);
    }

    [Fact]
    public void Full_text_search_finds_entries_by_meaning_not_name()
    {
        var record = Records.Value("hide", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt");
        record.ShortDescription = "Controls whether File Explorer hides extensions for known file types.";
        record.SupportedValues = [new() { Value = "0", Meaning = "Show known file extensions." }];
        var run = Records.Key("run", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run");
        run.ShortDescription = "Programs that start automatically when you sign in.";
        run.Category = "Application startup";
        _db.Knowledge.UpsertMany([record, run], "test");

        Assert.Equal("hide", _db.Knowledge.Search("file extension visibility").First().Record.Id);
        Assert.Equal("hide", _db.Knowledge.Search("How can I show file extensions?").First().Record.Id);
        Assert.Equal("run", _db.Knowledge.Search("startup applications").First().Record.Id);
        Assert.Equal("hide", _db.Knowledge.Search("hide file ext").First().Record.Id);
        Assert.Empty(_db.Knowledge.Search("\"; DROP TABLE entry; --"));
        Assert.Empty(_db.Knowledge.Search("   "));
        Assert.NotNull(_db.Knowledge.GetById("run"));
    }

    [Fact]
    public void Delete_by_provenance_and_statistics()
    {
        var a = Records.Key("a", @"HKEY_CURRENT_USER\Software\A");
        a.Provenance = "admx:x";
        a.Origin = KnowledgeOrigin.AdministrativeTemplate;
        var b = Records.Key("b", @"HKEY_CURRENT_USER\Software\B", pattern: false);
        _db.Knowledge.UpsertMany([a, b], "test");

        var stats = _db.Knowledge.GetStatistics();
        Assert.Equal(2, stats.TotalEntries);
        Assert.Equal(1, stats.ByOrigin[KnowledgeOrigin.AdministrativeTemplate]);
        Assert.Equal(1, stats.Sources);

        Assert.Equal(1, _db.Knowledge.DeleteByProvenance("admx:x"));
        Assert.Null(_db.Knowledge.GetById("a"));
        Assert.DoesNotContain(_db.Knowledge.Search("Key a"), h => h.Record.Id == "a");
    }

    [Fact]
    public void Ingestion_records_round_trip()
    {
        var now = DateTimeOffset.UtcNow;
        _db.Knowledge.SaveIngestionRecord(new IngestionRecord(@"C:\Windows\PolicyDefinitions\a.admx", "abc", now, now, 3, "Ingested", null));
        var r = _db.Knowledge.GetIngestionRecord(@"c:\windows\policydefinitions\A.ADMX");
        Assert.NotNull(r);
        Assert.Equal(3, r!.EntryCount);
        _db.Knowledge.ClearIngestion();
        Assert.Empty(_db.Knowledge.GetIngestionRecords());
    }

    [Fact]
    public void User_data_favorites_history_changes_preferences_and_counters()
    {
        var fav = _db.UserData.AddFavorite("Run", @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", "Startup");
        Assert.Single(_db.UserData.GetFavorites());
        _db.UserData.UpdateFavorite(fav.Id, " Startup programs ", "  ");
        var updated = Assert.Single(_db.UserData.GetFavorites());
        Assert.Equal("Startup programs", updated.Name);
        Assert.Null(updated.Folder);
        _db.UserData.UpdateFavorite(fav.Id, "Run", "Startup");
        Assert.Equal("Startup", Assert.Single(_db.UserData.GetFavorites()).Folder);
        _db.UserData.RemoveFavorite(fav.Id);
        Assert.Empty(_db.UserData.GetFavorites());

        _db.UserData.AddHistory(@"HKEY_CURRENT_USER\A");
        _db.UserData.AddHistory(@"HKEY_CURRENT_USER\B");
        _db.UserData.AddHistory(@"HKEY_CURRENT_USER\A");
        var history = _db.UserData.GetRecentHistory();
        Assert.Equal(2, history.Count);
        _db.UserData.ClearHistory();
        Assert.Empty(_db.UserData.GetRecentHistory());

        var change = new RegistryChange { KeyPath = @"HKEY_CURRENT_USER\A", Description = "d", Status = RegistryChangeStatus.Applied, BackupId = Guid.NewGuid() };
        _db.UserData.AddChange(change);
        change.Status = RegistryChangeStatus.Undone;
        change.UndoneUtc = DateTimeOffset.UtcNow;
        _db.UserData.UpdateChange(change);
        var loaded = _db.UserData.GetChange(change.Id)!;
        Assert.Equal(RegistryChangeStatus.Undone, loaded.Status);
        Assert.NotNull(loaded.UndoneUtc);

        _db.UserData.SetPreference("theme", "Dark");
        _db.UserData.SetPreference("theme", "Light");
        Assert.Equal("Light", _db.UserData.GetPreference("theme"));
        _db.UserData.SetCounter("ai", 5);
        Assert.Equal(5, _db.UserData.GetCounter("ai"));
        Assert.Equal(0, _db.UserData.GetCounter("missing"));
    }

    [Fact]
    public void Corrupt_database_is_moved_aside_and_recreated()
    {
        var path = Path.Combine(_db.Directory, "corrupt.db");
        File.WriteAllBytes(path, Enumerable.Repeat((byte)0x42, 8192).ToArray());
        var repo = new KnowledgeRepository(path);
        repo.Initialize();
        Assert.NotNull(repo.RecoveryNotice);
        Assert.Single(Directory.GetFiles(_db.Directory, "corrupt.db.corrupt-*"));
        repo.Upsert(Records.Key("k", @"HKEY_CURRENT_USER\A"), "test");
        Assert.NotNull(repo.GetById("k"));
        SqliteConnection.ClearAllPools();
    }
}
