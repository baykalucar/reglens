using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Input;
using RegLens.AI;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Ai;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.App.ViewModels;

public enum UndescribedRowState { NotDescribed, Waiting, Researching, Described, NotStored, NotRecognized, Failed, Cancelled }

public sealed class UndescribedRow(UndescribedEntry entry, RegistryPath? start = null) : ObservableObject
{
    private bool _isChecked;
    private UndescribedRowState _state;
    private string? _failure;

    public UndescribedEntry Entry { get; } = entry;
    public RegistryEntryIdentity Identity => Entry.Identity;

    public bool IsChecked { get => _isChecked; set => Set(ref _isChecked, value); }

    public string KeyPath => Identity.KeyPath.FullPath;

    /// <summary>The key path relative to the start key (".\Sub\Key"), or the full path outside it.</summary>
    public string RelativePath
    {
        get
        {
            if (start is null) return KeyPath;
            if (Identity.KeyPath.Equals(start)) return ".";
            var prefix = start.FullPath + "\\";
            return KeyPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? ".\\" + KeyPath[prefix.Length..] : KeyPath;
        }
    }

    public string ValueName => Identity.Kind == KnowledgeEntryKind.Value ? RegistryValueFormatter.DisplayName(Identity.ValueName ?? string.Empty) : string.Empty;

    public string TypeText => Identity.Kind == KnowledgeEntryKind.Value && Identity.ValueType is { } t ? RegValueTypeInfo.Name(t) : Strings.Key2;

    public string ContextText => Entry.ParentContext is { } p ? p.Record.Title ?? p.AncestorPath.FullPath : string.Empty;

    public string ContextToolTip => Entry.ParentContext?.AncestorPath.FullPath ?? string.Empty;

