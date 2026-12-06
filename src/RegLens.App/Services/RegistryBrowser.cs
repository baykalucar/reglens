using RegLens.App.Resources;
using Microsoft.Extensions.Logging;
using RegLens.Core.Abstractions;
using RegLens.Core.Registry;

namespace RegLens.App.Services;

/// <param name="Resolved">False when <paramref name="HasChildren"/> is assumed (large keys); see <see cref="RegistryBrowser.ResolveChildrenAsync"/>.</param>
public sealed record KeyChild(string Name, bool HasChildren, bool AccessDenied, bool Resolved = true);

public sealed record KeyContents(RegistryKeyInfo Info, IReadOnlyList<RegistryValueData> Values, string? Error, bool AccessDenied);

/// <summary>Read-only registry browsing for the UI. All calls run on the thread pool.</summary>
public sealed class RegistryBrowser(IRegistryReader reader, ILogger<RegistryBrowser> logger)
{
    /// <summary>
    /// Keys with more subkeys than this are listed by name first; whether each child has subkeys is resolved
    /// afterwards, because querying every child of a key such as HKCR\CLSID takes seconds.
    /// </summary>
    public const int LargeKeyThreshold = 1000;

    public Task<IReadOnlyList<KeyChild>> GetChildrenAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<KeyChild>>(() =>
        {
            var names = reader.GetSubKeyNames(path, view);
            if (names.Count > LargeKeyThreshold)
                return names.Order(StringComparer.OrdinalIgnoreCase).Select(n => new KeyChild(n, true, false, Resolved: false)).ToList();
            return ToChildren(reader.GetSubKeyInfos(path, view, cancellationToken));
        }, cancellationToken);

    /// <summary>Queries every child of a key for its subkey count and access (the slow part of listing a large key).</summary>
    public Task<IReadOnlyList<KeyChild>> ResolveChildrenAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run(() => ToChildren(reader.GetSubKeyInfos(path, view, cancellationToken)), cancellationToken);

    // When a child cannot be opened, assume it may have children so the user can try (and see the error).
    private static IReadOnlyList<KeyChild> ToChildren(IReadOnlyList<RegistrySubKeyInfo> infos) =>
        infos.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Select(c => new KeyChild(c.Name, c.Info.AccessDenied || c.Info.SubKeyCount > 0, c.Info.AccessDenied))
            .ToList();

    /// <summary>Subkey names only (no per-child queries); used for address bar suggestions.</summary>
    public Task<IReadOnlyList<string>> GetSubKeyNamesAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<string>>(() => reader.GetSubKeyNames(path, view).ToArray(), cancellationToken);

    public Task<KeyContents> GetContentsAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var info = reader.GetKeyInfo(path, view);
            if (!info.Exists) return new KeyContents(info, [], Strings.TheKeyNoLongerExists, false);
            if (info.AccessDenied) return new KeyContents(info, [], Strings.AccessIsDeniedViewingThisKey_217f, true);
            try
            {
                return new KeyContents(info, reader.GetValues(path, view), null, false);
            }
            catch (RegistryOperationException ex)
            {
                logger.LogDebug("Values could not be read ({Kind})", ex.Kind);
                return new KeyContents(info, [], ex.Message, ex.Kind == RegistryErrorKind.AccessDenied);
            }
        }, cancellationToken);

    public Task<bool> KeyExistsAsync(RegistryPath path, RegistryViewKind view) => Task.Run(() => reader.KeyExists(path, view));
}
