using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Data.Sqlite;
using RegLens.Core.Registry;
using RegLens.Persistence;
using RegLens.Registry;

namespace RegLens.Integration.Tests;

/// <summary>
/// Registry integration tests. They only touch an isolated temporary key beneath
/// HKEY_CURRENT_USER\Software\RegLensTests that is removed after each test. They never modify system configuration.
/// </summary>
public sealed class RegistryIntegrationTests : IDisposable
{
    private const RegistryViewKind View = RegistryViewKind.Default;
    private readonly RegistryPath _root;
    private readonly string _tempDir;
    private readonly WindowsRegistryReader _reader = new();
    private readonly WindowsRegistryWriter _writer = new();
    private readonly UserDataRepository _history;
    private readonly AccessModeState _access = new() { IsEditingEnabled = true };
    private readonly RegistryChangeService _changes;

    public RegistryIntegrationTests()
    {
        _root = RegistryPath.Parse(@"HKEY_CURRENT_USER\Software\RegLensTests").Append(Guid.NewGuid().ToString("N"));
        Assert.StartsWith(@"HKEY_CURRENT_USER\Software\RegLensTests\", _root.FullPath);
        _writer.CreateKey(_root, View);
        _tempDir = Path.Combine(Path.GetTempPath(), "RegLensIntegration", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
        _history = new UserDataRepository(Path.Combine(_tempDir, "userdata.db"));
        _history.Initialize();
        _changes = new RegistryChangeService(_reader, _writer, new RegistryBackupStore(Path.Combine(_tempDir, "Backups")), _history, _access);
    }

    public void Dispose()
    {
        try { _writer.DeleteKeyTree(_root, View); } catch (RegistryOperationException) { }
        var parent = _root.Parent!;
        if (_reader.GetKeyInfo(parent, View) is { Exists: true, SubKeyCount: 0, ValueCount: 0 })
        {
            try { _writer.DeleteKeyTree(parent, View); } catch (RegistryOperationException) { }
        }
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_tempDir, true); } catch (IOException) { }
    }

    [Fact]
    public void Subkey_infos_match_per_child_queries()
    {
        _writer.CreateKey(_root.Append("Leaf"), View);
        _writer.CreateKey(_root.Append("Branch").Append("Inner"), View);
        _writer.SetValue(_root.Append("Branch"), RegistryValueData.FromString("v", "x"), View);

        var infos = _reader.GetSubKeyInfos(_root, View).ToDictionary(i => i.Name, i => i.Info);
        Assert.Equal(["Branch", "Leaf"], infos.Keys.Order());
        Assert.Equal(_reader.GetKeyInfo(_root.Append("Branch"), View), infos["Branch"]);
        Assert.Equal(_reader.GetKeyInfo(_root.Append("Leaf"), View), infos["Leaf"]);
        Assert.Equal(1, infos["Branch"].SubKeyCount);
        Assert.Equal(1, infos["Branch"].ValueCount);
        Assert.Equal(0, infos["Leaf"].SubKeyCount);
        Assert.Throws<RegistryOperationException>(() => _reader.GetSubKeyInfos(_root.Append("Missing"), View));
    }

    [Fact]
    public void Reads_and_writes_every_value_type_with_exact_bytes()
    {
        var values = new[]
        {
            RegistryValueData.FromString("", "default"),
            RegistryValueData.FromString("sz", "text"),
            RegistryValueData.FromString("expand", "%TEMP%\\x", RegValueType.ExpandString),
            RegistryValueData.FromDWord("dword", 0xDEADBEEF),
            RegistryValueData.FromQWord("qword", ulong.MaxValue),
            RegistryValueData.FromMultiString("multi", ["a", "b"]),
            new RegistryValueData("binary", 3, [0, 1, 2, 255]),
            new RegistryValueData("none", 0, [9]),
            new RegistryValueData("bigendian", 5, [0, 0, 0, 1]),
            new RegistryValueData("emptybin", 3, []),
            new RegistryValueData("noncanonical", 1, [0x41, 0x00, 0x42]),
            new RegistryValueData("custom", 0x100012, [1, 2, 3]),
        };
        foreach (var v in values) _writer.SetValue(_root, v, View);

        var read = _reader.GetValues(_root, View).ToDictionary(v => v.Name);
        foreach (var v in values)
        {
            Assert.True(read.ContainsKey(v.Name), v.Name);
            Assert.True(v.DataEquals(read[v.Name]), $"{v.Name} did not round-trip");
        }
        Assert.Equal("%TEMP%\\x", read["expand"].GetString());
        Assert.Null(_reader.GetValue(_root, "missing", View));

        var info = _reader.GetKeyInfo(_root, View);
        Assert.True(info.Exists);
        Assert.Equal(values.Length, info.ValueCount);
        Assert.NotNull(info.LastWriteTimeUtc);
    }

