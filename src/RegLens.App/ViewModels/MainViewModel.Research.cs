using System.Windows.Input;
using RegLens.App.Infrastructure;
using RegLens.App.Services;

namespace RegLens.App.ViewModels;

/// <summary>AI research: only on explicit request, always previewed. Selecting entries or switching tabs never calls AI.</summary>
public sealed partial class MainViewModel
{
    private readonly AiResearchServices _ai;
    private ICommand? _researchCommand;
    private ICommand? _aiSettingsCommand;

    public ICommand ResearchCommand => _researchCommand ??= new AsyncRelayCommand(ResearchSelectedAsync, () => Inspector is { IsEmpty: false, Identity: not null }, ReportError);

    public ICommand AiSettingsCommand => _aiSettingsCommand ??= new RelayCommand(() => _dialogs.EditAiSettings(new AiSettingsViewModel(_ai)));

    private async Task ResearchSelectedAsync()
    {
        if (Inspector.Identity is not { } identity) return;
        if (!_ai.Current.Enabled)
        {
            if (!_dialogs.Confirm("AI research is turned off. RegLens works fully without it; research is only used when you ask for it.\n\nOpen AI Provider Settings?", "Research Entry")) return;
            if (!_dialogs.EditAiSettings(new AiSettingsViewModel(_ai)) || !_ai.Current.Enabled) return;
        }

        var selectedValue = _selectedValue is { } v && v.Identity == identity ? v : null;
        var knowledge = selectedValue is not null ? selectedValue.Knowledge : _keyKnowledge;
        var research = new ResearchViewModel(_ai, identity, knowledge, selectedValue?.Data);
        _dialogs.ShowResearch(research);

        if (research.Stored)
        {
            _resolver.Invalidate();
            if (_selectedNode is { } node) await ReloadKnowledgeAsync(node);
            StatusText = "AI research saved as AI Inferred knowledge.";
        }
    }
}
