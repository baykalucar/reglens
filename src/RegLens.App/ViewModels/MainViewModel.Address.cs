using System.Collections.ObjectModel;
using Microsoft.Extensions.Logging;
using RegLens.Core.Registry;

namespace RegLens.App.ViewModels;

/// <summary>Address bar autocomplete: subkey suggestions for the text being typed.</summary>
public sealed partial class MainViewModel
{
    private CancellationTokenSource? _suggestionCts;
    private bool _addressSuggestionsOpen;

    public ObservableCollection<string> AddressSuggestions { get; } = [];

    public bool AddressSuggestionsOpen
    {
        get => _addressSuggestionsOpen;
        private set => Set(ref _addressSuggestionsOpen, value);
    }

    /// <summary>
    /// Refreshes suggestions for text typed by the user. Subkeys are listed on a background thread after a short
    /// pause in typing; results for older text are discarded.
    /// </summary>
    public async Task UpdateAddressSuggestionsAsync(string? text)
    {
        _suggestionCts?.Cancel();
        var cts = _suggestionCts = new CancellationTokenSource();
        var query = RegistryAddressCompletion.Analyze(text, ComputerLabel);
        if (query is null)
        {
            CloseAddressSuggestions();
            return;
        }

        try
        {
            await Task.Delay(120, cts.Token);
            IEnumerable<string> names;
            if (query.Parent is null) names = RegistryAddressCompletion.RootKeyNames;
            else names = await _browser.GetSubKeyNamesAsync(query.Parent, _view, cts.Token);
            var suggestions = RegistryAddressCompletion.Complete(query, names);
            if (cts.IsCancellationRequested) return;

            AddressSuggestions.Clear();
            foreach (var s in suggestions) AddressSuggestions.Add(s);
            // An exact single match adds nothing to what was typed.
            AddressSuggestionsOpen = suggestions.Count > 0 &&
                !(suggestions.Count == 1 && string.Equals(suggestions[0], text?.TrimStart(), StringComparison.OrdinalIgnoreCase));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // A key that cannot be listed simply has no suggestions.
            _logger.LogDebug("Address suggestions unavailable: {Error}", ex.Message);
            if (!cts.IsCancellationRequested) CloseAddressSuggestions();
        }
    }

    public void CloseAddressSuggestions()
    {
        _suggestionCts?.Cancel();
        AddressSuggestionsOpen = false;
        AddressSuggestions.Clear();
    }
}
