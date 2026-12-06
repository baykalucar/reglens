using System.Globalization;
using RegLens.App.Resources;
using System.Windows;
using System.Windows.Input;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

/// <summary>
/// Editing commands. Every modification goes through <see cref="RegistryChangeService"/>: prepare (validate, read,
/// assess risk), preview, explicit approval, then apply (backup, write, verify, record).
/// </summary>
public sealed partial class MainViewModel
{
    private static string ReadOnlyMessage => Strings.RegLensIsInReadOnlyMode_38c7;

    private readonly RegistryChangeService _changes;
    private readonly AppPaths _paths;
    private readonly List<Guid> _sessionChanges = [];
    private bool _editingConfirmed;

    public ICommand ToggleEditingCommand { get; private set; } = null!;
    public ICommand ModifyValueCommand { get; private set; } = null!;
    public ICommand ModifyBinaryCommand { get; private set; } = null!;
    public ICommand NewKeyCommand { get; private set; } = null!;
    public ICommand NewValueCommand { get; private set; } = null!;
    public ICommand RenameKeyCommand { get; private set; } = null!;
    public ICommand RenameValueCommand { get; private set; } = null!;
    public ICommand DeleteKeyCommand { get; private set; } = null!;
    public ICommand DeleteValueCommand { get; private set; } = null!;
    public ICommand UndoLastCommand { get; private set; } = null!;
    public ICommand ShowHistoryCommand { get; private set; } = null!;
    public ICommand RestartAsAdminCommand { get; private set; } = null!;

    public bool IsEditingEnabled => _accessMode.IsEditingEnabled;

    public bool CanRestartAsAdmin => !Elevation.IsElevated;

    private bool CanEditKey => IsEditingEnabled && _selectedNode?.Path is not null && !IsBusy;

    private bool CanEditSubKey => CanEditKey && _selectedNode?.Path is { IsHiveRoot: false };

    private void InitializeEditing()
    {
        ToggleEditingCommand = new RelayCommand(ToggleEditing);
        ModifyValueCommand = new AsyncRelayCommand(() => ModifyValueAsync(asBinary: false), () => SelectedValue is not null, ReportError);
        ModifyBinaryCommand = new AsyncRelayCommand(() => ModifyValueAsync(asBinary: true), () => SelectedValue?.Data is not null, ReportError);
        NewKeyCommand = new AsyncRelayCommand(NewKeyAsync, () => CanEditKey, ReportError);
        NewValueCommand = new AsyncRelayCommand(p => NewValueAsync(ParseType(p)), _ => CanEditKey && ValueListMessage is null, ReportError);
        RenameKeyCommand = new AsyncRelayCommand(RenameKeyAsync, () => CanEditSubKey, ReportError);
        RenameValueCommand = new AsyncRelayCommand(RenameValueAsync, () => IsEditingEnabled && SelectedValue is { IsDefault: false, Data: not null }, ReportError);
        DeleteKeyCommand = new AsyncRelayCommand(DeleteKeyAsync, () => CanEditSubKey, ReportError);
        DeleteValueCommand = new AsyncRelayCommand(DeleteValueAsync, () => IsEditingEnabled && SelectedValue?.Data is not null, ReportError);
        UndoLastCommand = new AsyncRelayCommand(UndoLastAsync, () => IsEditingEnabled && _sessionChanges.Count > 0, ReportError);
        ShowHistoryCommand = new RelayCommand(ShowHistory);
        RestartAsAdminCommand = new RelayCommand(RestartAsAdmin, () => CanRestartAsAdmin);
    }

    private static uint ParseType(object? parameter) => parameter switch
    {
        RegValueType t => (uint)t,
        string s when Enum.TryParse<RegValueType>(s, out var t) => (uint)t,
        _ => (uint)RegValueType.String,
    };

    // ---------------------------------------------------------------- access mode

    private void ToggleEditing()
    {
        if (_accessMode.IsEditingEnabled)
        {
            _accessMode.IsEditingEnabled = false;
            StatusText = Strings.EditingDisabledRegLensIsReadOnly;
            return;
        }
        if (!_editingConfirmed && !_dialogs.Confirm(
                Strings.EnableRegistryEditingIncorrectRegistryChanges_1a42,
                Strings.EnableEditing2, warning: true)) return;
        _editingConfirmed = true;
        _accessMode.IsEditingEnabled = true;
        StatusText = Strings.EditingEnabledChangesArePreviewedBefore_c952;
    }

    // ---------------------------------------------------------------- values

