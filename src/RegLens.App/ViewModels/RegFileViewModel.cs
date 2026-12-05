using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Knowledge;
using RegLens.Core.RegFiles;
using RegLens.Core.Registry;
using RegLens.Knowledge;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

public sealed class RegFileRow(RegFileAnalysisRow row)
{
    public RegFileAnalysisRow Analysis { get; } = row;

    public int Line => Analysis.Operation.LineNumber;

    public string Operation => Analysis.Operation.Kind switch
    {
        RegFileOperationKind.CreateKey => "Create key",
        RegFileOperationKind.DeleteKey => "Delete key",
        RegFileOperationKind.SetValue => "Set value",
        RegFileOperationKind.DeleteValue => "Delete value",
        _ => Analysis.Operation.Kind.ToString(),
    };

    public string KeyPath => Analysis.Operation.KeyPath.FullPath;

    public string ValueName => Analysis.Operation.Kind is RegFileOperationKind.SetValue or RegFileOperationKind.DeleteValue
        ? RegistryValueFormatter.DisplayName(Analysis.Operation.ValueName ?? Analysis.Operation.Value?.Name ?? string.Empty)
        : string.Empty;

    public string TypeName => Analysis.Operation.Value?.TypeName ?? string.Empty;

    public string Existing => Analysis.ExistingText;

    public string Proposed => Analysis.ProposedText;

    public string Effect => Analysis.Effect switch
    {
        RegFileEffect.CreateKey => "Creates key",
        RegFileEffect.KeyAlreadyExists => "No change",
        RegFileEffect.DeleteKey => "Deletes key",
        RegFileEffect.KeyAlreadyAbsent => "No change",
        RegFileEffect.CreateValue => "Creates value",
        RegFileEffect.ModifyValue => "Modifies value",
        RegFileEffect.ValueUnchanged => "No change",
        RegFileEffect.DeleteValue => "Deletes value",
        RegFileEffect.ValueAlreadyAbsent => "No change",
        _ => "Unknown (cannot read)",
    };

    public bool ChangesRegistry => Analysis.ChangesRegistry;

    public KnowledgeRecord? Record => Analysis.Knowledge?.Record;

    /// <summary>Documented meaning of the proposed data, or the entry's own description.</summary>
    public string Meaning => Analysis.ProposedMeaning is { } m ? m : Record is { } r ? r.ShortDescription ?? r.Title ?? string.Empty : string.Empty;

    public string KnowledgeStatusKey => Analysis.Knowledge is { HasKnowledge: true } k ? k.EffectiveStatus.ToString() : "None";

    public string KnowledgeStatus => Analysis.Knowledge is { HasKnowledge: true } k ? k.EffectiveStatus.DisplayName() : "No knowledge";

    public string RiskKey => Analysis.Risk.Level.ToString();

    public string Risk => Analysis.Risk.Level == RiskLevel.Unknown ? "Unknown" : Analysis.Risk.Level.ToString();

    public bool HasWarnings => Analysis.Warnings.Count > 0;

    public string AutomationName => $"Line {Line}, {Operation}, {KeyPath} {ValueName}, {Effect}";

    public string Detail
    {
        get
        {
            var sb = new StringBuilder();
            sb.Append(Operation).Append(": ").Append(KeyPath);
            if (ValueName.Length > 0) sb.Append(" : ").Append(ValueName);
            sb.Append("\nCurrent: ").Append(Existing).Append("\nIn file: ").Append(Proposed).Append("\nEffect: ").Append(Effect);
            sb.Append("\nRisk: ").Append(Risk);
            foreach (var reason in Analysis.Risk.Reasons) sb.Append("\n  ").Append(reason);
            if (Record is { } r)
            {
                sb.Append("\n\n").Append(r.Title ?? "Knowledge").Append(" (").Append(KnowledgeStatus).Append(')');
                if (Analysis.ProposedMeaning is { } meaning) sb.Append("\nMeaning of the new data: ").Append(meaning);
                if ((r.PlainLanguageDescription ?? r.ShortDescription) is { } d) sb.Append('\n').Append(d);
                if (r.ModificationImpact is { } impact) sb.Append("\nImpact: ").Append(impact);
            }
            else
            {
                sb.Append("\n\nNo local knowledge describes this entry; its meaning is unknown.");
            }
            foreach (var warning in Analysis.Warnings) sb.Append("\nWarning: ").Append(warning);
            return sb.ToString();
        }
    }
}

