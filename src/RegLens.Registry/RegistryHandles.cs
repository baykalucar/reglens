using System.Globalization;
using RegLens.Registry.Resources;
using System.ComponentModel;
using System.Security;
using Microsoft.Win32;
using RegLens.Core.Registry;
using RegistryHive = RegLens.Core.Registry.RegistryHive;

namespace RegLens.Registry;

/// <summary>Opens registry keys for a given hive and view and maps failures to <see cref="RegistryOperationException"/>.</summary>
internal static class RegistryHandles
{
    public static Microsoft.Win32.RegistryHive ToWin32(RegistryHive hive) => hive switch
    {
        RegistryHive.ClassesRoot => Microsoft.Win32.RegistryHive.ClassesRoot,
        RegistryHive.CurrentUser => Microsoft.Win32.RegistryHive.CurrentUser,
        RegistryHive.LocalMachine => Microsoft.Win32.RegistryHive.LocalMachine,
        RegistryHive.Users => Microsoft.Win32.RegistryHive.Users,
        RegistryHive.CurrentConfig => Microsoft.Win32.RegistryHive.CurrentConfig,
        _ => throw new ArgumentOutOfRangeException(nameof(hive)),
    };

    public static RegistryView ToWin32(RegistryViewKind view) => view switch
    {
        RegistryViewKind.Registry32 => RegistryView.Registry32,
        RegistryViewKind.Registry64 => RegistryView.Registry64,
        _ => RegistryView.Default,
    };

    public static RegistryKey OpenBase(RegistryHive hive, RegistryViewKind view) =>
        RegistryKey.OpenBaseKey(ToWin32(hive), ToWin32(view));

    /// <summary>Opens a key. Returns null when it does not exist.</summary>
    public static RegistryKey? Open(RegistryPath path, RegistryViewKind view, bool writable)
    {
        try
        {
            var baseKey = OpenBase(path.Hive, view);
            if (path.IsHiveRoot) return baseKey;
            using (baseKey)
            {
                return writable
                    ? baseKey.OpenSubKey(path.SubKey, RegistryKeyPermissionCheck.ReadWriteSubTree)
                    : baseKey.OpenSubKey(path.SubKey, RegistryKeyPermissionCheck.ReadSubTree);
            }
        }
        catch (Exception ex) when (ex is not RegistryOperationException)
        {
            throw Map(ex, path);
        }
    }

    public static RegistryKey OpenExisting(RegistryPath path, RegistryViewKind view, bool writable) =>
        Open(path, view, writable) ?? throw new RegistryOperationException(RegistryErrorKind.NotFound, string.Format(CultureInfo.CurrentCulture, Strings.TheKeyDoesNotExistFormat, path.FullPath), NativeMethods.ERROR_FILE_NOT_FOUND);

    public static RegistryOperationException Map(Exception ex, RegistryPath path) => ex switch
    {
        RegistryOperationException roe => roe,
        SecurityException or UnauthorizedAccessException =>
            new RegistryOperationException(RegistryErrorKind.AccessDenied, string.Format(CultureInfo.CurrentCulture, Strings.AccessToIsDeniedFormat, path.FullPath), NativeMethods.ERROR_ACCESS_DENIED, ex),
        ArgumentException when ex.Message.Contains("does not exist", StringComparison.OrdinalIgnoreCase) =>
            new RegistryOperationException(RegistryErrorKind.NotFound, string.Format(CultureInfo.CurrentCulture, Strings.DoesNotExistFormat, path.FullPath), NativeMethods.ERROR_FILE_NOT_FOUND, ex),
        IOException io when (io.HResult & 0xFFFF) == NativeMethods.ERROR_FILE_NOT_FOUND =>
            new RegistryOperationException(RegistryErrorKind.NotFound, string.Format(CultureInfo.CurrentCulture, Strings.NoLongerExistsFormat, path.FullPath), NativeMethods.ERROR_FILE_NOT_FOUND, ex),
        IOException io when (io.HResult & 0xFFFF) == NativeMethods.ERROR_ACCESS_DENIED =>
            new RegistryOperationException(RegistryErrorKind.AccessDenied, string.Format(CultureInfo.CurrentCulture, Strings.AccessToIsDeniedFormat, path.FullPath), NativeMethods.ERROR_ACCESS_DENIED, ex),
        _ => new RegistryOperationException(RegistryErrorKind.Other, string.Format(CultureInfo.CurrentCulture, Strings.TheOperationOnFailedFormat, path.FullPath, ex.Message), ex.HResult, ex),
    };

    public static RegistryOperationException FromWin32(int error, RegistryPath path, string operation)
    {
        var kind = error switch
        {
            NativeMethods.ERROR_ACCESS_DENIED => RegistryErrorKind.AccessDenied,
            NativeMethods.ERROR_FILE_NOT_FOUND => RegistryErrorKind.NotFound,
            NativeMethods.ERROR_ALREADY_EXISTS => RegistryErrorKind.AlreadyExists,
            _ => RegistryErrorKind.Other,
        };
        return new RegistryOperationException(kind, string.Format(CultureInfo.CurrentCulture, Strings.FailedForFormat, operation, path.FullPath, new Win32Exception(error).Message), error);
    }
}
