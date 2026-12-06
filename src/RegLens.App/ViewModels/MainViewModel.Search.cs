using System.Globalization;
using RegLens.App.Resources;
using System.Windows.Input;
using RegLens.App.Infrastructure;
using RegLens.App.Views;
using RegLens.Core.Registry;
using RegLens.Knowledge;
using RegLens.Registry;

namespace RegLens.App.ViewModels;

/// <summary>Find (registry search) and Knowledge Search windows.</summary>
public sealed partial class MainViewModel
{
    private readonly RegistrySearchService _search;
    private ICommand? _findCommand;
    private ICommand? _searchKnowledgeCommand;

    /// <summary>Raised when a tool window navigated the main window, which should come to the front.</summary>
    public event EventHandler? ActivateRequested;

    public ICommand FindCommand => _findCommand ??= new RelayCommand(() => _dialogs.ShowToolWindow(() =>
        new FindWindow(new FindViewModel(_search, () => _selectedNode?.Path, () => _view, GoToFromToolAsync))));

    private ICommand? _reportUndescribedCommand;

    /// <summary>Lists entries under the selected key that no knowledge describes; researching them is a separate, approved step.</summary>
    public ICommand ReportUndescribedCommand => _reportUndescribedCommand ??= new RelayCommand(() => _dialogs.ShowToolWindow(() =>
        new UndescribedReportWindow(new UndescribedReportViewModel(new UndescribedEntryScanner(_reader, _resolver), _ai, _dialogs,
            () => _selectedNode?.Path, () => _view, GoToFromToolAsync, ReloadAfterKnowledgeChangeAsync))));

    public ICommand SearchKnowledgeCommand => _searchKnowledgeCommand ??= new RelayCommand(() => _dialogs.ShowToolWindow(() =>
        new KnowledgeSearchWindow(new KnowledgeSearchViewModel(_knowledge, GoToKnowledgeEntryAsync))));

    private async Task GoToFromToolAsync(RegistryPath path, string? valueName)
    {
        await NavigateToAsync(path, valueName: valueName);
        ActivateRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task GoToKnowledgeEntryAsync(string path, string? valueName)
    {
        if (!RegistryPath.TryParse(path, out var parsed, out _) || parsed is null)
        {
            _dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.TheKnowledgeEntryRefersToA_5b04Format, path), Strings.SearchKnowledge);
            return;
        }
        await GoToFromToolAsync(parsed, valueName);
    }
}
