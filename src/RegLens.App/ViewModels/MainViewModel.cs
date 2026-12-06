using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Documentation;
using RegLens.Knowledge;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

public enum ValueSortColumn
{
    Name,
    Type,
    Data,
    Description,
    Knowledge,
    Risk,
}

/// <summary>Main window state: tree, value list, Inspector, navigation history and status.</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>The address bar root, localized like Registry Editor's; paths with any first segment before the hive are accepted.</summary>
    public static string ComputerLabel => Strings.Computer;

    private readonly RegistryBrowser _browser;
    private readonly IKnowledgeResolver _resolver;
    private readonly IKnowledgeRepository _knowledge;
    private readonly IUserDataRepository _userData;
    private readonly SettingsStore _settings;
    private readonly AccessModeState _accessMode;
    private readonly ThemeManager _theme;
    private readonly IDialogService _dialogs;
    private readonly TemplateIngestionRunner _templates;
    private readonly ILogger<MainViewModel> _logger;

    private readonly List<RegistryPath?> _back = [];
    private readonly List<RegistryPath?> _forward = [];
    private RegistryNodeViewModel _computer;
    private RegistryNodeViewModel? _selectedNode;
    private RegistryValueItem? _selectedValue;
    private ObservableCollection<RegistryValueItem> _values = [];
    private InspectorViewModel _inspector = InspectorViewModel.ForComputer();
    private InspectorViewModel? _keyInspector;
    private RegistryViewKind _view;
    private string _addressText = ComputerLabel;
    private string _statusText = string.Empty;
    private string _knowledgeStatusText = string.Empty;
    private string? _valueListMessage;
    private int _inspectorTabIndex;
    private bool _suppressHistory;
    private int _loadVersion;
    private CancellationTokenSource? _loadCts;
    private ValueSortColumn _sortColumn = ValueSortColumn.Name;
    private bool _sortDescending;
    private bool _isBusy;
    private string? _pendingNotice;
    private RegistryKeyInfo? _currentKeyInfo;
    private KnowledgeResolutionResult? _keyKnowledge;
    private string? _backgroundStatus;
    private double _backgroundProgress;

    public MainViewModel(RegistryBrowser browser, IKnowledgeResolver resolver, IKnowledgeRepository knowledge, IUserDataRepository userData,
        SettingsStore settings, AccessModeState accessMode, ThemeManager theme, IDialogService dialogs, TemplateIngestionRunner templates,
        RegistryChangeService changes, RegistrySearchService search, IRegistryReader reader, RegFileAnalyzer regFileAnalyzer, AppPaths paths,
        AiResearchServices ai, SettingsServices settingsServices, ILogger<MainViewModel> logger)
    {
        _browser = browser;
        _resolver = resolver;
        _knowledge = knowledge;
        _userData = userData;
        _settings = settings;
        _accessMode = accessMode;
        _theme = theme;
        _dialogs = dialogs;
        _templates = templates;
        _changes = changes;
        _search = search;
        _reader = reader;
        _regFileAnalyzer = regFileAnalyzer;
        _paths = paths;
        _ai = ai;
        _settingsServices = settingsServices;
        _logger = logger;
        _view = Environment.Is64BitOperatingSystem ? settings.Current.General.DefaultView : RegistryViewKind.Default;
        _computer = CreateComputer();
        Roots = [_computer];

        _accessMode.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(AccessModeText));
            OnPropertyChanged(nameof(IsEditingEnabled));
            CommandManager.InvalidateRequerySuggested();
        };
        _knowledge.Changed += (_, _) => Application.Current?.Dispatcher.BeginInvoke(RefreshKnowledgeStatus);

        NavigateCommand = new AsyncRelayCommand(() => NavigateToTextAsync(AddressText), onError: ReportError);
        BackCommand = new AsyncRelayCommand(GoBackAsync, () => _back.Count > 0, ReportError);
        ForwardCommand = new AsyncRelayCommand(GoForwardAsync, () => _forward.Count > 0, ReportError);
        UpCommand = new AsyncRelayCommand(GoUpAsync, () => _selectedNode?.Path is not null, ReportError);
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, onError: ReportError);
        CopyKeyPathCommand = new RelayCommand(p => CopyKeyPath(p as string), _ => SelectedNode?.Path is not null);
        CopyValueNameCommand = new RelayCommand(() => CopyText(SelectedValue?.ValueName ?? string.Empty), () => SelectedValue is not null);
        CopyValueDataCommand = new RelayCommand(() => CopyText(SelectedValue?.DataText ?? string.Empty), () => SelectedValue?.Data is not null);
        CopyInspectorCommand = new RelayCommand(CopyInspectorSummary, () => !Inspector.IsEmpty);
        SetViewCommand = new AsyncRelayCommand(p => SetViewAsync(p is RegistryViewKind v ? v : Enum.Parse<RegistryViewKind>((string)p!)), onError: ReportError);
        SetThemeCommand = new RelayCommand(p => SetTheme(p is ThemePreference t ? t : Enum.Parse<ThemePreference>((string)p!)));
        SortCommand = new RelayCommand(p => SortBy(Enum.Parse<ValueSortColumn>((string)p!)));
        AddFavoriteCommand = new RelayCommand(AddFavorite, () => SelectedNode?.Path is not null);
        RemoveFavoriteCommand = new RelayCommand(p => RemoveFavorite(p as Favorite));
        OrganizeFavoritesCommand = new AsyncRelayCommand(OrganizeFavoritesAsync, onError: ReportError);
        OpenFavoriteCommand = new AsyncRelayCommand(p => p is Favorite f ? NavigateToTextAsync(f.Path) : Task.CompletedTask, onError: ReportError);
        OpenRecentCommand = new AsyncRelayCommand(p => p is string s ? NavigateToTextAsync(s) : Task.CompletedTask, onError: ReportError);
        ClearHistoryCommand = new RelayCommand(() => { _userData.ClearHistory(); RefreshRecent(); });
        OpenUrlCommand = new RelayCommand(p => ShellLauncher.OpenUrl(p as string));
        UpdateTemplatesCommand = new AsyncRelayCommand(() => RunTemplateIngestionAsync(rebuild: false, interactive: true), () => !_templates.IsRunning, ReportError);
        RebuildTemplatesCommand = new AsyncRelayCommand(RebuildTemplatesAsync, () => !_templates.IsRunning, ReportError);
        CancelBackgroundCommand = new RelayCommand(_templates.Cancel, () => _templates.IsRunning);
        NavigateToRelatedCommand = new AsyncRelayCommand(p => p is string s ? NavigateToTextAsync(s) : Task.CompletedTask, onError: ReportError);

        InitializeEditing();
        RefreshKnowledgeStatus();
        RefreshFavorites();
        RefreshRecent();
    }

    /// <summary>Raised when the view should scroll a node into view and focus it.</summary>
    public event EventHandler<RegistryNodeViewModel>? RevealNodeRequested;

    public ObservableCollection<RegistryNodeViewModel> Roots { get; }

    public ObservableCollection<Favorite> Favorites { get; } = [];

    public ObservableCollection<string> RecentLocations { get; } = [];

    public ICommand NavigateCommand { get; }
    public ICommand BackCommand { get; }
    public ICommand ForwardCommand { get; }
    public ICommand UpCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand CopyKeyPathCommand { get; }
    public ICommand CopyValueNameCommand { get; }
    public ICommand CopyValueDataCommand { get; }
    public ICommand CopyInspectorCommand { get; }
    public ICommand SetViewCommand { get; }
    public ICommand SetThemeCommand { get; }
    public ICommand SortCommand { get; }
    public ICommand AddFavoriteCommand { get; }
    public ICommand RemoveFavoriteCommand { get; }
    public ICommand OrganizeFavoritesCommand { get; }
    public ICommand OpenFavoriteCommand { get; }
    public ICommand OpenRecentCommand { get; }
    public ICommand ClearHistoryCommand { get; }
    public ICommand OpenUrlCommand { get; }
    public ICommand NavigateToRelatedCommand { get; }
    public ICommand UpdateTemplatesCommand { get; }
    public ICommand RebuildTemplatesCommand { get; }
    public ICommand CancelBackgroundCommand { get; }

    /// <summary>Progress text for background work such as template ingestion; null when idle.</summary>
    public string? BackgroundStatus
    {
        get => _backgroundStatus;
        private set => Set(ref _backgroundStatus, value);
    }

    public double BackgroundProgress
    {
        get => _backgroundProgress;
        private set => Set(ref _backgroundProgress, value);
    }

    public AppSettings Settings => _settings.Current;

    public RegistryNodeViewModel? SelectedNode
    {
        get => _selectedNode;
        set
        {
            if (ReferenceEquals(_selectedNode, value) || value is null || value.IsPlaceholder) return;
            var previous = _selectedNode;
            _selectedNode = value;
            OnPropertyChanged();
            OnSelectedNodeChanged(previous, value);
        }
    }

    public ObservableCollection<RegistryValueItem> Values
    {
        get => _values;
        private set => Set(ref _values, value);
    }

    public RegistryValueItem? SelectedValue
    {
        get => _selectedValue;
        set
        {
            if (!Set(ref _selectedValue, value)) return;
            _ = ShowValueInspectorAsync(value);
        }
    }

    public InspectorViewModel Inspector
    {
        get => _inspector;
        private set => Set(ref _inspector, value);
    }

    /// <summary>Kept across selections so switching entries does not reset the tab.</summary>
    public int InspectorTabIndex
    {
        get => _inspectorTabIndex;
        set => Set(ref _inspectorTabIndex, value);
    }

    public string AddressText
    {
        get => _addressText;
        set => Set(ref _addressText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string? ValueListMessage
    {
        get => _valueListMessage;
        private set => Set(ref _valueListMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public string KnowledgeStatusText
    {
        get => _knowledgeStatusText;
        private set => Set(ref _knowledgeStatusText, value);
    }

    public string AccessModeText => _accessMode.IsEditingEnabled ? Strings.EditingEnabled : Strings.ReadOnly;

    public string ElevationText => Elevation.IsElevated ? Strings.Administrator : Strings.StandardUser;

    public RegistryViewKind View => _view;

    public string ViewText => Environment.Is64BitOperatingSystem ? string.Format(CultureInfo.CurrentCulture, Strings.RegistryViewStatusFormat, _view.DisplayName()) : RegistryViewKind.Registry32.DisplayName();

    public bool Is64BitView => _view.Normalize() == RegistryViewKind.Registry64;

    public bool Is32BitView => _view.Normalize() == RegistryViewKind.Registry32;

    public bool CanSwitchView => Environment.Is64BitOperatingSystem;

    public bool IsThemeSystem => Settings.Appearance.Theme == ThemePreference.System;
    public bool IsThemeLight => Settings.Appearance.Theme == ThemePreference.Light;
    public bool IsThemeDark => Settings.Appearance.Theme == ThemePreference.Dark;

    public bool ShowDescriptionColumn
    {
        get => Settings.Appearance.ShowDescriptionColumn;
        set { Settings.Appearance.ShowDescriptionColumn = value; OnPropertyChanged(); }
    }

    public bool ShowKnowledgeColumn
    {
        get => Settings.Appearance.ShowKnowledgeColumn;
        set { Settings.Appearance.ShowKnowledgeColumn = value; OnPropertyChanged(); }
    }

    public bool ShowRiskColumn
    {
        get => Settings.Appearance.ShowRiskColumn;
        set { Settings.Appearance.ShowRiskColumn = value; OnPropertyChanged(); }
    }

    public bool InspectorVisible
    {
        get => Settings.Appearance.InspectorVisible;
        set { Settings.Appearance.InspectorVisible = value; OnPropertyChanged(); }
    }

    public bool AddressBarVisible
    {
        get => Settings.Appearance.AddressBarVisible;
        set { Settings.Appearance.AddressBarVisible = value; OnPropertyChanged(); }
    }

    public bool StatusBarVisible
    {
        get => Settings.Appearance.StatusBarVisible;
        set { Settings.Appearance.StatusBarVisible = value; OnPropertyChanged(); }
    }

    public ValueSortColumn SortColumn => _sortColumn;

    public bool SortDescending => _sortDescending;

    /// <summary>Selects the startup location: an explicit path argument, the last location, or the Computer root.</summary>
    public async Task InitializeAsync(string? startPath)
    {
        var target = startPath ?? (Settings.General.RestorePreviousLocation ? Settings.General.LastLocation : null);
        _suppressHistory = true;
        try
        {
            if (!string.IsNullOrWhiteSpace(target) && RegistryPath.TryParse(target, out var path, out _) && path is not null)
                await NavigateToAsync(path, addToHistory: false);
            else
                SelectNode(_computer);
        }
        finally
        {
            _suppressHistory = false;
        }
    }

    public void SaveState()
    {
        Settings.General.LastLocation = _selectedNode?.Path?.FullPath;
        Settings.General.DefaultView = _view;
    }

    private RegistryNodeViewModel CreateComputer()
    {
        var computer = RegistryNodeViewModel.CreateComputer(ComputerLabel, node => _browser.GetChildrenAsync(node.Path!, _view),
            node => _browser.ResolveChildrenAsync(node.Path!, _view));
        computer.IsExpanded = true;
        return computer;
    }

    // ---------------------------------------------------------------- navigation

    public async Task NavigateToTextAsync(string? text)
    {
        var trimmed = text?.Trim() ?? string.Empty;
        if (trimmed.Length == 0 || string.Equals(trimmed, ComputerLabel, StringComparison.OrdinalIgnoreCase) || trimmed.EndsWith(":", StringComparison.Ordinal))
        {
            SelectNode(_computer);
            return;
        }
        if (!RegistryPath.TryParse(trimmed, out var path, out var error) || path is null)
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.IsNotAValidRegistryPathFormat, trimmed, error), Strings.GoToKey2);
            AddressText = CurrentAddress();
            return;
        }
        await NavigateToAsync(path);
    }

    /// <summary>Expands the tree down to <paramref name="path"/> and selects the deepest existing key.</summary>
    public async Task<bool> NavigateToAsync(RegistryPath path, bool addToHistory = true, string? valueName = null)
    {
        var node = _computer.FindChild(path.Hive.FullName());
        if (node is null) return false;
        var missing = string.Empty;
        foreach (var segment in path.Segments)
        {
            await node.EnsureLoadedAsync();
            var child = node.FindChild(segment);
            if (child is null)
            {
                missing = segment;
                break;
            }
            node.IsExpanded = true;
            node = child;
        }

        if (missing.Length > 0)
        {
            _pendingNotice = node.AccessDenied || node.Error is not null
                ? string.Format(CultureInfo.CurrentCulture, Strings.CannotOpenContentsNotListedFormat, path.FullPath, node.Path?.ShortPath ?? node.Name, node.Error ?? Strings.AccessDeniedLower)
                : string.Format(CultureInfo.CurrentCulture, Strings.KeyNotFoundShowingTheClosest_91a1Format, path.FullPath);
        }

        var previousSuppress = _suppressHistory;
        _suppressHistory = previousSuppress || !addToHistory;
        try
        {
            SelectNode(node);
        }
        finally
        {
            _suppressHistory = previousSuppress;
        }

        if (missing.Length > 0) return false;
        if (valueName is not null) await SelectValueWhenLoadedAsync(valueName);
        return true;
    }

    private async Task SelectValueWhenLoadedAsync(string valueName)
    {
        // Values load asynchronously after selection; wait for the current load to publish them.
        for (var i = 0; i < 50 && IsBusy; i++) await Task.Delay(20);
        SelectedValue = Values.FirstOrDefault(v => string.Equals(v.ValueName, valueName, StringComparison.OrdinalIgnoreCase));
    }

    private void SelectNode(RegistryNodeViewModel node)
    {
        foreach (var ancestor in node.SelfAndAncestors().Skip(1)) ancestor.IsExpanded = true;
        node.IsSelected = true;
        SelectedNode = node;
        RevealNodeRequested?.Invoke(this, node);
    }

    private async Task GoBackAsync()
    {
        if (_back.Count == 0) return;
        var target = _back[^1];
        _back.RemoveAt(_back.Count - 1);
        _forward.Add(_selectedNode?.Path);
        await GoToHistoryEntryAsync(target);
    }

    private async Task GoForwardAsync()
    {
        if (_forward.Count == 0) return;
        var target = _forward[^1];
        _forward.RemoveAt(_forward.Count - 1);
        _back.Add(_selectedNode?.Path);
        await GoToHistoryEntryAsync(target);
    }

    private async Task GoToHistoryEntryAsync(RegistryPath? target)
    {
        _suppressHistory = true;
        try
        {
            if (target is null) SelectNode(_computer);
            else await NavigateToAsync(target, addToHistory: false);
        }
        finally
        {
            _suppressHistory = false;
        }
    }

    private Task GoUpAsync()
    {
        var parent = _selectedNode?.Parent;
        if (parent is not null) SelectNode(parent);
        return Task.CompletedTask;
    }

    private async Task RefreshAsync()
    {
        var node = _selectedNode;
        var selectedValue = _selectedValue?.ValueName;
        if (node is null) return;
        if (node.Path is not null && !await _browser.KeyExistsAsync(node.Path, _view))
        {
            // The key disappeared: reload the nearest existing ancestor.
            var path = node.Path;
            foreach (var ancestor in node.SelfAndAncestors().Skip(1))
            {
                if (ancestor.Path is null || await _browser.KeyExistsAsync(ancestor.Path, _view))
                {
                    await ancestor.ReloadAsync();
                    SelectNode(ancestor);
                    break;
                }
            }
            StatusText = string.Format(CultureInfo.CurrentCulture, Strings.TheKeyNoLongerExistsFormat, path.FullPath);
            return;
        }
        await node.ReloadAsync();
        _resolver.Invalidate();
        await LoadNodeAsync(node);
        if (selectedValue is not null)
            SelectedValue = Values.FirstOrDefault(v => string.Equals(v.ValueName, selectedValue, StringComparison.OrdinalIgnoreCase));
        RefreshKnowledgeStatus();
    }

    private async Task SetViewAsync(RegistryViewKind view)
    {
        if (!Environment.Is64BitOperatingSystem || view.Normalize() == _view.Normalize()) return;
        var current = _selectedNode?.Path;
        _view = view;
        _computer = CreateComputer();
        Roots.Clear();
        Roots.Add(_computer);
        _selectedNode = null;
        OnPropertyChanged(nameof(View));
        OnPropertyChanged(nameof(ViewText));
        OnPropertyChanged(nameof(Is64BitView));
        OnPropertyChanged(nameof(Is32BitView));
        _back.Clear();
        _forward.Clear();
        if (current is not null) await NavigateToAsync(current, addToHistory: false);
        else SelectNode(_computer);
    }

    private string CurrentAddress() => _selectedNode?.Path?.ToAddressBarText(ComputerLabel) ?? ComputerLabel;

    // ---------------------------------------------------------------- selection and loading

    private void OnSelectedNodeChanged(RegistryNodeViewModel? previous, RegistryNodeViewModel node)
    {
        if (!_suppressHistory && previous is not null && previous.Path != node.Path)
        {
            _back.Add(previous.Path);
            if (_back.Count > 200) _back.RemoveAt(0);
            _forward.Clear();
        }
        AddressText = CurrentAddress();
        if (node.Path is not null && Settings.Privacy.KeepBrowsingHistory)
        {
            try
            {
                _userData.AddHistory(node.Path.FullPath);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Could not record browsing history");
            }
        }
        CommandManager.InvalidateRequerySuggested();
        _ = LoadNodeAsync(node);
    }

    private async Task LoadNodeAsync(RegistryNodeViewModel node)
    {
        var version = Interlocked.Increment(ref _loadVersion);
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        var token = cts.Token;

        _selectedValue = null;
        OnPropertyChanged(nameof(SelectedValue));
        Values = [];
        ValueListMessage = null;
        _currentKeyInfo = null;
        _keyKnowledge = null;

        if (node.Path is not { } path)
        {
            _keyInspector = Inspector = InspectorViewModel.ForComputer();
            StatusText = _pendingNotice ?? Strings.N5RootKeys;
            _pendingNotice = null;
            return;
        }

        IsBusy = true;
        try
        {
            var contents = await _browser.GetContentsAsync(path, _view, token);
            if (version != _loadVersion) return;

            var items = contents.Values.Select(v => new RegistryValueItem(path, _view, v)).ToList();
            if (contents.Error is null && !items.Any(i => i.IsDefault)) items.Add(RegistryValueItem.UnsetDefault(path, _view));
            Values = new ObservableCollection<RegistryValueItem>(Sort(items));
            ValueListMessage = contents.Error;

            var info = contents.Info;
            _currentKeyInfo = info;
            StatusText = _pendingNotice ?? (contents.AccessDenied
                ? Strings.AccessDenied
                : string.Format(CultureInfo.CurrentCulture, Strings.SubkeysValuesFormat, info.SubKeyCount, info.ValueCount));
            _pendingNotice = null;

            var keyResult = await Task.Run(() => _resolver.Resolve(RegistryEntryIdentity.ForKey(path, _view)), token);
            if (version != _loadVersion) return;
            _keyKnowledge = keyResult;
            _keyInspector = InspectorViewModel.ForKey(path, _view, keyResult, info);
            if (_selectedValue is null) Inspector = _keyInspector;

            // Local knowledge for the value list columns; resolved off the UI thread, never AI.
            var snapshot = items.ToArray();
            var results = await Task.Run(() => snapshot.Select(i => _resolver.Resolve(i.Identity)).ToArray(), token);
            if (version != _loadVersion) return;
            for (var i = 0; i < snapshot.Length; i++) snapshot[i].Knowledge = results[i];
            if (_sortColumn is ValueSortColumn.Description or ValueSortColumn.Knowledge or ValueSortColumn.Risk) ApplySort();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;
            _logger.LogError(ex, "Loading a key failed");
            ValueListMessage = Strings.TheKeyCouldNotBeRead + ex.Message;
        }
        finally
        {
            if (version == _loadVersion) IsBusy = false;
        }
    }

    private async Task ShowValueInspectorAsync(RegistryValueItem? item)
    {
        if (item is null)
        {
            if (_keyInspector is not null) Inspector = _keyInspector;
            return;
        }
        var result = item.Knowledge ?? await Task.Run(() => _resolver.Resolve(item.Identity));
        item.Knowledge ??= result;
        if (ReferenceEquals(_selectedValue, item)) Inspector = InspectorViewModel.ForValue(item, result);
    }

    // ---------------------------------------------------------------- sorting

    private void SortBy(ValueSortColumn column)
    {
        if (_sortColumn == column) _sortDescending = !_sortDescending;
        else
        {
            _sortColumn = column;
            _sortDescending = false;
        }
        OnPropertyChanged(nameof(SortColumn));
        OnPropertyChanged(nameof(SortDescending));
        ApplySort();
    }

    private void ApplySort()
    {
        var selected = _selectedValue;
        _selectedValue = null;
        Values = new ObservableCollection<RegistryValueItem>(Sort(Values));
        _selectedValue = selected;
        OnPropertyChanged(nameof(SelectedValue));
    }

    private IEnumerable<RegistryValueItem> Sort(IEnumerable<RegistryValueItem> items)
    {
        Func<RegistryValueItem, string> key = _sortColumn switch
        {
            ValueSortColumn.Type => i => i.TypeName,
            ValueSortColumn.Data => i => i.DataText,
            ValueSortColumn.Description => i => i.Description,
            ValueSortColumn.Knowledge => i => i.KnowledgeStatusText,
            ValueSortColumn.Risk => i => ((int)(i.Knowledge?.Record?.RiskLevel ?? RiskLevel.Unknown)).ToString(CultureInfo.InvariantCulture),
            _ => i => i.SortName,
        };
        var comparer = StringComparer.CurrentCultureIgnoreCase;
        // (Default) always stays first, as in Registry Editor.
        var ordered = _sortDescending ? items.OrderBy(i => !i.IsDefault).ThenByDescending(key, comparer) : items.OrderBy(i => !i.IsDefault).ThenBy(key, comparer);
        return ordered.ThenBy(i => i.SortName, comparer).ToList();
    }

    // ---------------------------------------------------------------- clipboard

    private void CopyKeyPath(string? format)
    {
        var path = SelectedNode?.Path;
        if (path is null) return;
        CopyText(format == "short" ? path.ShortPath : path.FullPath);
    }

    private void CopyInspectorSummary()
    {
        var i = Inspector;
        var lines = new List<string> { i.DisplayName, i.KindText, i.FullPath, string.Format(CultureInfo.CurrentCulture, Strings.KnowledgeFormat, i.StatusText, i.RiskText) };
        if (i.Title is not null) lines.Add(i.Title);
        if (i.ShortDescription is not null) lines.Add(i.ShortDescription);
        if (i.PlainLanguageDescription is not null) lines.Add(i.PlainLanguageDescription);
        foreach (var s in i.Sources) lines.Add(string.Format(CultureInfo.CurrentCulture, Strings.SourceLineFormat, s.Title + (s.Url is null ? string.Empty : " — " + s.Url)));
        CopyText(string.Join(Environment.NewLine, lines));
    }

    private void CopyText(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            StatusText = Strings.CopiedToTheClipboard;
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            StatusText = Strings.TheClipboardIsInUseBy_eeea;
        }
    }

    // ---------------------------------------------------------------- favorites and history

    public void RefreshFavorites()
    {
        Favorites.Clear();
        foreach (var f in _userData.GetFavorites().OrderBy(f => f.Folder ?? string.Empty, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
            Favorites.Add(f);
    }

    public void RefreshRecent()
    {
        RecentLocations.Clear();
        if (!Settings.Privacy.KeepBrowsingHistory) return;
        foreach (var h in _userData.GetRecentHistory(15)) RecentLocations.Add(h.Path);
    }

    private void AddFavorite()
    {
        var path = SelectedNode?.Path;
        if (path is null) return;
        var name = _dialogs.Prompt(Strings.AddToFavorites, Strings.FavoriteName, path.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (Favorites.Any(f => string.Equals(f.Name, name.Trim(), StringComparison.CurrentCultureIgnoreCase)))
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.AFavoriteNamedAlreadyExistsFormat, name.Trim()), Strings.AddToFavorites);
            return;
        }
        _userData.AddFavorite(name.Trim(), path.FullPath, null);
        RefreshFavorites();
        StatusText = string.Format(CultureInfo.CurrentCulture, Strings.AddedToFavoritesFormat, name.Trim());
    }

    private async Task OrganizeFavoritesAsync()
    {
        var organize = new OrganizeFavoritesViewModel(_userData, _dialogs);
        _dialogs.ShowOrganizeFavorites(organize);
        if (organize.Changed) RefreshFavorites();
        if (organize.OpenRequested is { } favorite) await NavigateToTextAsync(favorite.Path);
    }

    private void RemoveFavorite(Favorite? favorite)
    {
        if (favorite is null) return;
        if (!_dialogs.Confirm(string.Format(CultureInfo.CurrentCulture, Strings.RemoveFromFavoritesFormat, favorite.Name), Strings.RemoveFavorite2)) return;
        _userData.RemoveFavorite(favorite.Id);
        RefreshFavorites();
    }

    // ---------------------------------------------------------------- administrative templates

    /// <summary>Indexes administrative templates in the background. Unchanged templates are skipped quickly.</summary>
    public async Task RunTemplateIngestionAsync(bool rebuild, bool interactive)
    {
        BackgroundStatus = Strings.CheckingAdministrativeTemplates;
        BackgroundProgress = 0;
        CommandManager.InvalidateRequerySuggested();
        var progress = new Progress<AdmxIngestionProgress>(p =>
        {
            if (p.Total == 0) return;
            BackgroundProgress = 100.0 * p.Processed / p.Total;
            BackgroundStatus = string.IsNullOrEmpty(p.CurrentFile) ? "Finishing…" : string.Format(CultureInfo.CurrentCulture, Strings.IndexingAdministrativeTemplatesFormat, p.CurrentFile);
        });
        try
        {
            var summary = await _templates.RunAsync(rebuild, progress);
            if (summary is null)
            {
                if (interactive) StatusText = Strings.AdministrativeTemplateIndexingWasCancelled;
                return;
            }
            if (summary.ChangedAnything)
            {
                _resolver.Invalidate();
                RefreshKnowledgeStatus();
                if (_selectedNode is { } node) await ReloadKnowledgeAsync(node);
            }
            if (interactive || summary.ChangedAnything || summary.FilesFailed > 0)
            {
                StatusText = summary.FilesFound == 0
                    ? Strings.NoAdministrativeTemplatesWereFoundIn_7382
                    : (
                        string.Format(CultureInfo.CurrentCulture, Strings.AdministrativeTemplatesIndexedUnchangedFailedEntriesFormat, summary.FilesIngested, summary.FilesUnchanged, summary.FilesFailed, summary.RecordsWritten));
            }
        }
        finally
        {
            BackgroundStatus = null;
            BackgroundProgress = 0;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private async Task RebuildTemplatesAsync()
    {
        if (!_dialogs.Confirm(Strings.RemoveAllKnowledgeDerivedFromAdministrative_7bed,
                Strings.RebuildTemplateKnowledge)) return;
        await RunTemplateIngestionAsync(rebuild: true, interactive: true);
    }

    /// <summary>Re-resolves knowledge for the current key and values without re-reading the registry.</summary>
    private async Task ReloadKnowledgeAsync(RegistryNodeViewModel node)
    {
        if (node.Path is not { } path || !ReferenceEquals(node, _selectedNode)) return;
        var items = Values.ToArray();
        var keyResult = await Task.Run(() => _resolver.Resolve(RegistryEntryIdentity.ForKey(path, _view)));
        var results = await Task.Run(() => items.Select(i => _resolver.Resolve(i.Identity)).ToArray());
        if (!ReferenceEquals(node, _selectedNode)) return;
        for (var i = 0; i < items.Length; i++) items[i].Knowledge = results[i];
        _keyKnowledge = keyResult;
        _keyInspector = InspectorViewModel.ForKey(path, _view, keyResult, _currentKeyInfo);
        if (_selectedValue is null) Inspector = _keyInspector;
        else Inspector = InspectorViewModel.ForValue(_selectedValue, _selectedValue.Knowledge!);
    }

    // ---------------------------------------------------------------- appearance and status

    private void SetTheme(ThemePreference theme)
    {
        Settings.Appearance.Theme = theme;
        _theme.Apply(theme);
        OnPropertyChanged(nameof(IsThemeSystem));
        OnPropertyChanged(nameof(IsThemeLight));
        OnPropertyChanged(nameof(IsThemeDark));
    }

    private void RefreshKnowledgeStatus()
    {
        try
        {
            var stats = _knowledge.GetStatistics();
            stats.ByStatus.TryGetValue(VerificationStatus.Verified, out var verified);
            KnowledgeStatusText = string.Format(CultureInfo.CurrentCulture, Strings.KnowledgeEntriesVerifiedFormat, stats.TotalEntries, verified);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Knowledge statistics unavailable");
            KnowledgeStatusText = Strings.KnowledgeUnavailable;
        }
    }

    private void ReportError(Exception ex)
    {
        _logger.LogError(ex, "Command failed");
        _dialogs.ShowError(ex.Message);
    }
}
