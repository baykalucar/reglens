using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using RegLens.App.Infrastructure;
using RegLens.Core.Registry;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

public sealed class FindResultRow(RegistrySearchMatch match)
{
    public RegistrySearchMatch Match { get; } = match;

    public string KeyPath => Match.KeyPath.FullPath;

    public string Kind => Match.Kind switch
    {
        RegistrySearchMatchKind.Key => Strings.Key2,
        RegistrySearchMatchKind.ValueName => Strings.ValueName,
        _ => Strings.Data,
    };

    public string ValueName => Match.ValueName is null ? string.Empty : RegistryValueFormatter.DisplayName(Match.ValueName);

    public string Data => Match.Data ?? string.Empty;

    public string AutomationName => Match.ValueName is null ? $"{Kind}: {KeyPath}" : $"{Kind}: {KeyPath}, {ValueName}";
}

/// <summary>
/// Find window: searches key names, paths, value names and data from the current key or all root keys on a
/// background thread, with progress and cancellation. Results stream into the list.
/// </summary>
public sealed class FindViewModel : ObservableObject
{
    public const int MaxResults = 10_000;

    private static readonly RegistryHive[] AllHives =
        [RegistryHive.ClassesRoot, RegistryHive.CurrentUser, RegistryHive.LocalMachine, RegistryHive.Users, RegistryHive.CurrentConfig];

    private readonly RegistrySearchService _search;
    private readonly Func<RegistryPath?> _currentKey;
    private readonly Func<RegistryViewKind> _view;
    private readonly Func<RegistryPath, string?, Task> _goTo;
    private readonly List<RegistrySearchMatch> _pending = [];
    private CancellationTokenSource? _cts;
    private string _text = string.Empty;
    private bool _matchKeys = true;
    private bool _matchValueNames = true;
    private bool _matchData = true;
    private bool _wholeString;
    private bool _caseSensitive;
    private bool _searchAll;
    private string _status = Strings.EnterTextToFindTextContaining_927f;
    private FindResultRow? _selected;

    public FindViewModel(RegistrySearchService search, Func<RegistryPath?> currentKey, Func<RegistryViewKind> view, Func<RegistryPath, string?, Task> goTo)
    {
        _search = search;
        _currentKey = currentKey;
        _view = view;
        _goTo = goTo;
        FindCommand = new AsyncRelayCommand(FindAsync, CanFind);
        StopCommand = new RelayCommand(() => _cts?.Cancel(), () => IsSearching);
        GoToCommand = new AsyncRelayCommand(() => _selected is null ? Task.CompletedTask : _goTo(_selected.Match.KeyPath, _selected.Match.ValueName),
            () => _selected is not null);
    }

    public ObservableCollection<FindResultRow> Results { get; } = [];

    public ICommand FindCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand GoToCommand { get; }

    public string Text { get => _text; set => Set(ref _text, value); }
    public bool MatchKeys { get => _matchKeys; set => Set(ref _matchKeys, value); }
    public bool MatchValueNames { get => _matchValueNames; set => Set(ref _matchValueNames, value); }
    public bool MatchData { get => _matchData; set => Set(ref _matchData, value); }
    public bool WholeString { get => _wholeString; set => Set(ref _wholeString, value); }
    public bool CaseSensitive { get => _caseSensitive; set => Set(ref _caseSensitive, value); }

    public bool SearchAll
    {
        get => _searchAll;
        set
        {
            if (Set(ref _searchAll, value)) OnPropertyChanged(nameof(SearchCurrent));
        }
    }

    public bool SearchCurrent
    {
        get => !_searchAll;
        set => SearchAll = !value;
    }

    public string CurrentKeyText => _currentKey()?.FullPath is { } p ? Strings.CurrentKey + p : Strings.CurrentKeyNoneSelectedAllRoot_8657;

    public bool IsSearching => _cts is not null;

    public string Status { get => _status; private set => Set(ref _status, value); }

    public FindResultRow? SelectedResult
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value)) CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Refreshes text that depends on the main window's selection.</summary>
    public void OnActivated() => OnPropertyChanged(nameof(CurrentKeyText));

    public void Cancel() => _cts?.Cancel();

    private bool CanFind() => !IsSearching && _text.Length > 0 && (_matchKeys || _matchValueNames || _matchData);

    private async Task FindAsync()
    {
        var criteria = new RegistrySearchCriteria(_text, _matchKeys, _matchValueNames, _matchData, _wholeString, _caseSensitive);
        var current = _searchAll ? null : _currentKey();
        IReadOnlyList<RegistryPath> roots = current is not null ? [current] : AllHives.Select(RegistryPath.Root).ToList();
        var view = _view();

        Results.Clear();
        lock (_pending) _pending.Clear();
        var cts = _cts = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsSearching));
        CommandManager.InvalidateRequerySuggested();

        long visited = 0, denied = 0;
        var truncated = false;
        var found = 0; // counted here because Results belongs to the UI thread
        var progress = new Progress<RegistrySearchProgress>(p =>
        {
            Flush();
            Status = string.Format(CultureInfo.CurrentCulture, Strings.SearchingKeysMatchesFormat, visited + p.KeysVisited, Results.Count, p.CurrentPath);
        });
        void OnMatch(RegistrySearchMatch m)
        {
            lock (_pending)
            {
                if (found >= MaxResults)
                {
                    truncated = true;
                    cts.Cancel();
                    return;
                }
                found++;
                _pending.Add(m);
            }
        }

        var cancelled = false;
        try
        {
            foreach (var root in roots)
            {
                var stats = new RegistrySearchProgress(0, 0, root.FullPath, 0);
                var rootProgress = new Progress<RegistrySearchProgress>(p => { stats = p; ((IProgress<RegistrySearchProgress>)progress).Report(p); });
                await _search.SearchAsync(root, view, criteria, OnMatch, rootProgress, cts.Token);
                await Task.Yield();
                visited += stats.KeysVisited;
                denied += stats.AccessDenied;
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            Flush();
            _cts = null;
            cts.Dispose();
            OnPropertyChanged(nameof(IsSearching));
            CommandManager.InvalidateRequerySuggested();
        }

        var scope = current?.FullPath ?? Strings.AllRootKeys2;
        Status = truncated
            ? string.Format(CultureInfo.CurrentCulture, Strings.StoppedAtMatchesNarrowTheSearch_872dFormat, MaxResults)
            : cancelled
                ? string.Format(CultureInfo.CurrentCulture, Strings.SearchStoppedMatchesSoFarInFormat, Results.Count, scope)
                : string.Format(CultureInfo.CurrentCulture, Strings.MatchesInFormat, Results.Count, scope)
                  + (denied > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.KeysCouldNotBeReadAccess_ba7fFormat, denied) : string.Empty);
    }

    private void Flush()
    {
        List<RegistrySearchMatch> batch;
        lock (_pending)
        {
            if (_pending.Count == 0) return;
            batch = [.. _pending];
            _pending.Clear();
        }
        foreach (var m in batch) Results.Add(new FindResultRow(m));
    }
}
