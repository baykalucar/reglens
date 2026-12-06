using RegLens.App.Resources;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

/// <summary>A row in the change history.</summary>
public sealed class ChangeRow(RegistryChange change)
{
    public RegistryChange Change { get; } = change;

    public string Time => Change.TimestampUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public string Operation => Change.Operation switch
    {
        RegistryOperationKind.CreateKey => Strings.CreateKey,
        RegistryOperationKind.DeleteKey => Strings.DeleteKey,
        RegistryOperationKind.RenameKey => Strings.RenameKey,
        RegistryOperationKind.SetValue => Strings.SetValue,
        RegistryOperationKind.DeleteValue => Strings.DeleteValue,
        RegistryOperationKind.RenameValue => Strings.RenameValue,
        _ => Change.Operation.ToString(),
    };

    public string Entry => Change.ValueName is null
        ? Change.KeyPath
        : $"{Change.KeyPath} : {RegistryValueFormatter.DisplayName(Change.ValueName)}";

    public string Before => Change.BeforeSummary ?? string.Empty;

    public string After => Change.AfterSummary ?? string.Empty;

    public string RiskKey => Change.Risk.ToString();

    public string Risk => DisplayNames.Risk(Change.Risk);

    public string Status => Change.Status switch
    {
        RegistryChangeStatus.Applied => Strings.Applied,
        RegistryChangeStatus.Undone => string.Format(CultureInfo.CurrentCulture, Strings.UndoneAtFormat, Change.UndoneUtc?.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
        RegistryChangeStatus.Failed => string.Format(CultureInfo.CurrentCulture, Strings.FailedWithErrorFormat, Change.Error),
        _ => Change.Status.ToString(),
    };

    public string View => Change.View.DisplayName();

    public bool CanUndo => Change.Status == RegistryChangeStatus.Applied && Change.BackupFile is not null && File.Exists(Change.BackupFile);

    public string AutomationName => $"{Time}, {Operation}, {Entry}, {Status}";
}

/// <summary>Change history window: lists recorded changes and undoes them through the change service.</summary>
public sealed class ChangeHistoryViewModel : ObservableObject
{
    private readonly RegistryChangeService _changes;
    private readonly IUserDataRepository _userData;
    private readonly AccessModeState _accessMode;
    private readonly IDialogService _dialogs;
    private readonly Func<RegistryChange, Task> _afterUndo;
    private readonly Func<string, Task> _goTo;
    private readonly string _backupFolder;
    private readonly ILogger _logger;
    private ChangeRow? _selected;
    private bool _busy;

    public ChangeHistoryViewModel(RegistryChangeService changes, IUserDataRepository userData, AccessModeState accessMode, IDialogService dialogs,
        string backupFolder, Func<RegistryChange, Task> afterUndo, Func<string, Task> goTo, ILogger logger)
    {
        _changes = changes;
        _userData = userData;
        _accessMode = accessMode;
        _dialogs = dialogs;
        _backupFolder = backupFolder;
        _afterUndo = afterUndo;
        _goTo = goTo;
        _logger = logger;
        UndoCommand = new AsyncRelayCommand(UndoSelectedAsync, () => _selected?.CanUndo == true && !_busy, ex => _dialogs.ShowError(ex.Message, Strings.Undo));
        GoToCommand = new AsyncRelayCommand(() => _selected is null ? Task.CompletedTask : _goTo(_selected.Change.KeyPath),
            () => _selected is not null, ex => _dialogs.ShowError(ex.Message));
        OpenBackupFolderCommand = new RelayCommand(OpenBackupFolder);
        RefreshCommand = new RelayCommand(Refresh);
        Refresh();
    }

    public ObservableCollection<ChangeRow> Changes { get; } = [];

    public ChangeRow? SelectedChange
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value)) CommandManager.InvalidateRequerySuggested();
        }
    }

    public ICommand UndoCommand { get; }
    public ICommand GoToCommand { get; }
    public ICommand OpenBackupFolderCommand { get; }
    public ICommand RefreshCommand { get; }

    public string Summary => Changes.Count == 0
        ? Strings.NoChangesHaveBeenMadeWith_4446
        : string.Format(CultureInfo.CurrentCulture, Strings.RecordedChangesBackupsAreKeptInFormat, Changes.Count, _backupFolder);

    public void Refresh()
    {
        var selectedId = _selected?.Change.Id;
        Changes.Clear();
        foreach (var change in _userData.GetChanges()) Changes.Add(new ChangeRow(change));
        SelectedChange = Changes.FirstOrDefault(c => c.Change.Id == selectedId);
        OnPropertyChanged(nameof(Summary));
    }

    private async Task UndoSelectedAsync()
    {
        if (_selected is not { CanUndo: true } row) return;
        if (!_accessMode.IsEditingEnabled)
        {
            _dialogs.ShowInfo(Strings.RegLensIsInReadOnlyMode_08ae, Strings.UndoChange);
            return;
        }
        if (!_dialogs.Confirm(
                string.Format(CultureInfo.CurrentCulture, Strings.UndoThisChangeTheStateBefore_63feFormat, row.Change.Description, row.Before),
                Strings.UndoChange, warning: row.Change.Risk is RiskLevel.High or RiskLevel.Critical)) return;

        _busy = true;
        try
        {
            var change = row.Change;
            var result = await Task.Run(() => _changes.Undo(change));
            Refresh();
            await _afterUndo(change);
            if (result.Notes.Count > 0) _dialogs.ShowInfo(Strings.TheChangeWasUndone + string.Join("\n\n", result.Notes), Strings.UndoChange);
        }
        catch (RegistryOperationException ex)
        {
            _logger.LogWarning("Undo refused or failed: {Kind}", ex.Kind);
            _dialogs.ShowError(ex.Message, Strings.UndoChange);
        }
        finally
        {
            _busy = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }

    private void OpenBackupFolder()
    {
        Directory.CreateDirectory(_backupFolder);
        ShellLauncher.OpenFolder(_backupFolder);
    }
}
