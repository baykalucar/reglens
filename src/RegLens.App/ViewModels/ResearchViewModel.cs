using System.Globalization;
using System.Text;
using System.Windows.Input;
using RegLens.AI;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Ai;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.App.ViewModels;

/// <summary>
/// "Research this entry": shows exactly what would be sent, sends it only on explicit request, and reports the
/// validated result. The registry is never modified.
/// </summary>
public sealed class ResearchViewModel : ObservableObject
{
    private readonly AiResearchServices _ai;
    private readonly RegistryEntryIdentity _identity;
    private readonly KnowledgeRecord? _local;
    private readonly KnowledgeRecord? _parent;
    private readonly RegistryValueData? _currentValue;
    private ResearchPlan _plan;
    private bool _includeValue;
    private bool _isRunning;
    private bool _isFinished;
    private string _status;
    private string _result = string.Empty;
    private CancellationTokenSource? _cts;

    public ResearchViewModel(AiResearchServices ai, RegistryEntryIdentity identity, KnowledgeResolutionResult? knowledge, RegistryValueData? currentValue)
    {
        _ai = ai;
        _identity = identity;
        _local = knowledge?.Primary?.Record is { Origin: not KnowledgeOrigin.AI } r ? r : null;
        _parent = knowledge?.Inherited?.Record is { Origin: not KnowledgeOrigin.AI } p ? p : null;
        _currentValue = currentValue;
        _plan = BuildPlan();

        var existing = ai.Enrichment.GetStored(_plan);
        _status = ai.ConfigurationProblem() is { } problem
            ? problem + " Open AI Provider Settings to configure research."
            : ai.Enrichment.CheckLimits(ai.Limits) is { } limit
                ? limit
                : existing is not null
                    ? string.Create(CultureInfo.CurrentCulture, $"AI knowledge from {existing.UpdatedUtc.ToLocalTime():d} is already stored for this entry. Sending again replaces it; verified knowledge is never replaced.")
                    : "Nothing has been sent. Review the request, then choose Send.";

        SendCommand = new AsyncRelayCommand(SendAsync, () => CanSend);
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => _isRunning);
    }

    public ICommand SendCommand { get; }
    public ICommand CancelCommand { get; }

    public string EntryText => _identity.Kind == KnowledgeEntryKind.Key
        ? _identity.KeyPath.FullPath
        : $"{_identity.KeyPath.FullPath} : {RegistryValueFormatter.DisplayName(_identity.ValueName ?? string.Empty)}";

    public string ProviderText
    {
        get
        {
            var s = _ai.Current;
            var model = string.IsNullOrWhiteSpace(s.Model) ? AnthropicProvider.DefaultModel : s.Model;
            var endpoint = string.IsNullOrWhiteSpace(s.Endpoint) ? "standard endpoint" : s.Endpoint;
            return $"{AiResearchServices.ProviderDisplayName(s.Provider)} · {model} · {endpoint}";
        }
    }

    public string UsageText
    {
        get
        {
            var usage = _ai.Enrichment.GetUsage();
            var limits = _ai.Limits;
            return string.Create(CultureInfo.CurrentCulture, $"Today: {usage.RequestsToday} of {limits.MaxRequestsPerDay} requests. This month: {usage.TokensThisMonth:N0} tokens")
                   + (limits.MonthlyTokenBudget is { } b ? string.Create(CultureInfo.CurrentCulture, $" of {b:N0}.") : " (no monthly budget).");
        }
    }

    /// <summary>The exact request text. Fixed instructions are sent with it and shown separately.</summary>
    public string PreviewText => _plan.PreviewText;

    public string Instructions => ResearchRequestBuilder.SystemInstructions;

    public string RedactionText => _plan.Redactions.Count == 0
        ? "No personal identifiers were found in the request."
        : "Removed before sending: " + string.Join(", ", _plan.Redactions) + ".";

    public string StorageText => _plan.CanStore
        ? _plan.TargetIsPattern ? "The answer will be saved for the pattern " + _plan.TargetPath + "." : "The answer will be saved to the local knowledge base as AI Inferred."
        : "The answer will be shown but not saved, because the entry name contains identifying information.";

    public bool CanIncludeValue => _ai.Current.AllowCurrentValueSubmission && _currentValue is not null && !_isRunning && !_isFinished;

    public string IncludeValueHint => _currentValue is null
        ? "Only metadata is sent; the current data is never included for keys."
        : _ai.Current.AllowCurrentValueSubmission
            ? "Sending the current data can help explain it, but it may contain personal or confidential information."
            : "Sending current data is turned off in AI Provider Settings.";

    public bool IncludeValue
    {
        get => _includeValue;
        set
        {
            if (!Set(ref _includeValue, value && CanIncludeValue)) return;
            _plan = BuildPlan();
            OnPropertyChanged(nameof(PreviewText));
            OnPropertyChanged(nameof(RedactionText));
        }
    }

    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!Set(ref _isRunning, value)) return;
            OnPropertyChanged(nameof(CanIncludeValue));
            CommandManager.InvalidateRequerySuggested();
        }
    }

    public bool IsFinished { get => _isFinished; private set => Set(ref _isFinished, value); }

    public bool CanSend => !_isRunning && !_isFinished && _ai.ConfigurationProblem() is null && _ai.Enrichment.CheckLimits(_ai.Limits) is null;

    public string Status { get => _status; private set => Set(ref _status, value); }

    public string Result { get => _result; private set => Set(ref _result, value); }

    /// <summary>True when knowledge was saved; the caller refreshes the Inspector.</summary>
    public bool Stored { get; private set; }

    private ResearchPlan BuildPlan() => _ai.Builder.Build(new ResearchContext
    {
        Identity = _identity,
        WindowsVersion = _ai.WindowsVersionForRequests,
        LocalKnowledge = _local,
        ParentKnowledge = _parent,
        CurrentValue = _currentValue,
        IncludeCurrentValue = _includeValue,
    }, Math.Clamp(_ai.Current.MaxOutputTokens, 1000, 64000));

    private async Task SendAsync()
    {
        _cts = new CancellationTokenSource();
        IsRunning = true;
        Status = "Researching… The request has been sent to " + AiResearchServices.ProviderDisplayName(_ai.Current.Provider) + ".";
        try
        {
            var outcome = await _ai.Enrichment.ResearchAsync(_plan, _ai.CreateProvider(), _ai.Limits, _cts.Token);
            Stored = outcome.Stored;
            Result = Describe(outcome);
            Status = !outcome.Recognized
                ? "The model does not know this entry. Nothing was saved; the entry stays unknown."
                : outcome.Stored ? "Done. The answer was validated and saved as AI Inferred knowledge." : "Done. The answer was validated but not saved.";
        }
        catch (OperationCanceledException)
        {
            Status = "Cancelled. Any answer that arrives later is discarded.";
        }
        catch (AiProviderException ex)
        {
            Status = ex.Message;
        }
        finally
        {
            _cts.Dispose();
            _cts = null;
            IsRunning = false;
            IsFinished = true;
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(CanIncludeValue));
        }
    }

    private static string Describe(ResearchOutcome outcome)
    {
        var text = new StringBuilder();
        if (outcome.Record is { } r)
        {
            if (r.Title is not null) text.AppendLine(r.Title);
            text.AppendLine(r.PlainLanguageDescription ?? r.ShortDescription ?? r.TechnicalDescription);
            if (r is RegistryValueKnowledge { SupportedValues.Count: > 0 } v)
            {
                text.AppendLine();
                foreach (var s in v.SupportedValues) text.AppendLine($"  {s.Value} = {s.Meaning}");
            }
            text.AppendLine();
            text.AppendLine("Risk: " + r.RiskLevel + " · Verification: AI Inferred");
        }
        if (outcome.Uncertainty is not null) text.AppendLine("Uncertainty: " + outcome.Uncertainty);
        foreach (var note in outcome.Notes) text.AppendLine(note);
        text.Append(string.Create(CultureInfo.CurrentCulture, $"{outcome.Provider}: {outcome.InputTokens:N0} input and {outcome.OutputTokens:N0} output tokens."));
        return text.ToString().Trim();
    }
}
