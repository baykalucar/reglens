using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Windows.Media;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Registry;

namespace RegLens.App.ViewModels;

/// <summary>A key in the registry tree. Children load lazily on first expansion.</summary>
public sealed class RegistryNodeViewModel : ObservableObject
{
    private static readonly ObservableCollection<RegistryNodeViewModel> NoChildren = [];

    private readonly Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>>? _loader;
    private readonly Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>>? _resolver;
    private int _loadVersion;
    private ObservableCollection<RegistryNodeViewModel> _children;
    private Task? _loading;
    private bool _isExpanded;
    private bool _isSelected;
    private bool _accessDenied;
    private string? _error;
    private string _name;

    private RegistryNodeViewModel(string name, RegistryPath? path, RegistryNodeViewModel? parent, bool hasChildren,
        Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>>? loader,
        Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>>? resolver = null)
    {
        _name = name;
        Path = path;
        Parent = parent;
        _loader = loader;
        _resolver = resolver;
        _children = hasChildren ? [CreatePlaceholder(this)] : NoChildren;
    }

    /// <param name="loader">Lists a node's children.</param>
    /// <param name="resolver">
    /// Optional: queries the children of a node whose listing returned unresolved children (large keys), so their
    /// expanders can be corrected in the background.
    /// </param>
    public static RegistryNodeViewModel CreateComputer(string label, Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>> loader,
        Func<RegistryNodeViewModel, Task<IReadOnlyList<KeyChild>>>? resolver = null)
    {
        var computer = new RegistryNodeViewModel(label, null, null, false, loader, resolver);
        var hives = new ObservableCollection<RegistryNodeViewModel>();
        foreach (var hive in RegistryHiveInfo.All)
            hives.Add(new RegistryNodeViewModel(hive.FullName(), RegistryPath.Root(hive), computer, true, loader, resolver));
        computer._children = hives;
        computer.IsLoaded = true;
        return computer;
    }

    private static RegistryNodeViewModel CreatePlaceholder(RegistryNodeViewModel parent) =>
        new(string.Empty, null, parent, false, null) { IsPlaceholder = true };

    /// <summary>Key path; null for the Computer root.</summary>
    public RegistryPath? Path { get; private set; }

    public RegistryNodeViewModel? Parent { get; }

    public bool IsComputer => Path is null && !IsPlaceholder;

    public bool IsPlaceholder { get; private init; }

    public bool IsLoaded { get; private set; }

    public string Name
    {
        get => _name;
        private set => Set(ref _name, value);
    }

    public ObservableCollection<RegistryNodeViewModel> Children
    {
        get => _children;
        private set => Set(ref _children, value);
    }

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (!Set(ref _isExpanded, value)) return;
            OnPropertyChanged(nameof(Icon));
            if (value) _ = EnsureLoadedAsync();
        }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    public bool AccessDenied
    {
        get => _accessDenied;
        private set => Set(ref _accessDenied, value);
    }

    /// <summary>Error encountered while listing subkeys, shown as a tooltip.</summary>
    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    public string AutomationName => IsComputer ? Name : AccessDenied ? Name + Strings.AccessDenied2 : Name;

    public ImageSource? Icon => IsComputer ? StockIcons.Computer : IsExpanded && Children.Count > 0 ? StockIcons.FolderOpen : StockIcons.Folder;

    public Task EnsureLoadedAsync()
    {
        if (IsLoaded || _loader is null || Path is null) return Task.CompletedTask;
        return _loading ??= LoadAsync();
    }

    private async Task LoadAsync()
    {
        var version = ++_loadVersion;
        var unresolved = false;
        try
        {
            var children = await _loader!(this);
            var list = new ObservableCollection<RegistryNodeViewModel>();
            foreach (var child in children)
            {
                list.Add(new RegistryNodeViewModel(child.Name, Path!.Append(child.Name), this, child.HasChildren, _loader, _resolver) { AccessDenied = child.AccessDenied });
                unresolved |= !child.Resolved;
            }
            Children = list.Count == 0 ? NoChildren : list;
            Error = null;
        }
        catch (RegistryOperationException ex)
        {
            Children = NoChildren;
            AccessDenied = ex.Kind == RegistryErrorKind.AccessDenied;
            Error = ex.Message;
        }
        finally
        {
            IsLoaded = true;
            _loading = null;
            OnPropertyChanged(nameof(Icon));
            OnPropertyChanged(nameof(AutomationName));
        }
        if (unresolved && _resolver is not null) _resolving = ResolveChildrenAsync(version);
    }

    private Task? _resolving;

    /// <summary>Completes when the background check of a large key's children has finished (for tests).</summary>
    public Task ResolvingTask => _resolving ?? Task.CompletedTask;

    /// <summary>Corrects the expanders of children listed without checking for subkeys. Stale results are ignored.</summary>
    private async Task ResolveChildrenAsync(int version)
    {
        IReadOnlyList<KeyChild> resolved;
        try
        {
            resolved = await _resolver!(this);
        }
        catch (Exception ex) when (ex is RegistryOperationException or OperationCanceledException)
        {
            return; // Children keep their expanders; expanding one shows its actual state or error.
        }
        if (version != _loadVersion) return;
        var byName = resolved.ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var child in Children)
        {
            if (child.IsLoaded || child._loading is not null || !byName.TryGetValue(child.Name, out var info)) continue;
            child.AccessDenied = info.AccessDenied;
            if (!info.HasChildren) child.Children = NoChildren;
            child.OnPropertyChanged(nameof(AutomationName));
        }
    }

    /// <summary>Discards loaded children so the next expansion reads the registry again.</summary>
    public async Task ReloadAsync()
    {
        if (Path is null) return;
        if (_loading is not null) await _loading;
        var expandedNames = Children.Where(c => c.IsExpanded).Select(c => c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IsLoaded = false;
        await EnsureLoadedAsync();
        foreach (var child in Children.Where(c => expandedNames.Contains(c.Name))) child.IsExpanded = true;
    }

    public RegistryNodeViewModel? FindChild(string name) =>
        Children.FirstOrDefault(c => !c.IsPlaceholder && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    public IEnumerable<RegistryNodeViewModel> SelfAndAncestors()
    {
        for (var node = this; node is not null; node = node.Parent) yield return node;
    }

    public override string ToString() => Path?.FullPath ?? Name;
}
