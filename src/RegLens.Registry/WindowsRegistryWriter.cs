using Microsoft.Win32;
using RegLens.Core.Abstractions;
using RegLens.Core.Registry;

namespace RegLens.Registry;

/// <summary>
/// Low-level registry modification primitives. These do not perform previews, backups or approval;
/// callers must go through <see cref="RegistryChangeService"/>.
/// </summary>
public sealed class WindowsRegistryWriter : IRegistryWriter
{
    public void CreateKey(RegistryPath path, RegistryViewKind view)
    {
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, "Root keys cannot be created.");
        try
        {
            using var baseKey = RegistryHandles.OpenBase(path.Hive, view);
            using var created = baseKey.CreateSubKey(path.SubKey, writable: true)
                ?? throw new RegistryOperationException(RegistryErrorKind.Other, $"The key {path.FullPath} could not be created.");
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw RegistryHandles.Map(ex, path);
        }
    }

    public void DeleteKeyTree(RegistryPath path, RegistryViewKind view)
    {
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, "Root keys cannot be deleted.");
        try
        {
            using var parent = RegistryHandles.OpenExisting(path.Parent!, view, writable: true);
            parent.DeleteSubKeyTree(path.Name, throwOnMissingSubKey: true);
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw RegistryHandles.Map(ex, path);
        }
    }

    public void RenameKey(RegistryPath path, string newName, RegistryViewKind view)
    {
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, "Root keys cannot be renamed.");
        RegistryPath.ValidateSegment(newName);
        using var parent = RegistryHandles.OpenExisting(path.Parent!, view, writable: true);
        var result = NativeMethods.RegRenameKey(parent.Handle, path.Name, newName);
        if (result != NativeMethods.ERROR_SUCCESS) throw RegistryHandles.FromWin32(result, path, "Renaming the key");
    }

    public unsafe void SetValue(RegistryPath path, RegistryValueData value, RegistryViewKind view)
    {
        RegistryKey key;
        try
        {
            using var baseKey = RegistryHandles.OpenBase(path.Hive, view);
            key = path.IsHiveRoot
                ? RegistryHandles.OpenExisting(path, view, writable: true)
                : baseKey.CreateSubKey(path.SubKey, writable: true)
                  ?? throw new RegistryOperationException(RegistryErrorKind.Other, $"The key {path.FullPath} could not be opened.");
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw RegistryHandles.Map(ex, path);
        }

        using (key)
        {
            fixed (byte* p = value.Data)
            {
                var result = NativeMethods.RegSetValueEx(key.Handle, value.Name, 0, value.RawType, value.Data.Length == 0 ? null : p, (uint)value.Data.Length);
                if (result != NativeMethods.ERROR_SUCCESS) throw RegistryHandles.FromWin32(result, path, "Writing the value");
            }
        }
    }

    public void DeleteValue(RegistryPath path, string valueName, RegistryViewKind view)
    {
        using var key = RegistryHandles.OpenExisting(path, view, writable: true);
        try
        {
            key.DeleteValue(valueName, throwOnMissingValue: true);
        }
        catch (Exception ex)
        {
            throw RegistryHandles.Map(ex, path);
        }
    }

    public void RestoreSnapshot(RegistryKeySnapshot snapshot, RegistryViewKind view)
    {
        var path = RegistryPath.Parse(snapshot.Path);
        if (!snapshot.Exists) return;
        CreateKey(path, view);
        foreach (var value in snapshot.Values) SetValue(path, value.ToData(), view);
        foreach (var sub in snapshot.SubKeys) RestoreSnapshot(sub, view);
    }
}
