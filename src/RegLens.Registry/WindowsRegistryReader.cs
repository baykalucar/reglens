using System.Globalization;
using RegLens.Registry.Resources;
using System.Security.AccessControl;
using Microsoft.Win32;
using RegLens.Core.Abstractions;
using RegLens.Core.Registry;

namespace RegLens.Registry;

/// <summary>Read-only registry access that preserves raw value types and bytes.</summary>
public sealed class WindowsRegistryReader : IRegistryReader
{
    public RegistryKeyInfo GetKeyInfo(RegistryPath path, RegistryViewKind view)
    {
        RegistryKey? key;
        try
        {
            key = RegistryHandles.Open(path, view, writable: false);
        }
        catch (RegistryOperationException ex) when (ex.Kind == RegistryErrorKind.AccessDenied)
        {
            return new RegistryKeyInfo(true, true, 0, 0, null);
        }
        if (key is null) return new RegistryKeyInfo(false, false, 0, 0, null);
        using (key)
        {
            return QueryInfo(key);
        }
    }

    internal static unsafe RegistryKeyInfo QueryInfo(RegistryKey key)
    {
        var result = NativeMethods.RegQueryInfoKey(key.Handle, null, null, IntPtr.Zero,
            out var subKeys, out _, out _, out var values, out _, out _, out _, out var lastWrite);
        if (result != NativeMethods.ERROR_SUCCESS) return new RegistryKeyInfo(true, result == NativeMethods.ERROR_ACCESS_DENIED, 0, 0, null);
        var ticks = ((long)lastWrite.dwHighDateTime << 32) | lastWrite.dwLowDateTime;
        DateTimeOffset? lastWriteTime = ticks > 0 ? new DateTimeOffset(DateTime.FromFileTimeUtc(ticks)) : null;
        return new RegistryKeyInfo(true, false, (int)subKeys, (int)values, lastWriteTime);
    }

    public bool KeyExists(RegistryPath path, RegistryViewKind view)
    {
        try
        {
            using var key = RegistryHandles.Open(path, view, writable: false);
            return key is not null;
        }
        catch (RegistryOperationException ex) when (ex.Kind == RegistryErrorKind.AccessDenied)
        {
            return true;
        }
    }

    public IReadOnlyList<string> GetSubKeyNames(RegistryPath path, RegistryViewKind view)
    {
        using var key = RegistryHandles.OpenExisting(path, view, writable: false);
        try
        {
            return key.GetSubKeyNames();
        }
        catch (Exception ex)
        {
            throw RegistryHandles.Map(ex, path);
        }
    }

    /// <summary>Opens the parent once and each child relative to it, instead of resolving every child's full path.</summary>
    public IReadOnlyList<RegistrySubKeyInfo> GetSubKeyInfos(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default)
    {
        using var parent = RegistryHandles.OpenExisting(path, view, writable: false);
        string[] names;
        try
        {
            names = parent.GetSubKeyNames();
        }
        catch (Exception ex)
        {
            throw RegistryHandles.Map(ex, path);
        }
        var result = new List<RegistrySubKeyInfo>(names.Length);
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RegistryKeyInfo info;
            try
            {
                using var child = parent.OpenSubKey(name, RegistryKeyPermissionCheck.ReadSubTree);
                // A child deleted between listing and opening is skipped, as a fresh listing would not show it.
                if (child is null) continue;
                info = QueryInfo(child);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
            {
                info = new RegistryKeyInfo(true, true, 0, 0, null);
            }
            catch (Exception ex) when (ex is not RegistryOperationException)
            {
                throw RegistryHandles.Map(ex, path.Append(name));
            }
            result.Add(new RegistrySubKeyInfo(name, info));
        }
        return result;
    }

    public IReadOnlyList<RegistryValueData> GetValues(RegistryPath path, RegistryViewKind view)
    {
        using var key = RegistryHandles.OpenExisting(path, view, writable: false);
        string[] names;
        try
        {
            names = key.GetValueNames();
        }
        catch (Exception ex)
        {
            throw RegistryHandles.Map(ex, path);
        }

        var values = new List<RegistryValueData>(names.Length);
        foreach (var name in names)
        {
            var value = QueryRaw(key, name, path);
            if (value is not null) values.Add(value);
        }
        return values;
    }

    public RegistryValueData? GetValue(RegistryPath path, string valueName, RegistryViewKind view)
    {
        using var key = RegistryHandles.Open(path, view, writable: false);
        return key is null ? null : QueryRaw(key, valueName, path);
    }

