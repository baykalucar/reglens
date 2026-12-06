using RegLens.Core.Registry;

namespace RegLens.Core.Abstractions;

public sealed record Favorite(long Id, string Name, string Path, string? Folder, DateTimeOffset CreatedUtc);

public sealed record HistoryEntry(string Path, DateTimeOffset VisitedUtc);

/// <summary>Operational, machine-specific user data kept separate from replaceable knowledge.</summary>
public interface IUserDataRepository
{
    IReadOnlyList<Favorite> GetFavorites();
    Favorite AddFavorite(string name, string path, string? folder);
    void RemoveFavorite(long id);
    /// <summary>Renames a favorite or moves it to another folder (<see langword="null"/> or blank: no folder).</summary>
    void UpdateFavorite(long id, string name, string? folder);

    void AddHistory(string path);
    IReadOnlyList<HistoryEntry> GetRecentHistory(int limit = 25);
    void ClearHistory();

    void AddChange(RegistryChange change);
    void UpdateChange(RegistryChange change);
    IReadOnlyList<RegistryChange> GetChanges(int limit = 500);
    RegistryChange? GetChange(Guid id);

    string? GetPreference(string key);
    void SetPreference(string key, string value);

    /// <summary>Counter storage used for AI usage limits.</summary>
    long GetCounter(string key);
    void SetCounter(string key, long value);
}
