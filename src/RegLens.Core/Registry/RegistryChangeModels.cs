using System.Globalization;
using RegLens.Core.Resources;
using RegLens.Core.Knowledge;

namespace RegLens.Core.Registry;

public enum RegistryOperationKind
{
    CreateKey,
    DeleteKey,
    RenameKey,
    SetValue,
    DeleteValue,
    RenameValue,
}

/// <summary>A single requested registry modification.</summary>
public sealed record RegistryOperation(
    RegistryOperationKind Kind,
    RegistryPath KeyPath,
    RegistryViewKind View,
    string? ValueName = null,
    string? NewName = null,
    RegistryValueData? NewValue = null)
{
    public static RegistryOperation CreateKey(RegistryPath path, RegistryViewKind view) => new(RegistryOperationKind.CreateKey, path, view);
    public static RegistryOperation DeleteKey(RegistryPath path, RegistryViewKind view) => new(RegistryOperationKind.DeleteKey, path, view);
    public static RegistryOperation RenameKey(RegistryPath path, string newName, RegistryViewKind view) => new(RegistryOperationKind.RenameKey, path, view, NewName: newName);
    public static RegistryOperation SetValue(RegistryPath path, RegistryValueData value, RegistryViewKind view) => new(RegistryOperationKind.SetValue, path, view, value.Name, NewValue: value);
    public static RegistryOperation DeleteValue(RegistryPath path, string valueName, RegistryViewKind view) => new(RegistryOperationKind.DeleteValue, path, view, valueName);
    public static RegistryOperation RenameValue(RegistryPath path, string valueName, string newName, RegistryViewKind view) => new(RegistryOperationKind.RenameValue, path, view, valueName, newName);

    public string Describe() => Kind switch
    {
        RegistryOperationKind.CreateKey => string.Format(CultureInfo.CurrentCulture, Strings.CreateKeyFormat, KeyPath.FullPath),
        RegistryOperationKind.DeleteKey => string.Format(CultureInfo.CurrentCulture, Strings.DeleteKeyAndAllOfIts_a8b1Format, KeyPath.FullPath),
        RegistryOperationKind.RenameKey => string.Format(CultureInfo.CurrentCulture, Strings.RenameKeyToFormat, KeyPath.FullPath, NewName),
        RegistryOperationKind.SetValue => string.Format(CultureInfo.CurrentCulture, Strings.SetValueInFormat, RegistryValueFormatter.DisplayName(ValueName ?? string.Empty), KeyPath.FullPath),
        RegistryOperationKind.DeleteValue => string.Format(CultureInfo.CurrentCulture, Strings.DeleteValueFromFormat, RegistryValueFormatter.DisplayName(ValueName ?? string.Empty), KeyPath.FullPath),
        RegistryOperationKind.RenameValue => string.Format(CultureInfo.CurrentCulture, Strings.RenameValueInToFormat, RegistryValueFormatter.DisplayName(ValueName ?? string.Empty), KeyPath.FullPath, NewName),
        _ => Kind.ToString(),
    };
}

/// <summary>Captured state of a key, optionally including its subtree.</summary>
public sealed class RegistryKeySnapshot
{
    public string Path { get; set; } = string.Empty;
    public bool Exists { get; set; }
    public DateTimeOffset? LastWriteTimeUtc { get; set; }
    public List<RegistryValueSnapshot> Values { get; set; } = [];
    public List<RegistryKeySnapshot> SubKeys { get; set; } = [];
    /// <summary>
    /// Owner, group and DACL in SDDL form, captured for key deletions so undo can restore permissions. Null when not
    /// captured (older backups, other snapshots). The SACL (auditing) is not captured: reading it needs a privilege.
    /// </summary>
    public string? SecurityDescriptor { get; set; }
    /// <summary>False when part of the subtree could not be read (for example access denied).</summary>
    public bool IsComplete { get; set; } = true;
    public List<string> Problems { get; set; } = [];

    public int CountKeys() => 1 + SubKeys.Sum(k => k.CountKeys());

    public int CountValues() => Values.Count + SubKeys.Sum(k => k.CountValues());

    public bool IsEmpty => Values.Count == 0 && SubKeys.Count == 0;

