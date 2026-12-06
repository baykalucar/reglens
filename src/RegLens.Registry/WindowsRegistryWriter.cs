using System.Globalization;
using RegLens.Registry.Resources;
using System.Security.AccessControl;
using System.Security.Principal;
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
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, Strings.RootKeysCannotBeCreated);
        try
        {
            using var baseKey = RegistryHandles.OpenBase(path.Hive, view);
            using var created = baseKey.CreateSubKey(path.SubKey, writable: true)
                ?? throw new RegistryOperationException(RegistryErrorKind.Other, string.Format(CultureInfo.CurrentCulture, Strings.TheKeyCouldNotBeCreatedFormat, path.FullPath));
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw RegistryHandles.Map(ex, path);
        }
    }

    public void DeleteKeyTree(RegistryPath path, RegistryViewKind view)
    {
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, Strings.RootKeysCannotBeDeleted);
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
        if (path.IsHiveRoot) throw new RegistryOperationException(RegistryErrorKind.InvalidPath, Strings.RootKeysCannotBeRenamed);
        RegistryPath.ValidateSegment(newName);
        using var parent = RegistryHandles.OpenExisting(path.Parent!, view, writable: true);
        var result = NativeMethods.RegRenameKey(parent.Handle, path.Name, newName);
        if (result != NativeMethods.ERROR_SUCCESS) throw RegistryHandles.FromWin32(result, path, Strings.RenamingTheKey);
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
                  ?? throw new RegistryOperationException(RegistryErrorKind.Other, string.Format(CultureInfo.CurrentCulture, Strings.TheKeyCouldNotBeOpenedFormat, path.FullPath));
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
                if (result != NativeMethods.ERROR_SUCCESS) throw RegistryHandles.FromWin32(result, path, Strings.WritingTheValue);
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

    public IReadOnlyList<string> RestoreSnapshot(RegistryKeySnapshot snapshot, RegistryViewKind view)
    {
        RestoreData(snapshot, view);
        // Permissions last and deepest first: a restrictive DACL on a parent must not block recreating its children.
        var notes = new List<string>();
        RestoreSecurity(snapshot, view, notes);
        return notes;
    }

    private void RestoreData(RegistryKeySnapshot snapshot, RegistryViewKind view)
    {
        var path = RegistryPath.Parse(snapshot.Path);
        if (!snapshot.Exists) return;
        CreateKey(path, view);
        foreach (var value in snapshot.Values) SetValue(path, value.ToData(), view);
        foreach (var sub in snapshot.SubKeys) RestoreData(sub, view);
    }

    private static void RestoreSecurity(RegistryKeySnapshot snapshot, RegistryViewKind view, List<string> notes)
    {
        if (!snapshot.Exists) return;
        foreach (var sub in snapshot.SubKeys) RestoreSecurity(sub, view, notes);
        if (string.IsNullOrEmpty(snapshot.SecurityDescriptor)) return;
        var path = RegistryPath.Parse(snapshot.Path);

        RegistrySecurity saved;
        try
        {
            saved = new RegistrySecurity();
            saved.SetSecurityDescriptorSddlForm(snapshot.SecurityDescriptor, WindowsRegistryReader.CapturedSecurity);
        }
        catch (ArgumentException)
        {
            notes.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheSavedPermissionsOfAreInvalid_8e3fFormat, path.FullPath));
            return;
        }

        // DACL: inherited entries are recomputed from the parent; explicit entries and protection are restored.
        try
        {
            var dacl = new RegistrySecurity();
            dacl.SetSecurityDescriptorSddlForm(snapshot.SecurityDescriptor, AccessControlSections.Access);
            using var key = OpenWithRights(path, view, RegistryRights.ReadPermissions | RegistryRights.ChangePermissions);
            key.SetAccessControl(dacl);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or IOException or RegistryOperationException)
        {
            notes.Add(string.Format(CultureInfo.CurrentCulture, Strings.ThePermissionsOfCouldNotBe_47acFormat, path.FullPath, ex.Message));
            return;
        }

        // Owner: the recreated key is owned by the current user. Another owner can only be set with WRITE_OWNER
        // rights for that principal or the restore privilege (administrators).
        var savedOwner = saved.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        if (savedOwner is null) return;
        SecurityIdentifier? currentOwner = null;
        try
        {
            using var key = OpenWithRights(path, view, RegistryRights.ReadPermissions);
            currentOwner = key.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
            if (currentOwner is not null && savedOwner.Equals(currentOwner)) return;
            using var ownerKey = OpenWithRights(path, view, RegistryRights.ReadPermissions | RegistryRights.TakeOwnership);
            var owner = new RegistrySecurity();
            owner.SetOwner(savedOwner);
            ownerKey.SetAccessControl(owner);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or IOException or RegistryOperationException)
        {
            notes.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheOwnerOfCouldNotBe_3958Format, path.FullPath, AccountName(savedOwner), AccountName(currentOwner)));
        }
    }

    private static RegistryKey OpenWithRights(RegistryPath path, RegistryViewKind view, RegistryRights rights)
    {
        using var baseKey = RegistryHandles.OpenBase(path.Hive, view);
        var key = path.IsHiveRoot ? null : baseKey.OpenSubKey(path.SubKey, RegistryKeyPermissionCheck.ReadWriteSubTree, rights); // .NET checks the mode before SetAccessControl; only the given rights are requested
        return key ?? throw new RegistryOperationException(RegistryErrorKind.NotFound, string.Format(CultureInfo.CurrentCulture, Strings.TheKeyDoesNotExistFormat, path.FullPath), NativeMethods.ERROR_FILE_NOT_FOUND);
    }

    private static string AccountName(SecurityIdentifier? sid)
    {
        if (sid is null) return "unknown";
        try
        {
            return ((NTAccount)sid.Translate(typeof(NTAccount))).Value;
        }
        catch (SystemException) // IdentityNotMappedException, or no domain controller reachable
        {
            return sid.Value;
        }
    }
}
