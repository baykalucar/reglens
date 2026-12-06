using RegLens.Core.Registry;

namespace RegLens.Core.Abstractions;

/// <summary>Read-only access to the registry.</summary>
public interface IRegistryReader
{
    RegistryKeyInfo GetKeyInfo(RegistryPath path, RegistryViewKind view);

    bool KeyExists(RegistryPath path, RegistryViewKind view);

    /// <summary>Returns subkey names. Throws <see cref="RegistryOperationException"/> on failure.</summary>
    IReadOnlyList<string> GetSubKeyNames(RegistryPath path, RegistryViewKind view);

    /// <summary>
    /// Returns each subkey with its key information (subkey count, access). Implementations should open the parent
    /// once; the default queries every child by its full path. Throws <see cref="RegistryOperationException"/> when
    /// the parent cannot be read.
    /// </summary>
    IReadOnlyList<RegistrySubKeyInfo> GetSubKeyInfos(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default)
    {
        var names = GetSubKeyNames(path, view);
        var result = new List<RegistrySubKeyInfo>(names.Count);
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            result.Add(new RegistrySubKeyInfo(name, GetKeyInfo(path.Append(name), view)));
        }
        return result;
    }

    /// <summary>Returns all values with raw type and bytes. Throws <see cref="RegistryOperationException"/> on failure.</summary>
    IReadOnlyList<RegistryValueData> GetValues(RegistryPath path, RegistryViewKind view);

    /// <summary>Returns a single value, or null when it does not exist.</summary>
    RegistryValueData? GetValue(RegistryPath path, string valueName, RegistryViewKind view);

    /// <summary>Captures a key (and optionally its subtree) for backup and comparison.</summary>
    /// <param name="includeSecurity">
    /// Also capture each key's owner, group and DACL (<see cref="RegistryKeySnapshot.SecurityDescriptor"/>). A key whose
    /// security cannot be read makes the snapshot incomplete.
    /// </param>
    RegistryKeySnapshot Snapshot(RegistryPath path, RegistryViewKind view, bool recursive, int maxKeys = 50_000, CancellationToken cancellationToken = default,
        bool includeSecurity = false);
}

/// <summary>Low-level registry modification primitives. Only the change service should call these.</summary>
public interface IRegistryWriter
{
    void CreateKey(RegistryPath path, RegistryViewKind view);
    void DeleteKeyTree(RegistryPath path, RegistryViewKind view);
    void RenameKey(RegistryPath path, string newName, RegistryViewKind view);
    void SetValue(RegistryPath path, RegistryValueData value, RegistryViewKind view);
    void DeleteValue(RegistryPath path, string valueName, RegistryViewKind view);
    /// <summary>
    /// Recreates a key subtree from a snapshot. The key must not already exist. Captured permissions (DACL) are
    /// applied after all keys and values exist, deepest keys first; the owner is restored when the process may set
    /// it. Returns notes about security that could not be restored exactly (data is always restored or an
    /// exception is thrown).
    /// </summary>
    IReadOnlyList<string> RestoreSnapshot(RegistryKeySnapshot snapshot, RegistryViewKind view);
}

public interface IWindowsVersionProvider
{
    /// <summary>Current Windows build number, or null when unavailable.</summary>
    int? CurrentBuild { get; }
    string DisplayVersion { get; }
}