    /// <summary>Structural equality used for concurrent-modification detection.</summary>
    public bool ContentEquals(RegistryKeySnapshot other)
    {
        if (Exists != other.Exists) return false;
        if (!string.Equals(Path, other.Path, StringComparison.OrdinalIgnoreCase)) return false;
        if (Values.Count != other.Values.Count || SubKeys.Count != other.SubKeys.Count) return false;
        var otherValues = other.Values.ToDictionary(v => v.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var v in Values)
        {
            if (!otherValues.TryGetValue(v.Name, out var o) || !v.ToData().DataEquals(o.ToData())) return false;
        }
        var otherKeys = other.SubKeys.ToDictionary(k => k.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var k in SubKeys)
        {
            if (!otherKeys.TryGetValue(k.Path, out var o) || !k.ContentEquals(o)) return false;
        }
        return true;
    }
}

/// <summary>Serializable value snapshot preserving the raw type and bytes.</summary>
public sealed class RegistryValueSnapshot
{
    public string Name { get; set; } = string.Empty;
    public uint Type { get; set; }
    public string DataBase64 { get; set; } = string.Empty;

    public static RegistryValueSnapshot From(RegistryValueData value) =>
        new() { Name = value.Name, Type = value.RawType, DataBase64 = Convert.ToBase64String(value.Data) };

    public RegistryValueData ToData() => new(Name, Type, Convert.FromBase64String(DataBase64));
}

public enum BackupScope
{
    Value,
    Key,
    Subtree,
}

/// <summary>Information required to restore the state that existed before an operation.</summary>
public sealed class RegistryBackup
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public RegistryViewKind View { get; set; }
    public BackupScope Scope { get; set; }
    public string Description { get; set; } = string.Empty;
    public RegistryOperationKind Operation { get; set; }
    public string KeyPath { get; set; } = string.Empty;
    public string? ValueName { get; set; }
    public string? NewName { get; set; }
    /// <summary>Whether the value existed before the operation (value-level backups).</summary>
    public bool ValueExisted { get; set; }
    public RegistryValueSnapshot? ValueBefore { get; set; }
    public RegistryValueSnapshot? ValueAfter { get; set; }
    /// <summary>Whether the key existed before the operation.</summary>
    public bool KeyExisted { get; set; }
    public RegistryKeySnapshot? KeyBefore { get; set; }
    public bool IsComplete { get; set; } = true;
    public string? FilePath { get; set; }
}

public enum RegistryChangeStatus
{
    Applied,
    Undone,
    Failed,
}

/// <summary>Entry in the local change history.</summary>
public sealed class RegistryChange
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? BatchId { get; set; }
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;
    public RegistryOperationKind Operation { get; set; }
    public string KeyPath { get; set; } = string.Empty;
    public string? ValueName { get; set; }
    public RegistryViewKind View { get; set; }
    public string Description { get; set; } = string.Empty;
    public string? BeforeSummary { get; set; }
    public string? AfterSummary { get; set; }
    public RiskLevel Risk { get; set; }
    public Guid? BackupId { get; set; }
    public string? BackupFile { get; set; }
    public RegistryChangeStatus Status { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? UndoneUtc { get; set; }
}

public enum RegistryErrorKind
{
    Other,
    AccessDenied,
    NotFound,
    AlreadyExists,
    InvalidPath,
    InvalidData,
    ConcurrentModification,
    BackupFailed,
    UndoConflict,
    ReadOnlyMode,
    Unsupported,
}

public sealed class RegistryOperationException : Exception
{
    public RegistryOperationException(RegistryErrorKind kind, string message, int win32Error = 0, Exception? inner = null)
        : base(message, inner)
    {
        Kind = kind;
        Win32Error = win32Error;
    }

    public RegistryErrorKind Kind { get; }
    public int Win32Error { get; }
}

/// <summary>Metadata of an open key.</summary>
public sealed record RegistryKeyInfo(bool Exists, bool AccessDenied, int SubKeyCount, int ValueCount, DateTimeOffset? LastWriteTimeUtc);

/// <summary>A subkey name with its key information.</summary>
public sealed record RegistrySubKeyInfo(string Name, RegistryKeyInfo Info);

/// <summary>Result of an undo: the updated change and notes about state that could not be restored exactly.</summary>
public sealed record RegistryUndoResult(RegistryChange Change, IReadOnlyList<string> Notes);