    public UndescribedRowState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    public string? Failure
    {
        get => _failure;
        set
        {
            if (Set(ref _failure, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    public string StatusText => _state switch
    {
        UndescribedRowState.Waiting => Strings.UndescribedStatusWaiting,
        UndescribedRowState.Researching => Strings.UndescribedStatusResearching,
        UndescribedRowState.Described => Strings.UndescribedStatusDescribed,
        UndescribedRowState.NotStored => Strings.UndescribedStatusNotStored,
        UndescribedRowState.NotRecognized => Strings.UndescribedStatusNotRecognized,
        UndescribedRowState.Failed => string.Format(CultureInfo.CurrentCulture, Strings.UndescribedStatusFailedFormat, _failure),
        UndescribedRowState.Cancelled => Strings.UndescribedStatusCancelled,
        _ => Strings.UndescribedStatusNotDescribed,
    };

    public string AutomationName => ValueName.Length == 0 ? $"{KeyPath}, {StatusText}" : $"{KeyPath}, {ValueName}, {StatusText}";
}

/// <summary>
/// Report of undescribed entries: lists keys and values under the selected key that no knowledge describes, exports
/// the list, and researches only the entries the user checks, one previewed request each after explicit approval.
/// The registry is never modified and value data is never sent.
/// </summary>
public sealed class UndescribedReportViewModel : ObservableObject
{
    public const int MaxBatch = 50;
    public static readonly IReadOnlyList<int> DepthOptions = [1, 2, 3, 5, 10];

    private readonly UndescribedEntryScanner _scanner;
    private readonly AiResearchServices _ai;
    private readonly IDialogService _dialogs;
    private readonly Func<RegistryPath?> _currentKey;
    private readonly Func<RegistryViewKind> _view;
    private readonly Func<RegistryPath, string?, Task> _goTo;
    private readonly Func<Task> _knowledgeChanged;
    private readonly List<UndescribedEntry> _pending = [];
    private CancellationTokenSource? _cts;
    private bool _includeSubkeys = true;
    private bool _includeValues = true;
    private int _depth = 3;
    private bool _isResearching;
    private int _progressValue;
    private int _progressMaximum = 1;
    private string _status = Strings.UndescribedIntro;
    private UndescribedRow? _selected;
    private RegistryPath? _scannedKey;

    public UndescribedReportViewModel(UndescribedEntryScanner scanner, AiResearchServices ai, IDialogService dialogs, Func<RegistryPath?> currentKey,
        Func<RegistryViewKind> view, Func<RegistryPath, string?, Task> goTo, Func<Task> knowledgeChanged)
    {
        _scanner = scanner;
        _ai = ai;
        _dialogs = dialogs;
        _currentKey = currentKey;
        _view = view;
        _goTo = goTo;
        _knowledgeChanged = knowledgeChanged;
        ScanCommand = new AsyncRelayCommand(ScanAsync, () => !IsBusy && _currentKey() is not null, ReportError);
        StopCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
        CheckAllCommand = new RelayCommand(() => SetChecks(true), () => !IsBusy && Rows.Count > 0);
        UncheckAllCommand = new RelayCommand(() => SetChecks(false), () => !IsBusy && Rows.Count > 0);
        ExportCommand = new AsyncRelayCommand(ExportAsync, () => !IsBusy && Rows.Count > 0, ReportError);
        ResearchCommand = new AsyncRelayCommand(ResearchCheckedAsync, () => !IsBusy && Rows.Any(r => r.IsChecked), ReportError);
        GoToCommand = new AsyncRelayCommand(() => _selected is null ? Task.CompletedTask : _goTo(_selected.Identity.KeyPath, _selected.Identity.ValueName),
            () => _selected is not null);
    }

    public ObservableCollection<UndescribedRow> Rows { get; } = [];

    public ICommand ScanCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand CheckAllCommand { get; }
    public ICommand UncheckAllCommand { get; }
    public ICommand ExportCommand { get; }
    public ICommand ResearchCommand { get; }
    public ICommand GoToCommand { get; }

    public IReadOnlyList<int> Depths => DepthOptions;

    public bool IncludeSubkeys { get => _includeSubkeys; set => Set(ref _includeSubkeys, value); }
    public bool IncludeValues { get => _includeValues; set => Set(ref _includeValues, value); }
    public int Depth { get => _depth; set => Set(ref _depth, Math.Clamp(value, 1, 10)); }

    public string StartKeyText => _currentKey()?.FullPath is { } p
        ? string.Format(CultureInfo.CurrentCulture, Strings.UndescribedStartKeyFormat, p)
        : Strings.UndescribedNoKeySelected;

    public bool IsBusy => _cts is not null;

    public bool IsResearching { get => _isResearching; private set => Set(ref _isResearching, value); }

    /// <summary>Reading the registry has no known total; research counts entries.</summary>
    public bool IsProgressIndeterminate => IsBusy && !_isResearching;

    public int ProgressValue { get => _progressValue; private set => Set(ref _progressValue, value); }

    public int ProgressMaximum { get => _progressMaximum; private set => Set(ref _progressMaximum, value); }

    public string ProgressText => _isResearching
        ? string.Format(CultureInfo.CurrentCulture, Strings.UndescribedProgressCountFormat, _progressValue, _progressMaximum)
        : string.Empty;

    public string Status { get => _status; private set => Set(ref _status, value); }

    public UndescribedRow? SelectedRow
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            OnPropertyChanged(nameof(PreviewText));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The exact request text that would be sent for the selected entry.</summary>
    public string PreviewText => _selected is null ? Strings.UndescribedSelectEntryToPreview : BuildPlan(_selected).PreviewText;

    public int CheckedCount => Rows.Count(r => r.IsChecked);

    public string CheckedText => string.Format(CultureInfo.CurrentCulture, Strings.UndescribedCheckedFormat, CheckedCount, Rows.Count);

    /// <summary>Refreshes text that depends on the main window's selection.</summary>
    public void OnActivated()
    {
        OnPropertyChanged(nameof(StartKeyText));
        CommandManager.InvalidateRequerySuggested();
    }

    public void Cancel() => _cts?.Cancel();

    private void ReportError(Exception ex) => Status = ex.Message;

    private void SetChecks(bool value)
    {
        foreach (var row in Rows) row.IsChecked = value && row.State is not UndescribedRowState.Described;
        RowsChanged();
    }

    private void RowsChanged()
    {
        OnPropertyChanged(nameof(CheckedCount));
        OnPropertyChanged(nameof(CheckedText));
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetProgress(int done)
    {
        ProgressValue = done;
        OnPropertyChanged(nameof(ProgressText));
    }

    private CancellationTokenSource Begin()
    {
        var cts = _cts = new CancellationTokenSource();
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        CommandManager.InvalidateRequerySuggested();
        return cts;
    }

    private void End(CancellationTokenSource cts)
    {
        _cts = null;
        cts.Dispose();
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(IsProgressIndeterminate));
        CommandManager.InvalidateRequerySuggested();
    }

    private async Task ScanAsync()
    {
        if (_currentKey() is not { } start) return;
        var view = _view();
        var options = new UndescribedScanOptions(_includeSubkeys, _includeValues, _depth);
        foreach (var row in Rows) row.PropertyChanged -= OnRowChanged;
        Rows.Clear();
        SelectedRow = null;
        lock (_pending) _pending.Clear();
        _scannedKey = start;
        RowsChanged();
        var cts = Begin();

        var progress = new Progress<UndescribedScanProgress>(p =>
        {
            Flush();
            Status = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedScanningFormat, p.KeysVisited, p.Found, p.CurrentPath);
        });
        void OnFound(UndescribedEntry e)
        {
            lock (_pending) _pending.Add(e);
        }

        try
        {
            var result = await Task.Run(() => _scanner.Scan(start, view, options, OnFound, progress, cts.Token), cts.Token);
            Flush();
            Status = (result.Truncated
                         ? string.Format(CultureInfo.CurrentCulture, Strings.UndescribedTruncatedFormat, options.MaxEntries)
                         : string.Format(CultureInfo.CurrentCulture, Strings.UndescribedDoneFormat, Rows.Count, start.FullPath, result.KeysVisited))
                     + (result.AccessDenied > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.KeysCouldNotBeReadAccess_ba7fFormat, result.AccessDenied) : string.Empty);
        }
        catch (OperationCanceledException)
        {
            Flush();
            Status = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedStoppedFormat, Rows.Count);
        }
        finally
        {
            End(cts);
            RowsChanged();
        }
    }

    private void Flush()
    {
        List<UndescribedEntry> batch;
        lock (_pending)
        {
            if (_pending.Count == 0) return;
            batch = [.. _pending];
            _pending.Clear();
        }
        foreach (var e in batch)
        {
            var row = new UndescribedRow(e, _scannedKey);
            row.PropertyChanged += OnRowChanged;
            Rows.Add(row);
        }
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(UndescribedRow.IsChecked)) RowsChanged();
    }