    internal static unsafe RegistryValueData? QueryRaw(RegistryKey key, string name, RegistryPath path)
    {
        uint size = 0;
        var result = NativeMethods.RegQueryValueEx(key.Handle, name, IntPtr.Zero, out var type, null, ref size);
        if (result == NativeMethods.ERROR_FILE_NOT_FOUND) return null;
        if (result != NativeMethods.ERROR_SUCCESS && result != NativeMethods.ERROR_MORE_DATA)
            throw RegistryHandles.FromWin32(result, path, Strings.ReadingAValue);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            var buffer = new byte[size];
            fixed (byte* p = buffer)
            {
                var actual = size;
                result = NativeMethods.RegQueryValueEx(key.Handle, name, IntPtr.Zero, out type, buffer.Length == 0 ? null : p, ref actual);
                if (result == NativeMethods.ERROR_SUCCESS)
                {
                    if (actual != buffer.Length) Array.Resize(ref buffer, (int)actual);
                    return new RegistryValueData(name, type, buffer);
                }
                if (result == NativeMethods.ERROR_FILE_NOT_FOUND) return null;
                if (result != NativeMethods.ERROR_MORE_DATA) throw RegistryHandles.FromWin32(result, path, Strings.ReadingAValue);
                size = actual > size ? actual : size * 2 + 16; // The value grew between calls.
            }
        }
        throw new RegistryOperationException(RegistryErrorKind.ConcurrentModification, string.Format(CultureInfo.CurrentCulture, Strings.TheValueInKeptChangingWhile_2461Format, name, path.FullPath));
    }

    public RegistryKeySnapshot Snapshot(RegistryPath path, RegistryViewKind view, bool recursive, int maxKeys = 50_000, CancellationToken cancellationToken = default,
        bool includeSecurity = false)
    {
        var budget = maxKeys;
        return SnapshotCore(path, view, recursive, includeSecurity, ref budget, cancellationToken);
    }

    internal const AccessControlSections CapturedSecurity = AccessControlSections.Owner | AccessControlSections.Group | AccessControlSections.Access;

    private RegistryKeySnapshot SnapshotCore(RegistryPath path, RegistryViewKind view, bool recursive, bool includeSecurity, ref int budget, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var snapshot = new RegistryKeySnapshot { Path = path.FullPath };
        RegistryKey? key;
        try
        {
            key = RegistryHandles.Open(path, view, writable: false);
        }
        catch (RegistryOperationException ex)
        {
            snapshot.Exists = true;
            snapshot.IsComplete = false;
            snapshot.Problems.Add(ex.Message);
            return snapshot;
        }

        if (key is null)
        {
            snapshot.Exists = false;
            return snapshot;
        }

        using (key)
        {
            snapshot.Exists = true;
            snapshot.LastWriteTimeUtc = QueryInfo(key).LastWriteTimeUtc;
            if (includeSecurity)
            {
                try
                {
                    snapshot.SecurityDescriptor = key.GetAccessControl(CapturedSecurity).GetSecurityDescriptorSddlForm(CapturedSecurity);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or InvalidOperationException or IOException)
                {
                    snapshot.IsComplete = false;
                    snapshot.Problems.Add(string.Format(CultureInfo.CurrentCulture, Strings.ThePermissionsOfCouldNotBe_fcc9Format, path.FullPath));
                }
            }
            try
            {
                foreach (var name in key.GetValueNames())
                {
                    var value = QueryRaw(key, name, path);
                    if (value is not null) snapshot.Values.Add(RegistryValueSnapshot.From(value));
                }
            }
            catch (Exception ex)
            {
                snapshot.IsComplete = false;
                snapshot.Problems.Add(RegistryHandles.Map(ex, path).Message);
            }

            if (!recursive) return snapshot;

            string[] subKeys;
            try
            {
                subKeys = key.GetSubKeyNames();
            }
            catch (Exception ex)
            {
                snapshot.IsComplete = false;
                snapshot.Problems.Add(RegistryHandles.Map(ex, path).Message);
                return snapshot;
            }

            foreach (var sub in subKeys)
            {
                if (--budget < 0)
                {
                    snapshot.IsComplete = false;
                    snapshot.Problems.Add(Strings.TheSubtreeIsTooLargeTo_1eb4);
                    return snapshot;
                }
                var child = SnapshotCore(path.Append(sub), view, true, includeSecurity, ref budget, ct);
                if (!child.IsComplete)
                {
                    snapshot.IsComplete = false;
                    snapshot.Problems.AddRange(child.Problems);
                }
                snapshot.SubKeys.Add(child);
            }
        }
        return snapshot;
    }
}
