using RegLens.App.Resources;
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
            ? problem + Strings.OpenAIProviderSettingsToConfigure_d528
            : ai.Enrichment.CheckLimits(ai.Limits) is { } limit
                ? limit
                : existing is not null
                    ? string.Format(CultureInfo.CurrentCulture, Strings.AIKnowledgeFromIsAlreadyStored_b15bFormat, existing.UpdatedUtc.ToLocalTime())
                    : Strings.NothingHasBeenSentReviewThe_5c1d;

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
            var endpoint = string.IsNullOrWhiteSpace(s.Endpoint) ? Strings.StandardEndpoint : s.Endpoint;
            return $"{AiResearchServices.ProviderDisplayName(s.Provider)} · {model} · {endpoint}";
        }
    }

    public string UsageText
    {
        get
        {
            var usage = _ai.Enrichment.GetUsage();
            var limits = _ai.Limits;
            return string.Format(CultureInfo.CurrentCulture, Strings.TodayOfRequestsThisMonthTokensFormat, usage.RequestsToday, limits.MaxRequestsPerDay, usage.TokensThisMonth)
                   + (limits.MonthlyTokenBudget is { } b ? string.Format(CultureInfo.CurrentCulture, Strings.OfFormat, b) : Strings.NoMonthlyBudget);
        }
    }

    /// <summary>The exact request text. Fixed instructions are sent with it and shown separately.</summary>
    public string PreviewText => _plan.PreviewText;

    public string Instructions => ResearchRequestBuilder.SystemInstructions;

    public string RedactionText => _plan.Redactions.Count == 0
        ? Strings.NoPersonalIdentifiersWereFoundIn_9f27
        : Strings.RemovedBeforeSending + string.Join(", ", _plan.Redactions) + ".";

    public string StorageText => _plan.CanStore
        ? _plan.TargetIsPattern ? Strings.TheAnswerWillBeSavedFor_3877 + _plan.TargetPath + "." : Strings.TheAnswerWillBeSavedTo_e29c
        : Strings.TheAnswerWillBeShownBut_c9d7;

    public bool CanIncludeValue => _ai.Current.AllowCurrentValueSubmission && _currentValue is not null && !_isRunning && !_isFinished;

    public string IncludeValueHint => _currentValue is null
        ? Strings.OnlyMetadataIsSentTheCurrent_c7b8
        : _ai.Current.AllowCurrentValueSubmission
            ? Strings.SendingTheCurrentDataCanHelp_7f45
            : Strings.SendingCurrentDataIsTurnedOff_b622;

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
        Status = Strings.ResearchingTheRequestHasBeenSent_ee04 + AiResearchServices.ProviderDisplayName(_ai.Current.Provider) + ".";
        try
        {
            var outcome = await _ai.Enrichment.ResearchAsync(_plan, _ai.CreateProvider(), _ai.Limits, _cts.Token);
            Stored = outcome.Stored;
            Result = Describe(outcome);
            Status = !outcome.Recognized
                ? Strings.TheModelDoesNotKnowThis_559d
                : outcome.Stored ? Strings.DoneTheAnswerWasValidatedAnd_2a61 : Strings.DoneTheAnswerWasValidatedBut_617f;
        }
        catch (OperationCanceledException)
        {
            Status = Strings.CancelledAnyAnswerThatArrivesLater_8daf;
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
            text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.RiskLineFormat, DisplayNames.Risk(r.RiskLevel)) + Strings.VerificationAIInferred);
        }
        if (outcome.Uncertainty is not null) text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.UncertaintyLineFormat, outcome.Uncertainty));
        foreach (var note in outcome.Notes) text.AppendLine(note);
        text.Append(string.Format(CultureInfo.CurrentCulture, Strings.InputAndOutputTokensFormat, outcome.Provider, outcome.InputTokens, outcome.OutputTokens));
        return text.ToString().Trim();
    }
}