/// <summary>
/// Smart .reg file viewer. Opening a file never changes the registry: it is parsed, compared with the current state
/// and explained. Import is an explicit, confirmed action that applies each change through the change service.
/// </summary>
public sealed class RegFileViewModel : ObservableObject
{
    private readonly RegFileDocument _document;
    private readonly RegFileAnalyzer _analyzer;
    private readonly RegistryChangeService _changes;
    private readonly AccessModeState _accessMode;
    private readonly IDialogService _dialogs;
    private readonly Func<RegistryPath, string?, Task> _goTo;
    private readonly Func<Task> _afterImport;
    private readonly ILogger _logger;
    private RegFileRow? _selected;
    private string _summary = "Analyzing…";
    private bool _busy;

    public RegFileViewModel(string filePath, RegFileDocument document, RegistryViewKind view, RegFileAnalyzer analyzer, RegistryChangeService changes,
        AccessModeState accessMode, IDialogService dialogs, Func<RegistryPath, string?, Task> goTo, Func<Task> afterImport, ILogger logger)
    {
        FilePath = filePath;
        _document = document;
        View = view;
        _analyzer = analyzer;
        _changes = changes;
        _accessMode = accessMode;
        _dialogs = dialogs;
        _goTo = goTo;
        _afterImport = afterImport;
        _logger = logger;
        Errors = document.Errors.Select(e => $"Line {e.LineNumber}: {e.Message}" + (e.LineText.Length > 0 ? $"  ({Truncate(e.LineText, 120)})" : string.Empty)).ToList();
        ImportCommand = new AsyncRelayCommand(ImportAsync, () => CanImport, ex => _dialogs.ShowError(ex.Message, "Import"));
        RefreshCommand = new AsyncRelayCommand(AnalyzeAsync, () => !_busy);
        GoToCommand = new AsyncRelayCommand(() => _selected is null ? Task.CompletedTask
                : _goTo(_selected.Analysis.Operation.KeyPath, _selected.ValueName.Length > 0 ? _selected.Analysis.Operation.ValueName ?? _selected.Analysis.Operation.Value?.Name : null),
            () => _selected is not null);
    }

    public string FilePath { get; }

    public string Title => "Registry File - " + Path.GetFileName(FilePath);

    public RegistryViewKind View { get; }

    public string FileInfo => $"{FilePath}  ·  {(_document.Format == RegFileFormat.Regedit4 ? "REGEDIT4" : "Version 5.00")}, {_document.EncodingName}  ·  " +
                              $"compared with the {View.DisplayName()} registry view";

    public ObservableCollection<RegFileRow> Rows { get; } = [];

    public IReadOnlyList<string> Errors { get; }

    public bool HasErrors => Errors.Count > 0;

