using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Core.Safety;

namespace RegLens.Registry;

/// <summary>A validated, not yet applied modification, together with the state it was prepared against.</summary>
public sealed class ChangePreview
{
    public required RegistryOperation Operation { get; init; }
    public required RiskAssessment Risk { get; init; }
    public required string Description { get; init; }
    public required string BeforeSummary { get; init; }
    public required string AfterSummary { get; init; }
    public required BackupScope BackupScope { get; init; }
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public string? BlockingReason { get; init; }
    public bool CanApply => BlockingReason is null;

    internal bool KeyExisted { get; init; }
    internal RegistryValueData? ValueBefore { get; init; }
    internal RegistryKeySnapshot? KeyBefore { get; init; }
}

/// <summary>
/// Deterministic execution layer for registry modifications: validate, read current state, assess risk,
/// back up, apply after explicit approval, verify and record history. Supports undo with conflict detection.
/// This is the only component that calls <see cref="IRegistryWriter"/>.
/// </summary>
public sealed class RegistryChangeService
{
    private readonly IRegistryReader _reader;
    private readonly IRegistryWriter _writer;
    private readonly RegistryBackupStore _backups;
    private readonly IUserDataRepository _history;
    private readonly AccessModeState _accessMode;
    private readonly ILogger _logger;

