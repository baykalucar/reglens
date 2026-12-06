using System.Globalization;
using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Windows.Input;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Abstractions;

namespace RegLens.App.ViewModels;

/// <summary>Organize Favorites: rename, move between folders, delete and open favorites.</summary>
public sealed class OrganizeFavoritesViewModel : ObservableObject
{
    private readonly IUserDataRepository _userData;
    private readonly IDialogService _dialogs;
    private Favorite? _selected;

    public OrganizeFavoritesViewModel(IUserDataRepository userData, IDialogService dialogs)
    {
        _userData = userData;
        _dialogs = dialogs;
        RenameCommand = new RelayCommand(Rename, () => Selected is not null);
        MoveCommand = new RelayCommand(Move, () => Selected is not null);
        DeleteCommand = new RelayCommand(Delete, () => Selected is not null);
        OpenCommand = new RelayCommand(Open, () => Selected is not null);
        Reload();
    }

    public ObservableCollection<Favorite> Favorites { get; } = [];

    public Favorite? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public ICommand RenameCommand { get; }
    public ICommand MoveCommand { get; }
    public ICommand DeleteCommand { get; }
    public ICommand OpenCommand { get; }

    /// <summary>True when favorites were renamed, moved or deleted.</summary>
    public bool Changed { get; private set; }

    /// <summary>The favorite chosen with Open; the caller navigates to it after the dialog closes.</summary>
    public Favorite? OpenRequested { get; private set; }

    /// <summary>Raised when the dialog should close (after Open).</summary>
    public event EventHandler? CloseRequested;

    public IReadOnlyList<string> Folders =>
        Favorites.Select(f => f.Folder).OfType<string>().Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    private void Reload(long? selectId = null)
    {
        Favorites.Clear();
        foreach (var f in _userData.GetFavorites()
                     .OrderBy(f => f.Folder ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                     .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
            Favorites.Add(f);
        Selected = selectId is null ? null : Favorites.FirstOrDefault(f => f.Id == selectId);
    }

    private void Rename()
    {
        if (Selected is not { } favorite) return;
        var name = _dialogs.Prompt(Strings.RenameFavorite, Strings.FavoriteName, favorite.Name)?.Trim();
        if (string.IsNullOrEmpty(name) || name == favorite.Name) return;
        if (Favorites.Any(f => f.Id != favorite.Id && string.Equals(f.Name, name, StringComparison.CurrentCultureIgnoreCase)))
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.AFavoriteNamedAlreadyExistsFormat, name), Strings.RenameFavorite);
            return;
        }
        _userData.UpdateFavorite(favorite.Id, name, favorite.Folder);
        Changed = true;
        Reload(favorite.Id);
    }

    private void Move()
    {
        if (Selected is not { } favorite) return;
        var existing = Folders;
        var label = existing.Count == 0
            ? Strings.FolderNameLeaveEmptyForNo_8eb1
            : string.Format(CultureInfo.CurrentCulture, Strings.FolderNameExistingFoldersFormat, string.Join(", ", existing));
        var folder = _dialogs.Prompt(Strings.MoveToFolder, label, favorite.Folder ?? string.Empty);
        if (folder is null) return;
        folder = folder.Trim();
        if (folder.Contains('\\'))
        {
            _dialogs.ShowError(Strings.AFolderNameCannotContainA_c375, Strings.MoveToFolder);
            return;
        }
        // Reuse the spelling of an existing folder that differs only in case.
        folder = existing.FirstOrDefault(f => string.Equals(f, folder, StringComparison.CurrentCultureIgnoreCase)) ?? folder;
        if (string.Equals(folder, favorite.Folder ?? string.Empty, StringComparison.CurrentCulture)) return;
        _userData.UpdateFavorite(favorite.Id, favorite.Name, folder.Length == 0 ? null : folder);
        Changed = true;
        Reload(favorite.Id);
    }

    private void Delete()
    {
        if (Selected is not { } favorite) return;
        if (!_dialogs.Confirm(string.Format(CultureInfo.CurrentCulture, Strings.RemoveFromFavoritesFormat, favorite.Name), Strings.RemoveFavorite2)) return;
        var index = Favorites.IndexOf(favorite);
        _userData.RemoveFavorite(favorite.Id);
        Changed = true;
        Reload();
        if (Favorites.Count > 0) Selected = Favorites[Math.Min(index, Favorites.Count - 1)];
    }

    private void Open()
    {
        if (Selected is null) return;
        OpenRequested = Selected;
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}