    public string ErrorHeading => $"This file contains {Errors.Count} error(s) and cannot be imported. Nothing is guessed: fix the file or use a different one.";

    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public RegFileRow? SelectedRow
    {
        get => _selected;
        set
        {
            if (!Set(ref _selected, value)) return;
            OnPropertyChanged(nameof(Detail));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public string Detail => _selected?.Detail ?? "Select an operation to see what it does.";

    public ICommand ImportCommand { get; }
    public ICommand RefreshCommand { get; }
    public ICommand GoToCommand { get; }

    public bool CanImport => !_busy && !HasErrors && _accessMode.IsEditingEnabled && Rows.Any(r => r.ChangesRegistry);

    public string ImportHint => HasErrors ? string.Empty
        : !_accessMode.IsEditingEnabled ? "Read-only mode: choose Edit > Enable Editing in the main window to import."
        : "Import applies each change shown as Creates, Modifies or Deletes after your confirmation.";

    public async Task AnalyzeAsync()
    {
        _busy = true;
        try
        {
            var selectedLine = _selected?.Line;
            var rows = await Task.Run(() => _analyzer.Analyze(_document, View));
            Rows.Clear();
            foreach (var row in rows) Rows.Add(new RegFileRow(row));
            SelectedRow = Rows.FirstOrDefault(r => r.Line == selectedLine) ?? Rows.FirstOrDefault();
            Summary = Summarize(rows);
            OnPropertyChanged(nameof(ImportHint));
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private static string Summarize(IReadOnlyList<RegFileAnalysisRow> rows)
    {
        int Count(params RegFileEffect[] effects) => rows.Count(r => effects.Contains(r.Effect));
        var changing = rows.Where(r => r.ChangesRegistry).ToList();
        var highest = changing.Count == 0 ? RiskLevel.Unknown : changing.Max(r => r.Risk.Level);
        var text = string.Create(CultureInfo.CurrentCulture,
            $"{rows.Count} operations: {Count(RegFileEffect.CreateKey, RegFileEffect.CreateValue)} create, {Count(RegFileEffect.ModifyValue)} modify, " +
            $"{Count(RegFileEffect.DeleteKey, RegFileEffect.DeleteValue)} delete, {Count(RegFileEffect.KeyAlreadyExists, RegFileEffect.KeyAlreadyAbsent, RegFileEffect.ValueUnchanged, RegFileEffect.ValueAlreadyAbsent)} without effect");
        if (Count(RegFileEffect.Unknown) is var unknown and > 0) text += string.Create(CultureInfo.CurrentCulture, $", {unknown} unknown (cannot be read)");
        text += ".";
        if (changing.Count > 0 && highest != RiskLevel.Unknown) text += $" Highest risk: {highest}.";
        var warnings = rows.Sum(r => r.Warnings.Count);
        if (warnings > 0) text += string.Create(CultureInfo.CurrentCulture, $" {warnings} conflict(s) with verified knowledge.");
        return text;
    }

    private async Task ImportAsync()
    {
        // Re-read the registry so the confirmation matches the current state.
        var displayed = Rows.Select(r => (r.Line, r.Analysis.Effect, r.Existing)).ToList();
        await AnalyzeAsync();
        if (!displayed.SequenceEqual(Rows.Select(r => (r.Line, r.Analysis.Effect, r.Existing))))
        {
            _dialogs.ShowInfo("The registry changed since this file was analyzed. The list has been updated; review it and import again.", "Import");
            return;
        }

        var changing = Rows.Where(r => r.ChangesRegistry).ToList();
        if (changing.Count == 0) return;
        var highest = changing.Max(r => r.Analysis.Risk.Level);
        var deletesKeys = changing.Any(r => r.Analysis.Effect == RegFileEffect.DeleteKey);
        var message = string.Create(CultureInfo.CurrentCulture,
            $"Import {changing.Count} change(s) from {Path.GetFileName(FilePath)} into the {View.DisplayName()} registry view?\n\n{Summary}\n\n") +
            "Changes are applied in file order. Each one is backed up, verified and recorded in Change History, where it can be undone individually. " +
            "If a change fails, the import stops; changes already applied stay applied.";
        string? acknowledgement = highest >= RiskLevel.High || deletesKeys
            ? deletesKeys ? "I understand that keys listed as Deletes key are deleted with all of their subkeys and values." : "I understand that these changes can affect how Windows or applications work."
            : null;
        if (!_dialogs.ConfirmWithAcknowledgement("Import Registry File", message, acknowledgement, "_Import")) return;

        _busy = true;
        var batch = Guid.NewGuid();
        var applied = 0;
        string? stoppedAt = null;
        try
        {
            foreach (var row in changing)
            {
                var operation = row.Analysis.ToRegistryOperation(View)!;
                var knowledge = row.Analysis.Knowledge;
                var knowledgeRisk = knowledge?.Record is { } rec && knowledge.EffectiveStatus == VerificationStatus.Verified ? rec.RiskLevel : RiskLevel.Unknown;
                try
                {
                    var preview = await Task.Run(() => _changes.Prepare(operation, knowledgeRisk));
                    if (!preview.CanApply)
                    {
                        stoppedAt = $"Line {row.Line} ({row.Operation}): {preview.BlockingReason}";
                        break;
                    }
                    await Task.Run(() => _changes.Apply(preview, batch));
                    applied++;
                }
                catch (Exception ex)
                {
                    if (ex is not RegistryOperationException) _logger.LogError(ex, "Import step failed");
                    stoppedAt = $"Line {row.Line} ({row.Operation}): {ex.Message}";
                    break;
                }
            }
        }
        finally
        {
            _busy = false;
        }

        _logger.LogInformation("Registry file import: {Applied} of {Total} changes applied", applied, changing.Count);
        await _afterImport();
        await AnalyzeAsync();
        if (stoppedAt is null)
        {
            _dialogs.ShowInfo(string.Create(CultureInfo.CurrentCulture, $"{applied} change(s) applied and verified."), "Import Registry File");
        }
        else
        {
            _dialogs.ShowError(string.Create(CultureInfo.CurrentCulture,
                $"The import stopped after {applied} of {changing.Count} change(s).\n\n{stoppedAt}\n\n") +
                "Changes that were applied are listed in Edit > Change History and can be undone there.", "Import Registry File");
        }
    }

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