    public RegistryChangeService(IRegistryReader reader, IRegistryWriter writer, RegistryBackupStore backups, IUserDataRepository history,
        AccessModeState accessMode, ILogger<RegistryChangeService>? logger = null)
    {
        _reader = reader;
        _writer = writer;
        _backups = backups;
        _history = history;
        _accessMode = accessMode;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    public event EventHandler<RegistryChange>? ChangeRecorded;

    /// <summary>Workflow steps 1-6: validate, read the current state, assess risk, plan the backup and describe the change.</summary>
    public ChangePreview Prepare(RegistryOperation op, RiskLevel knowledgeRisk = RiskLevel.Unknown)
    {
        var risk = RiskClassifier.Classify(op.KeyPath, op.Kind, knowledgeRisk);
        var warnings = new List<string>();
        var keyInfo = _reader.GetKeyInfo(op.KeyPath, op.View);
        if (keyInfo.AccessDenied)
            warnings.Add("Access to this key is currently denied. The operation will probably fail unless RegLens runs with sufficient permissions.");

        switch (op.Kind)
        {
            case RegistryOperationKind.CreateKey:
            {
                string? blocking = null;
                if (op.KeyPath.IsHiveRoot) blocking = "Root keys cannot be created.";
                else if (keyInfo.Exists) blocking = "A key with this name already exists.";
                else if (op.KeyPath.Parent is { } parent && !_reader.KeyExists(parent, op.View)) warnings.Add("Missing parent keys will also be created.");
                return Build(op, risk, warnings, blocking, BackupScope.Key, keyInfo.Exists,
                    "Key does not exist.", $"Key {op.KeyPath.FullPath} exists (empty).");
            }
            case RegistryOperationKind.DeleteKey:
            {
                if (op.KeyPath.IsHiveRoot) return Blocked(op, risk, "Root keys cannot be deleted.");
                if (!keyInfo.Exists) return Blocked(op, risk, "The key does not exist.");
                // Permissions are part of the backup so that undo can restore them with the keys.
                var snapshot = _reader.Snapshot(op.KeyPath, op.View, recursive: true, includeSecurity: true);
                var blocking = snapshot.IsComplete
                    ? null
                    : "A complete backup of this key cannot be created, so it will not be deleted. " + string.Join(" ", snapshot.Problems.Distinct().Take(3));
                return Build(op, risk, warnings, blocking, BackupScope.Subtree, true,
                    $"Key exists with {snapshot.CountKeys() - 1} subkey(s) and {snapshot.CountValues()} value(s) in total.",
                    "Key and all of its subkeys are deleted.", keyBefore: snapshot);
            }
            case RegistryOperationKind.RenameKey:
            {
                if (op.KeyPath.IsHiveRoot) return Blocked(op, risk, "Root keys cannot be renamed.");
                if (!keyInfo.Exists) return Blocked(op, risk, "The key does not exist.");
                if (string.IsNullOrWhiteSpace(op.NewName)) return Blocked(op, risk, "The new name is empty.");
                try { RegistryPath.ValidateSegment(op.NewName); }
                catch (ArgumentException ex) { return Blocked(op, risk, ex.Message); }
                var target = op.KeyPath.WithLastSegment(op.NewName);
                if (!string.Equals(op.NewName, op.KeyPath.Name, StringComparison.OrdinalIgnoreCase) && _reader.KeyExists(target, op.View))
                    return Blocked(op, risk, $"A key named '{op.NewName}' already exists.");
                var snapshot = _reader.Snapshot(op.KeyPath, op.View, recursive: false);
                warnings.Add("Applications that reference the old key name will no longer find it.");
                return Build(op, risk, warnings, null, BackupScope.Key, true, op.KeyPath.FullPath, target.FullPath, keyBefore: snapshot);
            }
            case RegistryOperationKind.SetValue:
            {
                if (op.NewValue is null) return Blocked(op, risk, "No value data was supplied.");
                if (ValidateData(op.NewValue) is { } invalid) return Blocked(op, risk, invalid);
                var before = keyInfo.Exists && !keyInfo.AccessDenied ? _reader.GetValue(op.KeyPath, op.NewValue.Name, op.View) : null;
                if (!keyInfo.Exists) warnings.Add("The key does not exist and will be created.");
                if (before is not null && before.RawType != op.NewValue.RawType)
                    warnings.Add($"The data type changes from {before.TypeName} to {op.NewValue.TypeName}.");
                if (before is not null && before.DataEquals(op.NewValue))
                    warnings.Add("The new data is identical to the current data.");
                return Build(op, risk, warnings, null, BackupScope.Value, keyInfo.Exists,
                    before is null ? "Value does not exist." : Summarize(before), Summarize(op.NewValue), valueBefore: before);
            }
            case RegistryOperationKind.DeleteValue:
            {
                var before = keyInfo.Exists ? _reader.GetValue(op.KeyPath, op.ValueName ?? string.Empty, op.View) : null;
                if (before is null) return Blocked(op, risk, "The value does not exist.");
                return Build(op, risk, warnings, null, BackupScope.Value, true, Summarize(before), "Value is deleted.", valueBefore: before);
            }
            case RegistryOperationKind.RenameValue:
            {
                if (string.IsNullOrEmpty(op.ValueName)) return Blocked(op, risk, "The default value cannot be renamed.");
                if (string.IsNullOrEmpty(op.NewName)) return Blocked(op, risk, "The new name is empty.");
                var before = keyInfo.Exists ? _reader.GetValue(op.KeyPath, op.ValueName, op.View) : null;
                if (before is null) return Blocked(op, risk, "The value does not exist.");
                if (!string.Equals(op.NewName, op.ValueName, StringComparison.OrdinalIgnoreCase) && _reader.GetValue(op.KeyPath, op.NewName, op.View) is not null)
                    return Blocked(op, risk, $"A value named '{op.NewName}' already exists.");
                warnings.Add("Applications that read the old value name will no longer find it.");
                return Build(op, risk, warnings, null, BackupScope.Value, true,
                    $"'{op.ValueName}' = {Summarize(before)}", $"'{op.NewName}' = {Summarize(before)}", valueBefore: before);
            }
            default:
                return Blocked(op, risk, "The operation is not supported.");
        }
    }

    private static ChangePreview Blocked(RegistryOperation op, RiskAssessment risk, string reason) =>
        Build(op, risk, [], reason, BackupScope.Value, false, "-", "-");

    private static ChangePreview Build(RegistryOperation op, RiskAssessment risk, List<string> warnings, string? blocking, BackupScope scope,
        bool keyExisted, string before, string after, RegistryValueData? valueBefore = null, RegistryKeySnapshot? keyBefore = null) =>
        new()
        {
            Operation = op,
            Risk = risk,
            Description = op.Describe(),
            BeforeSummary = before,
            AfterSummary = after,
            BackupScope = scope,
            Warnings = warnings,
            BlockingReason = blocking,
            KeyExisted = keyExisted,
            ValueBefore = valueBefore,
            KeyBefore = keyBefore,
        };

    public static string? ValidateData(RegistryValueData value) => value.RawType switch
    {
        (uint)RegValueType.DWord or (uint)RegValueType.DWordBigEndian when value.Data.Length != 4 => "DWORD data must be exactly 4 bytes.",
        (uint)RegValueType.QWord when value.Data.Length != 8 => "QWORD data must be exactly 8 bytes.",
        _ when value.Data.Length > 1024 * 1024 => "Value data larger than 1 MB is not supported.",
        _ => null,
    };

    public static string Summarize(RegistryValueData value) => $"{value.TypeName}: {RegistryValueFormatter.FormatForList(value, 200)}";

    /// <summary>
    /// Workflow steps 7-10: apply the previewed change, verify the result and record it. The caller must have
    /// obtained explicit user approval for <paramref name="preview"/>.
    /// </summary>
    public RegistryChange Apply(ChangePreview preview, Guid? batchId = null)
    {
        if (!_accessMode.IsEditingEnabled)
            throw new RegistryOperationException(RegistryErrorKind.ReadOnlyMode, "Registry editing is disabled. Enable editing before modifying the registry.");
        if (!preview.CanApply)
            throw new RegistryOperationException(RegistryErrorKind.InvalidData, preview.BlockingReason!);

        var op = preview.Operation;
        DetectConcurrentChanges(preview);

        var backup = new RegistryBackup
        {
            View = op.View,
            Scope = preview.BackupScope,
            Operation = op.Kind,
            Description = preview.Description,
            KeyPath = op.KeyPath.FullPath,
            ValueName = op.ValueName,
            NewName = op.NewName,
            KeyExisted = preview.KeyExisted,
            ValueExisted = preview.ValueBefore is not null,
            ValueBefore = preview.ValueBefore is null ? null : RegistryValueSnapshot.From(preview.ValueBefore),
            ValueAfter = op.NewValue is null ? null : RegistryValueSnapshot.From(op.NewValue),
            KeyBefore = preview.KeyBefore,
            IsComplete = preview.KeyBefore?.IsComplete ?? true,
        };
        if (!backup.IsComplete)
            throw new RegistryOperationException(RegistryErrorKind.BackupFailed, "A complete backup could not be created; the change was not applied.");

        var backupFile = _backups.Save(backup);

        var change = new RegistryChange
        {
            BatchId = batchId,
            Operation = op.Kind,
            KeyPath = op.KeyPath.FullPath,
            ValueName = op.ValueName,
            View = op.View,
            Description = preview.Description,
            BeforeSummary = preview.BeforeSummary,
            AfterSummary = preview.AfterSummary,
            Risk = preview.Risk.Level,
            BackupId = backup.Id,
            BackupFile = backupFile,
        };

        try
        {
            Execute(op);
            Verify(op);
            change.Status = RegistryChangeStatus.Applied;
            _logger.LogInformation("Applied {Operation} in {Hive} (backup {BackupId})", op.Kind, op.KeyPath.Hive, backup.Id);
        }
        catch (Exception ex)
        {
            change.Status = RegistryChangeStatus.Failed;
            change.Error = ex.Message;
            _history.AddChange(change);
            ChangeRecorded?.Invoke(this, change);
            _logger.LogWarning("Failed {Operation} in {Hive}: {Error}", op.Kind, op.KeyPath.Hive, ex.Message);
            throw ex as RegistryOperationException ?? RegistryHandles.Map(ex, op.KeyPath);
        }

        _history.AddChange(change);
        ChangeRecorded?.Invoke(this, change);
        return change;
    }

    private void DetectConcurrentChanges(ChangePreview preview)
    {
        var op = preview.Operation;
        var conflict = false;
        switch (op.Kind)
        {
            case RegistryOperationKind.CreateKey:
                conflict = _reader.KeyExists(op.KeyPath, op.View);
                break;
            case RegistryOperationKind.DeleteKey:
                conflict = preview.KeyBefore is null || !_reader.Snapshot(op.KeyPath, op.View, recursive: true).ContentEquals(preview.KeyBefore);
                break;
            case RegistryOperationKind.RenameKey:
                conflict = preview.KeyBefore is null || !_reader.Snapshot(op.KeyPath, op.View, recursive: false).ContentEquals(preview.KeyBefore);
                break;
            case RegistryOperationKind.SetValue:
            case RegistryOperationKind.DeleteValue:
            case RegistryOperationKind.RenameValue:
            {
                var keyExists = _reader.KeyExists(op.KeyPath, op.View);
                var current = keyExists ? _reader.GetValue(op.KeyPath, op.ValueName ?? string.Empty, op.View) : null;
                conflict = preview.ValueBefore is null ? current is not null : !preview.ValueBefore.DataEquals(current);
                if (!preview.KeyExisted && keyExists) conflict = true;
                break;
            }
        }
        if (conflict)
        {
            throw new RegistryOperationException(RegistryErrorKind.ConcurrentModification,
                "The registry entry was changed by another process after the change was previewed. Review the current state and try again.");
        }
    }

    private void Execute(RegistryOperation op)
    {
        switch (op.Kind)
        {
            case RegistryOperationKind.CreateKey: _writer.CreateKey(op.KeyPath, op.View); break;
            case RegistryOperationKind.DeleteKey: _writer.DeleteKeyTree(op.KeyPath, op.View); break;
            case RegistryOperationKind.RenameKey: _writer.RenameKey(op.KeyPath, op.NewName!, op.View); break;
            case RegistryOperationKind.SetValue: _writer.SetValue(op.KeyPath, op.NewValue!, op.View); break;
            case RegistryOperationKind.DeleteValue: _writer.DeleteValue(op.KeyPath, op.ValueName ?? string.Empty, op.View); break;
            case RegistryOperationKind.RenameValue:
            {
                var value = _reader.GetValue(op.KeyPath, op.ValueName!, op.View)
                            ?? throw new RegistryOperationException(RegistryErrorKind.NotFound, "The value no longer exists.");
                _writer.SetValue(op.KeyPath, value.WithName(op.NewName!), op.View);
                if (!string.Equals(op.ValueName, op.NewName, StringComparison.OrdinalIgnoreCase))
                    _writer.DeleteValue(op.KeyPath, op.ValueName!, op.View);
                break;
            }
        }
    }

    private void Verify(RegistryOperation op)
    {
        var ok = op.Kind switch
        {
            RegistryOperationKind.CreateKey => _reader.KeyExists(op.KeyPath, op.View),
            RegistryOperationKind.DeleteKey => !_reader.KeyExists(op.KeyPath, op.View),
            RegistryOperationKind.RenameKey => _reader.KeyExists(op.KeyPath.WithLastSegment(op.NewName!), op.View),
            RegistryOperationKind.SetValue => op.NewValue!.DataEquals(_reader.GetValue(op.KeyPath, op.NewValue.Name, op.View)),
            RegistryOperationKind.DeleteValue => _reader.GetValue(op.KeyPath, op.ValueName ?? string.Empty, op.View) is null,
            RegistryOperationKind.RenameValue => _reader.GetValue(op.KeyPath, op.NewName!, op.View) is not null,
            _ => false,
        };
        if (!ok) throw new RegistryOperationException(RegistryErrorKind.Other, "The change was applied but the resulting state could not be verified.");
    }

    /// <summary>
    /// Restores the state recorded in the change's backup. Refuses when the current state no longer matches the
    /// state produced by the change, so that later external changes are never silently overwritten. The notes say
    /// what could not be restored exactly (for example a key owner that requires administrator rights).
    /// </summary>
    public RegistryUndoResult Undo(RegistryChange change)
    {
        IReadOnlyList<string> notes = [];
        if (!_accessMode.IsEditingEnabled)
            throw new RegistryOperationException(RegistryErrorKind.ReadOnlyMode, "Registry editing is disabled. Enable editing before undoing changes.");
        if (change.Status != RegistryChangeStatus.Applied)
            throw new RegistryOperationException(RegistryErrorKind.UndoConflict, "Only applied changes can be undone.");
        if (change.BackupFile is null || !File.Exists(change.BackupFile))
            throw new RegistryOperationException(RegistryErrorKind.UndoConflict, "The backup for this change is no longer available.");

        var backup = _backups.Load(change.BackupFile);
        var path = RegistryPath.Parse(backup.KeyPath);
        var view = backup.View;

        switch (backup.Operation)
        {
            case RegistryOperationKind.SetValue:
            {
                var after = backup.ValueAfter!.ToData();
                var current = _reader.GetValue(path, after.Name, view);
                if (!after.DataEquals(current)) throw Conflict("The value was changed after this change was applied.");
                if (backup.ValueExisted) _writer.SetValue(path, backup.ValueBefore!.ToData(), view);
                else
                {
                    _writer.DeleteValue(path, after.Name, view);
                    if (!backup.KeyExisted && IsEmpty(path, view)) _writer.DeleteKeyTree(path, view);
                }
                break;
            }
            case RegistryOperationKind.DeleteValue:
            {
                var before = backup.ValueBefore!.ToData();
                if (_reader.GetValue(path, before.Name, view) is not null) throw Conflict("A value with the same name has been created since the deletion.");
                _writer.SetValue(path, before, view);
                break;
            }
            case RegistryOperationKind.RenameValue:
            {
                var before = backup.ValueBefore!.ToData();
                var renamed = _reader.GetValue(path, backup.NewName!, view);
                if (renamed is null || !renamed.DataEquals(before)) throw Conflict("The renamed value was changed or removed.");
                var sameName = string.Equals(backup.ValueName, backup.NewName, StringComparison.OrdinalIgnoreCase);
                if (!sameName && _reader.GetValue(path, backup.ValueName!, view) is not null) throw Conflict("A value with the original name exists again.");
                _writer.SetValue(path, before, view);
                if (!sameName) _writer.DeleteValue(path, backup.NewName!, view);
                break;
            }
            case RegistryOperationKind.CreateKey:
            {
                if (!_reader.KeyExists(path, view)) throw Conflict("The key no longer exists.");
                if (!IsEmpty(path, view)) throw Conflict("Values or subkeys have been added to the key since it was created.");
                _writer.DeleteKeyTree(path, view);
                break;
            }
            case RegistryOperationKind.DeleteKey:
            {
                if (_reader.KeyExists(path, view)) throw Conflict("A key with the same name has been created since the deletion.");
                notes = _writer.RestoreSnapshot(backup.KeyBefore!, view);
                if (backup.KeyBefore!.SecurityDescriptor is null)
                    notes = [.. notes, "This backup was made without permissions; the restored keys inherit the permissions of their parent."];
                break;
            }
            case RegistryOperationKind.RenameKey:
            {
                var renamed = path.WithLastSegment(backup.NewName!);
                if (!_reader.KeyExists(renamed, view)) throw Conflict("The renamed key no longer exists.");
                if (!string.Equals(backup.NewName, path.Name, StringComparison.OrdinalIgnoreCase) && _reader.KeyExists(path, view))
                    throw Conflict("A key with the original name exists again.");
                _writer.RenameKey(renamed, path.Name, view);
                break;
            }
        }

        change.Status = RegistryChangeStatus.Undone;
        change.UndoneUtc = DateTimeOffset.UtcNow;
        _history.UpdateChange(change);
        ChangeRecorded?.Invoke(this, change);
        _logger.LogInformation("Undid {Operation} (change {ChangeId}); {Notes} security notes", change.Operation, change.Id, notes.Count);
        return new RegistryUndoResult(change, notes);
    }

    private bool IsEmpty(RegistryPath path, RegistryViewKind view)
    {
        var info = _reader.GetKeyInfo(path, view);
        return info.Exists && info.SubKeyCount == 0 && info.ValueCount == 0;
    }

    private static RegistryOperationException Conflict(string message) =>
        new(RegistryErrorKind.UndoConflict, message + " Undo was not performed to avoid overwriting later changes.");
}
