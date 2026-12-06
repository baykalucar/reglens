using Microsoft.Extensions.Logging;
using RegLens.Core.Abstractions;
using RegLens.Core.Registry;

namespace RegLens.App.Services;

public sealed record KeyChild(string Name, bool HasChildren, bool AccessDenied);

public sealed record KeyContents(RegistryKeyInfo Info, IReadOnlyList<RegistryValueData> Values, string? Error, bool AccessDenied);

/// <summary>Read-only registry browsing for the UI. All calls run on the thread pool.</summary>
public sealed class RegistryBrowser(IRegistryReader reader, ILogger<RegistryBrowser> logger)
{
    public Task<IReadOnlyList<KeyChild>> GetChildrenAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<KeyChild>>(() =>
        {
            var names = reader.GetSubKeyNames(path, view).ToArray();
            Array.Sort(names, StringComparer.OrdinalIgnoreCase);
            var children = new KeyChild[names.Length];
            for (var i = 0; i < names.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var info = reader.GetKeyInfo(path.Append(names[i]), view);
                // When a child cannot be opened, assume it may have children so the user can try (and see the error).
                children[i] = new KeyChild(names[i], info.AccessDenied || info.SubKeyCount > 0, info.AccessDenied);
            }
            return children;
        }, cancellationToken);

    /// <summary>Subkey names only (no per-child queries); used for address bar suggestions.</summary>
    public Task<IReadOnlyList<string>> GetSubKeyNamesAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<string>>(() => reader.GetSubKeyNames(path, view).ToArray(), cancellationToken);

    public Task<KeyContents> GetContentsAsync(RegistryPath path, RegistryViewKind view, CancellationToken cancellationToken = default) =>
        Task.Run(() =>
        {
            var info = reader.GetKeyInfo(path, view);
            if (!info.Exists) return new KeyContents(info, [], "The key no longer exists.", false);
            if (info.AccessDenied) return new KeyContents(info, [], "Access is denied. Viewing this key requires additional permissions.", true);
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