    [Fact]
    public void Missing_keys_are_reported_and_access_denied_is_detected()
    {
        var missing = _root.Append("missing");
        Assert.False(_reader.KeyExists(missing, View));
        var ex = Assert.Throws<RegistryOperationException>(() => _reader.GetSubKeyNames(missing, View));
        Assert.Equal(RegistryErrorKind.NotFound, ex.Kind);

        // HKLM\SAM\SAM is readable only by SYSTEM; reading it must not throw from GetKeyInfo.
        var sam = RegistryPath.Parse(@"HKLM\SAM\SAM");
        var info = _reader.GetKeyInfo(sam, View);
        Assert.True(info.AccessDenied || info.Exists);
    }

    [Fact]
    public void Set_value_creates_backup_records_history_and_undo_restores_absence()
    {
        var op = RegistryOperation.SetValue(_root, RegistryValueData.FromDWord("HideFileExt", 0), View);
        var preview = _changes.Prepare(op);
        Assert.True(preview.CanApply);
        Assert.Equal("Value does not exist.", preview.BeforeSummary);

        var change = _changes.Apply(preview);
        Assert.Equal(RegistryChangeStatus.Applied, change.Status);
        Assert.True(File.Exists(change.BackupFile));
        Assert.Equal(0u, _reader.GetValue(_root, "HideFileExt", View)!.GetDWord());
        Assert.Single(_history.GetChanges());

        _changes.Undo(change);
        Assert.Null(_reader.GetValue(_root, "HideFileExt", View));
        Assert.Equal(RegistryChangeStatus.Undone, _history.GetChange(change.Id)!.Status);
    }

    [Fact]
    public void Undo_restores_previous_data_and_type()
    {
        _writer.SetValue(_root, RegistryValueData.FromString("v", "old"), View);
        var change = _changes.Apply(_changes.Prepare(RegistryOperation.SetValue(_root, RegistryValueData.FromDWord("v", 5), View)));
        Assert.Equal(5u, _reader.GetValue(_root, "v", View)!.GetDWord());
        _changes.Undo(change);
        var restored = _reader.GetValue(_root, "v", View)!;
        Assert.Equal((uint)RegValueType.String, restored.RawType);
        Assert.Equal("old", restored.GetString());
    }

    [Fact]
    public void Concurrent_modification_between_preview_and_apply_is_refused()
    {
        _writer.SetValue(_root, RegistryValueData.FromDWord("v", 1), View);
        var preview = _changes.Prepare(RegistryOperation.SetValue(_root, RegistryValueData.FromDWord("v", 2), View));
        _writer.SetValue(_root, RegistryValueData.FromDWord("v", 3), View); // Another process changes the value.

        var ex = Assert.Throws<RegistryOperationException>(() => _changes.Apply(preview));
        Assert.Equal(RegistryErrorKind.ConcurrentModification, ex.Kind);
        Assert.Equal(3u, _reader.GetValue(_root, "v", View)!.GetDWord());
        Assert.Empty(_history.GetChanges());
    }

    [Fact]
    public void Undo_refuses_to_overwrite_later_external_changes()
    {
        var change = _changes.Apply(_changes.Prepare(RegistryOperation.SetValue(_root, RegistryValueData.FromDWord("v", 1), View)));
        _writer.SetValue(_root, RegistryValueData.FromDWord("v", 99), View);
        var ex = Assert.Throws<RegistryOperationException>(() => _changes.Undo(change));
        Assert.Equal(RegistryErrorKind.UndoConflict, ex.Kind);
        Assert.Equal(99u, _reader.GetValue(_root, "v", View)!.GetDWord());
    }