    private ResearchPlan BuildPlan(UndescribedRow row) => _ai.Builder.Build(new ResearchContext
    {
        Identity = row.Identity,
        WindowsVersion = _ai.WindowsVersionForRequests,
        ParentKnowledge = row.Entry.ParentContext?.Record is { Origin: not KnowledgeOrigin.AI } parent ? parent : null,
    }, Math.Clamp(_ai.Current.MaxOutputTokens, 1000, 64000));

    private async Task ExportAsync()
    {
        var name = (_scannedKey?.Name ?? "registry").Replace(' ', '-');
        var file = _dialogs.SaveFile(Strings.UndescribedExportCsvTitle, Strings.UndescribedCsvFilter, $"RegLens-undescribed-{name}.csv");
        if (file is null) return;
        var text = BuildCsv(Rows.ToList());
        await File.WriteAllTextAsync(file, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Status = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedExportedFormat, Rows.Count, file);
    }

    /// <summary>Comma-separated list of the rows: paths, names and types only, never data.</summary>
    public static string BuildCsv(IReadOnlyList<UndescribedRow> rows)
    {
        static string Field(string text) => text.IndexOfAny([',', '"', '\r', '\n']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
        var csv = new StringBuilder();
        csv.AppendLine(string.Join(",", new[] { Strings.Key2, Strings.Value, Strings.Type, Strings.UndescribedContextHeader, Strings.Status }.Select(Field)));
        foreach (var r in rows)
            csv.AppendLine(string.Join(",", new[] { r.KeyPath, r.ValueName, r.TypeText, r.ContextText, r.StatusText }.Select(Field)));
        return csv.ToString();
    }

    private async Task ResearchCheckedAsync()
    {
        var batch = Rows.Where(r => r.IsChecked).ToList();
        if (batch.Count == 0) return;
        if (batch.Count > MaxBatch)
        {
            _dialogs.ShowInfo(string.Format(CultureInfo.CurrentCulture, Strings.UndescribedTooManyFormat, MaxBatch, batch.Count), Strings.UndescribedEntries);
            return;
        }
        if (_ai.ConfigurationProblem() is { } problem)
        {
            _dialogs.ShowInfo(problem + Strings.OpenAIProviderSettingsToConfigure_d528, Strings.UndescribedEntries);
            return;
        }
        if (_ai.Enrichment.CheckLimits(_ai.Limits) is { } limit)
        {
            _dialogs.ShowInfo(limit, Strings.UndescribedEntries);
            return;
        }

        var usage = _ai.Enrichment.GetUsage();
        var provider = AiResearchServices.ProviderDisplayName(_ai.Current.Provider);
        var message = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedConfirmFormat, batch.Count, provider, usage.RequestsToday, _ai.Limits.MaxRequestsPerDay);
        if (!_dialogs.Confirm(message, Strings.UndescribedEntries)) return;

        ProgressMaximum = batch.Count;
        SetProgress(0);
        IsResearching = true;
        var cts = Begin();
        foreach (var row in batch) row.State = UndescribedRowState.Waiting;
        int described = 0, notDescribed = 0, failed = 0;
        string? stopReason = null;
        var aiProvider = _ai.CreateProvider();
        try
        {
            for (var i = 0; i < batch.Count; i++)
            {
                var row = batch[i];
                if (cts.IsCancellationRequested)
                {
                    row.State = UndescribedRowState.Cancelled;
                    continue;
                }
                SetProgress(i);
                Status = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedResearchingFormat, i + 1, batch.Count, row.KeyPath);
                row.State = UndescribedRowState.Researching;
                try
                {
                    var outcome = await _ai.Enrichment.ResearchAsync(BuildPlan(row), aiProvider, _ai.Limits, cts.Token);
                    row.State = !outcome.Recognized ? UndescribedRowState.NotRecognized
                        : outcome.Stored ? UndescribedRowState.Described : UndescribedRowState.NotStored;
                    if (row.State == UndescribedRowState.Described)
                    {
                        described++;
                        row.IsChecked = false;
                    }
                    else notDescribed++;
                }
                catch (OperationCanceledException)
                {
                    row.State = UndescribedRowState.Cancelled;
                }
                catch (AiProviderException ex)
                {
                    row.Failure = ex.Message;
                    row.State = UndescribedRowState.Failed;
                    failed++;
                    // Limits and configuration problems apply to every remaining entry; stop instead of repeating them.
                    if (ex.Kind is AiFailureKind.NotConfigured or AiFailureKind.LimitReached or AiFailureKind.Authentication or AiFailureKind.RateLimited)
                    {
                        stopReason = ex.Message;
                        foreach (var rest in batch.Skip(i + 1)) rest.State = UndescribedRowState.Cancelled;
                        break;
                    }
                }
            }
        }
        finally
        {
            SetProgress(batch.Count);
            IsResearching = false;
            OnPropertyChanged(nameof(ProgressText));
            End(cts);
            RowsChanged();
        }

        Status = string.Format(CultureInfo.CurrentCulture, Strings.UndescribedResearchDoneFormat, described, notDescribed, failed)
                 + (stopReason is null ? string.Empty : " " + stopReason);
        if (described > 0) await _knowledgeChanged();
    }
}
