using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using System.Windows.Threading;
using RegLens.App.Infrastructure;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.App.ViewModels;

public sealed class KnowledgeHitRow(KnowledgeSearchHit hit)
{
    public KnowledgeRecord Record { get; } = hit.Record;

    public string Title => Record.Title ?? (Record.Target.ValueName is { } v ? RegistryValueFormatter.DisplayName(v) : Record.Target.Path);

    public string Entry => Record.Target.ValueName is null
        ? Record.Target.Path
        : $"{Record.Target.Path} : {RegistryValueFormatter.DisplayName(Record.Target.ValueName)}";

    public string Kind => (Record.Kind == KnowledgeEntryKind.Key ? "Key" : "Value") + (Record.Target.IsPattern ? " pattern" : string.Empty);

    public string StatusKey => Record.Verification.Status.ToString();

    public string Status => Record.Verification.Status.DisplayName();

    public string Origin => Record.Origin switch
    {
        KnowledgeOrigin.Curated => "Curated",
        KnowledgeOrigin.AdministrativeTemplate => "Administrative template",
        KnowledgeOrigin.AI => "AI research",
        KnowledgeOrigin.User => "User",
        KnowledgeOrigin.Remote => "Shared",
        _ => Record.Origin.ToString(),
    };

    public string RiskKey => Record.RiskLevel.ToString();

    public string Risk => Record.RiskLevel == RiskLevel.Unknown ? string.Empty : Record.RiskLevel.ToString();

    public string Snippet { get; } = hit.Snippet ?? string.Empty;

    public string Category => Record.Category ?? string.Empty;

    /// <summary>The key to open: the record's key, or for a pattern the part of the path before the first wildcard.</summary>
    public string? NavigablePath
    {
        get
        {
            var path = Record.Target.Path;
            if (!Record.Target.IsPattern) return path;
            var segments = path.Split('\\');
            var fixedSegments = segments.TakeWhile(s => s.IndexOfAny(['*', '?', '{', '[']) < 0).ToArray();
            return fixedSegments.Length == 0 ? null : string.Join('\\', fixedSegments);
        }
    }

    public string AutomationName => $"{Title}, {Entry}, {Status}";
}

/// <summary>Full-text search over the local knowledge base. Local only; never calls AI.</summary>
public sealed class KnowledgeSearchViewModel : ObservableObject
{
    private readonly IKnowledgeRepository _knowledge;
    private readonly Func<string, string?, Task> _goTo;
    private readonly DispatcherTimer _debounce;
    private string _query = string.Empty;
    private string _status = "Describe a setting in words, for example \"file extension visibility\" or \"remote desktop\".";
    private KnowledgeHitRow? _selected;
    private int _version;

    public KnowledgeSearchViewModel(IKnowledgeRepository knowledge, Func<string, string?, Task> goTo)
    {
        _knowledge = knowledge;
        _goTo = goTo;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await SearchAsync();
        };
        SearchCommand = new AsyncRelayCommand(SearchAsync);
        GoToCommand = new AsyncRelayCommand(GoToAsync, () => _selected?.NavigablePath is not null);
    }

    public ObservableCollection<KnowledgeHitRow> Results { get; } = [];

    public ICommand SearchCommand { get; }
    public ICommand GoToCommand { get; }

    public string Query
    {
        get => _query;
        set
        {
            if (!Set(ref _query, value)) return;
            _debounce.Stop();
            _debounce.Start();
        }
    }

    public string Status { get => _status; private set => Set(ref _status, value); }

    public KnowledgeHitRow? SelectedResult
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            OnPropertyChanged(nameof(Detail));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>Description of the selected entry with its provenance.</summary>
    public string Detail
    {
        get
        {
            if (_selected?.Record is not { } r) return string.Empty;
            var text = r.PlainLanguageDescription ?? r.ShortDescription ?? r.TechnicalDescription ?? "No description.";
            var source = r.Sources.FirstOrDefault() is { } s ? (s.Title.Length > 0 ? s.Title : s.Publisher ?? s.Url ?? s.LocalReference) : null;
            return $"{text}\n\n{_selected.Status} · {_selected.Origin}" + (source is null ? string.Empty : " · " + source)
                   + (r.Target.IsPattern ? "\nThis entry describes a family of keys or values matching a pattern." : string.Empty);
        }
    }

    public async Task SearchAsync()
    {
        var query = _query.Trim();
        var version = ++_version;
        if (query.Length == 0)
        {
            Results.Clear();
            Status = "Enter words to search the local knowledge base.";
            return;
        }
        var hits = await Task.Run(() => _knowledge.Search(query, 200));
        if (version != _version) return;
        Results.Clear();
        foreach (var hit in hits) Results.Add(new KnowledgeHitRow(hit));
        SelectedResult = Results.FirstOrDefault();
        Status = hits.Count == 0
            ? "No local knowledge matches. Unknown entries stay unknown; try other words."
            : string.Create(CultureInfo.CurrentCulture, $"{hits.Count} entries") + (hits.Count == 200 ? " (first 200 shown)." : ".");
    }

    private Task GoToAsync() => _selected?.NavigablePath is { } path ? _goTo(path, _selected.Record.Target.IsPattern ? null : _selected.Record.Target.ValueName) : Task.CompletedTask;
}