    [Fact]
    public void Delete_key_subtree_backs_up_and_undo_restores_everything()
    {
        var target = _root.Append("Tree");
        _writer.SetValue(target, RegistryValueData.FromString("a", "1"), View);
        _writer.SetValue(target.Append("Child"), RegistryValueData.FromDWord("b", 2), View);
        _writer.SetValue(target.Append("Child").Append("Grandchild"), new RegistryValueData("c", 3, [7, 8]), View);
        var before = _reader.Snapshot(target, View, recursive: true);

        var preview = _changes.Prepare(RegistryOperation.DeleteKey(target, View));
        Assert.True(preview.CanApply);
        var change = _changes.Apply(preview);
        Assert.False(_reader.KeyExists(target, View));
        Assert.True(File.Exists(Path.ChangeExtension(change.BackupFile!, ".reg")));

        _changes.Undo(change);
        var after = _reader.Snapshot(target, View, recursive: true);
        Assert.True(before.ContentEquals(after));
    }

    [Fact]
    public void Undo_of_a_key_deletion_restores_permissions()
    {
        // Only keys inside the test namespace get changed permissions; the current user keeps full control.
        var parent = _root.Append("Secured");
        var child = parent.Append("Child");
        _writer.CreateKey(child, View);
        _writer.SetValue(child, RegistryValueData.FromString("v", "x"), View);
        var users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(child.SubKey, writable: true)!)
        {
            var security = key.GetAccessControl();
            security.AddAccessRule(new RegistryAccessRule(users, RegistryRights.QueryValues, AccessControlType.Allow));
            key.SetAccessControl(security);
        }
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(parent.SubKey, writable: true)!)
        {
            var security = key.GetAccessControl();
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
            key.SetAccessControl(security);
        }
        // Protection and explicit entries are restored; inherited entries are recomputed from the parent.
        string Dacl(RegistryPath p)
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(p.SubKey)!;
            var raw = new RawSecurityDescriptor(key.GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access));
            var explicitAces = raw.DiscretionaryAcl!.Cast<GenericAce>().Where(a => !a.IsInherited)
                .Select(a => a.AceFlags + ":" + (a is CommonAce ca ? ca.AceQualifier + ":" + ca.SecurityIdentifier.Value + "=" + ca.AccessMask : a.AceType.ToString()))
                .Order();
            return ((raw.ControlFlags & ControlFlags.DiscretionaryAclProtected) != 0 ? "D:P " : "D: ") + string.Join(";", explicitAces);
        }
        var parentBefore = Dacl(parent);
        var childBefore = Dacl(child);
        Assert.StartsWith("D:P", parentBefore);

        var change = _changes.Apply(_changes.Prepare(RegistryOperation.DeleteKey(parent, View)));
        Assert.False(_reader.KeyExists(parent, View));
        var backup = new RegistryBackupStore(Path.Combine(_tempDir, "Backups")).Load(change.BackupFile!);
        Assert.NotNull(backup.KeyBefore!.SecurityDescriptor);
        Assert.NotNull(backup.KeyBefore.SubKeys.Single().SecurityDescriptor);

        var result = _changes.Undo(change);
        Assert.True(result.Notes.Count == 0, string.Join(" | ", result.Notes));
        Assert.Equal("x", _reader.GetValue(child, "v", View)!.GetString());
        Assert.Equal(parentBefore, Dacl(parent));
        Assert.Equal(childBefore, Dacl(child));
        Assert.Contains(users.Value, childBefore);
    }

    [Fact]
    public void Create_and_rename_keys_and_values_with_undo()
    {
        var newKey = _root.Append("New Key #1");
        var create = _changes.Apply(_changes.Prepare(RegistryOperation.CreateKey(newKey, View)));
        Assert.True(_reader.KeyExists(newKey, View));
        Assert.False(_changes.Prepare(RegistryOperation.CreateKey(newKey, View)).CanApply);

        var rename = _changes.Apply(_changes.Prepare(RegistryOperation.RenameKey(newKey, "Renamed", View)));
        Assert.True(_reader.KeyExists(_root.Append("Renamed"), View));
        Assert.False(_reader.KeyExists(newKey, View));
        _changes.Undo(rename);
        Assert.True(_reader.KeyExists(newKey, View));

        _writer.SetValue(newKey, RegistryValueData.FromString("Old", "data"), View);
        // Undoing the key creation now conflicts because the key is no longer empty.
        Assert.Equal(RegistryErrorKind.UndoConflict, Assert.Throws<RegistryOperationException>(() => _changes.Undo(create)).Kind);

        var renameValue = _changes.Apply(_changes.Prepare(RegistryOperation.RenameValue(newKey, "Old", "New", View)));
        Assert.Null(_reader.GetValue(newKey, "Old", View));
        Assert.Equal("data", _reader.GetValue(newKey, "New", View)!.GetString());
        _changes.Undo(renameValue);
        Assert.Equal("data", _reader.GetValue(newKey, "Old", View)!.GetString());
        Assert.Null(_reader.GetValue(newKey, "New", View));

        var delete = _changes.Apply(_changes.Prepare(RegistryOperation.DeleteValue(newKey, "Old", View)));
        Assert.Null(_reader.GetValue(newKey, "Old", View));
        _changes.Undo(delete);
        Assert.NotNull(_reader.GetValue(newKey, "Old", View));
    }

    [Fact]
    public void Read_only_mode_blocks_all_modifications()
    {
        _access.IsEditingEnabled = false;
        var preview = _changes.Prepare(RegistryOperation.SetValue(_root, RegistryValueData.FromDWord("v", 1), View));
        var ex = Assert.Throws<RegistryOperationException>(() => _changes.Apply(preview));
        Assert.Equal(RegistryErrorKind.ReadOnlyMode, ex.Kind);
        Assert.Null(_reader.GetValue(_root, "v", View));
    }

    [Fact]
    public void Invalid_operations_are_blocked_in_preview()
    {
        Assert.False(_changes.Prepare(RegistryOperation.DeleteKey(RegistryPath.Root(RegistryHive.CurrentUser), View)).CanApply);
        Assert.False(_changes.Prepare(RegistryOperation.DeleteValue(_root, "missing", View)).CanApply);
        Assert.False(_changes.Prepare(RegistryOperation.SetValue(_root, new RegistryValueData("bad", 4, [1, 2]), View)).CanApply);
        Assert.False(_changes.Prepare(RegistryOperation.RenameValue(_root, "", "x", View)).CanApply);
    }

    [Fact]
    public async Task Search_finds_keys_value_names_and_data_and_can_be_cancelled()
    {
        _writer.SetValue(_root.Append("Alpha").Append("NeedleKey"), RegistryValueData.FromString("Haystack", "contains needle text"), View);
        _writer.SetValue(_root.Append("Beta"), RegistryValueData.FromDWord("NeedleValue", 42), View);

        var matches = new List<RegistrySearchMatch>();
        var search = new RegistrySearchService(_reader);
        var count = await search.SearchAsync(_root, View, new RegistrySearchCriteria("needle"), m => { lock (matches) matches.Add(m); }, null, CancellationToken.None);
        Assert.Equal(3, count);
        Assert.Contains(matches, m => m.Kind == RegistrySearchMatchKind.Key && m.KeyPath.Name == "NeedleKey");
        Assert.Contains(matches, m => m.Kind == RegistrySearchMatchKind.ValueName && m.ValueName == "NeedleValue");
        Assert.Contains(matches, m => m.Kind == RegistrySearchMatchKind.ValueData && m.ValueName == "Haystack");

        var byPath = new List<RegistrySearchMatch>();
        await search.SearchAsync(_root, View, new RegistrySearchCriteria(@"alpha\needlekey", MatchValueNames: false, MatchData: false), byPath.Add, null, CancellationToken.None);
        Assert.Equal("NeedleKey", Assert.Single(byPath).KeyPath.Name);

        var numeric = 0L;
        await search.SearchAsync(_root, View, new RegistrySearchCriteria("42", MatchKeys: false, MatchValueNames: false), _ => numeric++, null, CancellationToken.None);
        Assert.Equal(1, numeric);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            search.SearchAsync(RegistryPath.Root(RegistryHive.LocalMachine), View, new RegistrySearchCriteria("x"), _ => { }, null, cts.Token));
    }

    [Fact]
    public void Backup_store_prunes_old_files()
    {
        var store = new RegistryBackupStore(Path.Combine(_tempDir, "PruneTest"));
        var file = store.Save(new RegistryBackup { KeyPath = _root.FullPath, Description = "test" });
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-100));
        Assert.Equal(1, store.Prune(TimeSpan.FromDays(30)));
        Assert.False(File.Exists(file));
    }
}