    private async Task ModifyValueAsync(bool asBinary)
    {
        if (SelectedValue is not { } item || _selectedNode?.Path is not { } path) return;
        var knowledge = item.Knowledge ?? await Task.Run(() => _resolver.Resolve(item.Identity));
        var rawType = item.Data?.RawType ?? (uint)RegValueType.String;
        var editor = new EditValueViewModel(item.ValueName, rawType, item.Data, knowledge, isNew: false,
            isReadOnly: !IsEditingEnabled, asBinary: asBinary);
        if (!_dialogs.EditValue(editor) || editor.Result is not { } data) return;
        if (item.Data is not null && item.Data.DataEquals(data))
        {
            StatusText = Strings.TheDataWasNotChanged;
            return;
        }
        if (await ApplyChangeAsync(RegistryOperation.SetValue(path, data, _view), knowledge, editor.Warnings) is not null)
            await ReloadValuesAsync(path, data.Name);
    }

    private async Task NewValueAsync(uint rawType)
    {
        if (_selectedNode?.Path is not { } path) return;
        var existing = Values.Where(v => v.Data is not null).Select(v => v.ValueName).ToList();
        var name = RegistryValueEditing.UniqueName(Strings.NewValue, existing);
        var editor = new EditValueViewModel(name, rawType, null, null, isNew: true, isReadOnly: false, existingNames: existing);
        if (!_dialogs.EditValue(editor) || editor.Result is not { } data) return;
        var identity = RegistryEntryIdentity.ForValue(path, data.Name, data.RawType, _view);
        var knowledge = await Task.Run(() => _resolver.Resolve(identity));
        if (await ApplyChangeAsync(RegistryOperation.SetValue(path, data, _view), knowledge, ValueConstraintChecker.Check(knowledge, data)) is not null)
            await ReloadValuesAsync(path, data.Name);
    }

    private async Task RenameValueAsync()
    {
        if (SelectedValue is not { Data: not null } item || item.IsDefault || _selectedNode?.Path is not { } path) return;
        var newName = _dialogs.Prompt(Strings.RenameValue2, Strings.NewValueName, item.ValueName);
        if (newName is null || newName == item.ValueName) return;
        if (newName.Length == 0)
        {
            _dialogs.ShowError(Strings.AValueNameCannotBeEmpty_80ab, Strings.RenameValue2);
            return;
        }
        if (await ApplyChangeAsync(RegistryOperation.RenameValue(path, item.ValueName, newName, _view), item.Knowledge) is not null)
            await ReloadValuesAsync(path, newName);
    }

    private async Task DeleteValueAsync()
    {
        if (SelectedValue is not { Data: not null } item || _selectedNode?.Path is not { } path) return;
        if (await ApplyChangeAsync(RegistryOperation.DeleteValue(path, item.ValueName, _view), item.Knowledge) is not null)
            await ReloadValuesAsync(path, null);
    }

    // ---------------------------------------------------------------- keys

    private async Task NewKeyAsync()
    {
        if (_selectedNode is not { Path: { } parentPath } node) return;
        await node.EnsureLoadedAsync();
        var name = _dialogs.Prompt(Strings.NewKey, Strings.KeyName, RegistryValueEditing.UniqueName(Strings.NewKey, node.Children.Select(c => c.Name)));
        if (string.IsNullOrEmpty(name)) return;
        if (!TryValidateKeyName(name, Strings.NewKey)) return;
        var path = parentPath.Append(name);
        if (await ApplyChangeAsync(RegistryOperation.CreateKey(path, _view), _keyKnowledge) is null) return;
        await node.ReloadAsync();
        node.IsExpanded = true;
        await NavigateToAsync(path);
    }

    private async Task RenameKeyAsync()
    {
        if (_selectedNode is not { Path: { IsHiveRoot: false } path, Parent: { } parent }) return;
        var name = _dialogs.Prompt(Strings.RenameKey2, Strings.NewKeyName, path.Name);
        if (string.IsNullOrEmpty(name) || name == path.Name) return;
        if (!TryValidateKeyName(name, Strings.RenameKey2)) return;
        if (await ApplyChangeAsync(RegistryOperation.RenameKey(path, name, _view), _keyKnowledge) is null) return;
        await parent.ReloadAsync();
        await NavigateToAsync(path.WithLastSegment(name), addToHistory: false);
    }

    private async Task DeleteKeyAsync()
    {
        if (_selectedNode is not { Path: { IsHiveRoot: false } path, Parent: { } parent }) return;
        if (await ApplyChangeAsync(RegistryOperation.DeleteKey(path, _view), _keyKnowledge) is null) return;
        await parent.ReloadAsync();
        SelectNode(parent);
    }

    private bool TryValidateKeyName(string name, string title)
    {
        try
        {
            RegistryPath.ValidateSegment(name);
            return true;
        }
        catch (ArgumentException ex)
        {
            _dialogs.ShowError(ex.Message, title);
            return false;
        }
    }

    // ---------------------------------------------------------------- workflow

    /// <summary>Prepares the change, shows the preview and applies it only after explicit approval.</summary>
    private async Task<RegistryChange?> ApplyChangeAsync(RegistryOperation operation, KnowledgeResolutionResult? knowledge,
        IReadOnlyList<string>? knowledgeWarnings = null)
    {
        if (!_accessMode.IsEditingEnabled)
        {
            _dialogs.ShowInfo(ReadOnlyMessage, Strings.ReadOnlyMode);
            return null;
        }

        // Advisory risk from knowledge is used only when the knowledge is verified; AI-inferred ratings do not drive confirmation.
        var knowledgeRisk = knowledge?.Record is { } record && knowledge.EffectiveStatus == VerificationStatus.Verified ? record.RiskLevel : RiskLevel.Unknown;
        var preview = await Task.Run(() => _changes.Prepare(operation, knowledgeRisk));
        if (!_dialogs.ApproveChange(new ChangePreviewViewModel(preview, knowledgeWarnings ?? [])))
        {
            StatusText = Strings.ChangeCancelledNothingWasModified;
            return null;
        }

        try
        {
            var change = await Task.Run(() => _changes.Apply(preview));
            _sessionChanges.Add(change.Id);
            // Shown after the key is reloaded, which would otherwise replace it with the key summary.
            _pendingNotice = StatusText = string.Format(CultureInfo.CurrentCulture, Strings.AppliedAndVerifiedFormat, preview.Description);
            CommandManager.InvalidateRequerySuggested();
            return change;
        }
        catch (Exception ex)
        {
            var message = ex.Message;
            if (ex is RegistryOperationException { Kind: RegistryErrorKind.AccessDenied } && !Elevation.IsElevated)
                message += Strings.ThisKeyCanOnlyBeChanged_4bcd;
            if (ex is not RegistryOperationException) _logger.LogError(ex, "Applying a change failed");
            _dialogs.ShowError(message, Strings.ChangeNotApplied);
            StatusText = Strings.TheChangeWasNotApplied;
            return null;
        }
    }

    private async Task ReloadValuesAsync(RegistryPath path, string? selectValue)
    {
        if (_selectedNode is not { } node || node.Path != path)
        {
            _pendingNotice = null;
            return;
        }
        await LoadNodeAsync(node);
        if (selectValue is not null)
            SelectedValue = Values.FirstOrDefault(v => string.Equals(v.ValueName, selectValue, StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- history and undo

    private async Task UndoLastAsync()
    {
        for (var i = _sessionChanges.Count - 1; i >= 0; i--)
        {
            var change = _userData.GetChange(_sessionChanges[i]);
            if (change is not { Status: RegistryChangeStatus.Applied })
            {
                _sessionChanges.RemoveAt(i);
                continue;
            }
            if (!_dialogs.Confirm(string.Format(CultureInfo.CurrentCulture, Strings.UndoTheLastChangeTheState_3a4aFormat, change.Description, change.BeforeSummary),
                    "Undo")) return;
            try
            {
                var result = await Task.Run(() => _changes.Undo(change));
                _sessionChanges.RemoveAt(i);
                StatusText = string.Format(CultureInfo.CurrentCulture, Strings.UndoneStatusFormat, change.Description);
                if (result.Notes.Count > 0) _dialogs.ShowInfo(Strings.TheChangeWasUndone + string.Join("\n\n", result.Notes), Strings.Undo);
            }
            catch (RegistryOperationException ex)
            {
                _dialogs.ShowError(ex.Message, Strings.Undo);
            }
            await RefreshAfterUndoAsync(change);
            CommandManager.InvalidateRequerySuggested();
            return;
        }
        StatusText = Strings.ThereIsNothingToUndoIn_e4c0;
        CommandManager.InvalidateRequerySuggested();
    }

    private void ShowHistory()
    {
        _dialogs.ShowChangeHistory(new ChangeHistoryViewModel(_changes, _userData, _accessMode, _dialogs, _paths.Backups,
            RefreshAfterUndoAsync, NavigateToTextAsync, _logger));
    }

    /// <summary>Re-reads the tree around an entry changed by undo, then refreshes the current key.</summary>
    private async Task RefreshAfterUndoAsync(RegistryChange change)
    {
        if (change.View.Normalize() == _view.Normalize() && RegistryPath.TryParse(change.KeyPath, out var path, out _) && path is not null)
        {
            var node = FindLoadedNode(path.Parent ?? path);
            if (node is not null) await node.ReloadAsync();
        }
        await RefreshAsync();
    }

    private RegistryNodeViewModel? FindLoadedNode(RegistryPath path)
    {
        var node = _computer.FindChild(path.Hive.FullName());
        foreach (var segment in path.Segments)
        {
            if (node is null || !node.IsLoaded) return null;
            node = node.FindChild(segment);
        }
        return node is { IsLoaded: true } ? node : null;
    }

    // ---------------------------------------------------------------- elevation

    private void RestartAsAdmin()
    {
        if (!_dialogs.Confirm(Strings.RestartRegLensAsAdministratorANew_197b, Strings.RestartAsAdministrator)) return;
        SaveState();
        if (Elevation.RestartElevated(_selectedNode?.Path?.FullPath)) Application.Current.Shutdown();
        else StatusText = Strings.ElevationWasCancelled;
    }
}
