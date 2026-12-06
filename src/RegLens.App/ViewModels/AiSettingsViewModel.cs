using RegLens.App.Resources;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows.Input;
using RegLens.AI;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.Core.Ai;

namespace RegLens.App.ViewModels;

public sealed record ProviderChoice(string Id, string Name);

/// <summary>AI provider configuration. API keys go to Windows Credential Manager, never to settings files.</summary>
public sealed class AiSettingsViewModel : ObservableObject
{
    private static readonly JsonElement TestSchema = JsonDocument.Parse(
        """{"type":"object","additionalProperties":false,"required":["ok"],"properties":{"ok":{"type":"boolean"}}}""").RootElement.Clone();

    private readonly AiResearchServices _ai;
    private bool _enabled;
    private string _provider;
    private string _endpoint;
    private string _model;
    private string _timeout;
    private string _maxOutputTokens;
    private string _maxRequests;
    private string _monthlyBudget;
    private bool _allowValue;
    private string _status = string.Empty;
    private string? _error;
    private bool _testing;

    public AiSettingsViewModel(AiResearchServices ai)
    {
        _ai = ai;
        var s = ai.Current;
        _enabled = s.Enabled;
        _provider = AiResearchServices.Providers.Contains(s.Provider) ? s.Provider : "Anthropic";
        _endpoint = s.Endpoint;
        _model = s.Model;
        _timeout = s.TimeoutSeconds.ToString(CultureInfo.CurrentCulture);
        _maxOutputTokens = s.MaxOutputTokens.ToString(CultureInfo.CurrentCulture);
        _maxRequests = s.MaxRequestsPerDay.ToString(CultureInfo.CurrentCulture);
        _monthlyBudget = s.MonthlyTokenBudget?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
        _allowValue = s.AllowCurrentValueSubmission;
        RemoveKeyCommand = new RelayCommand(RemoveKey, () => KeyStored);
        TestCommand = new AsyncRelayCommand(TestAsync, () => !_testing && Validate() is null);
        _error = Validate();
    }

    /// <summary>The key typed in the password box; set by the view, never bound or logged.</summary>
    public string NewKey { get; set; } = string.Empty;

    public ICommand RemoveKeyCommand { get; }
    public ICommand TestCommand { get; }

    public IReadOnlyList<ProviderChoice> Providers { get; } =
        AiResearchServices.Providers.Select(p => new ProviderChoice(p, AiResearchServices.ProviderDisplayName(p))).ToList();

    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }

    public string Provider
    {
        get => _provider;
        set
        {
            if (!Set(ref _provider, value)) return;
            if (value == "Anthropic" && Model.Length == 0) Model = AnthropicProvider.DefaultModel;
            OnPropertyChanged(nameof(KeyStatus));
            OnPropertyChanged(nameof(KeyStored));
            OnPropertyChanged(nameof(EndpointHint));
            Changed();
        }
    }

    public string EndpointHint => _provider == "Anthropic"
        ? Strings.LeaveEmptyForTheStandardAnthropic_73f5
        : Strings.ChatCompletionsAddressForExampleHttps_b51a;

    public string Endpoint { get => _endpoint; set { if (Set(ref _endpoint, value)) Changed(); } }
    public string Model { get => _model; set { if (Set(ref _model, value)) Changed(); } }
    public string TimeoutSeconds { get => _timeout; set { if (Set(ref _timeout, value)) Changed(); } }
    public string MaxOutputTokens { get => _maxOutputTokens; set { if (Set(ref _maxOutputTokens, value)) Changed(); } }
    public string MaxRequestsPerDay { get => _maxRequests; set { if (Set(ref _maxRequests, value)) Changed(); } }
    public string MonthlyTokenBudget { get => _monthlyBudget; set { if (Set(ref _monthlyBudget, value)) Changed(); } }
    public bool AllowCurrentValueSubmission { get => _allowValue; set => Set(ref _allowValue, value); }

    public bool KeyStored => _ai.HasStoredKey(_provider);

    public string KeyStatus => KeyStored
        ? Strings.AKeyIsStoredInWindows_5c3b
        : Strings.NoKeyIsStoredTheKey_d579;

    public string UsageText
    {
        get
        {
            var usage = _ai.Enrichment.GetUsage();
            return string.Format(CultureInfo.CurrentCulture, Strings.UsedTodayRequestsUsedThisMonth_a6efFormat, usage.RequestsToday, usage.TokensThisMonth);
        }
    }

    public string? Error { get => _error; private set => Set(ref _error, value); }

    public string Status { get => _status; private set => Set(ref _status, value); }

    public bool CanAccept => Error is null;

    private void Changed()
    {
        Error = Validate();
        OnPropertyChanged(nameof(CanAccept));
        CommandManager.InvalidateRequerySuggested();
    }

    private string? Validate()
    {
        if (_provider == "OpenAICompatible")
        {
            if (!OpenAICompatibleProvider.IsAllowedEndpoint(_endpoint, out _)) return Strings.EnterAnHTTPSEndpointAddressHTTP_114e;
            if (string.IsNullOrWhiteSpace(_model)) return Strings.EnterAModelName;
        }
        else if (_endpoint.Trim().Length > 0 && !(Uri.TryCreate(_endpoint.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps))
        {
            return Strings.TheEndpointMustBeAnHTTPS_cdd0;
        }
        if (!int.TryParse(_timeout, NumberStyles.Integer, CultureInfo.CurrentCulture, out var t) || t < 10 || t > 600) return Strings.TimeoutMustBeBetween10And_4186;
        if (!int.TryParse(_maxOutputTokens, NumberStyles.Integer, CultureInfo.CurrentCulture, out var m) || m < 1000 || m > 64000) return Strings.OutputTokenLimitMustBeBetween_e9c9;
        if (!int.TryParse(_maxRequests, NumberStyles.Integer, CultureInfo.CurrentCulture, out var r) || r < 0 || r > 10000) return Strings.RequestsPerDayMustBeBetween_7288;
        if (_monthlyBudget.Trim().Length > 0 && (!long.TryParse(_monthlyBudget, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture, out var b) || b <= 0))
            return Strings.MonthlyTokenBudgetMustBeA_e257;
        return null;
    }

    private AiSettings Draft() => new()
    {
        Enabled = _enabled,
        Provider = _provider,
        Endpoint = _endpoint.Trim(),
        Model = _model.Trim(),
        TimeoutSeconds = int.Parse(_timeout, CultureInfo.CurrentCulture),
        MaxOutputTokens = int.Parse(_maxOutputTokens, CultureInfo.CurrentCulture),
        MaxRequestsPerDay = int.Parse(_maxRequests, CultureInfo.CurrentCulture),
        MonthlyTokenBudget = _monthlyBudget.Trim().Length == 0 ? null : long.Parse(_monthlyBudget, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.CurrentCulture),
        AllowCurrentValueSubmission = _allowValue,
    };

    /// <summary>Stores the key (if one was typed) and saves the settings. Returns false with <see cref="Error"/> set on failure.</summary>
    public bool Save()
    {
        Error = Validate();
        if (Error is not null) return false;
        try
        {
            if (NewKey.Trim().Length > 0) _ai.Credentials.Write(WindowsCredentialStore.AiTarget(_provider), NewKey.Trim());
        }
        catch (Win32Exception ex)
        {
            Error = Strings.TheKeyCouldNotBeStored_d4dc + ex.Message;
            return false;
        }
        var draft = Draft();
        var current = _ai.Current;
        current.Enabled = draft.Enabled;
        current.Provider = draft.Provider;
        current.Endpoint = draft.Endpoint;
        current.Model = draft.Model;
        current.TimeoutSeconds = draft.TimeoutSeconds;
        current.MaxOutputTokens = draft.MaxOutputTokens;
        current.MaxRequestsPerDay = draft.MaxRequestsPerDay;
        current.MonthlyTokenBudget = draft.MonthlyTokenBudget;
        current.AllowCurrentValueSubmission = draft.AllowCurrentValueSubmission;
        _ai.Settings.Save();
        return true;
    }

    private void RemoveKey()
    {
        try
        {
            _ai.Credentials.Delete(WindowsCredentialStore.AiTarget(_provider));
            Status = Strings.TheStoredKeyWasRemovedFrom_4b0a;
        }
        catch (Win32Exception ex)
        {
            Status = Strings.TheKeyCouldNotBeRemoved + ex.Message;
        }
        OnPropertyChanged(nameof(KeyStatus));
        OnPropertyChanged(nameof(KeyStored));
    }

    /// <summary>Sends a minimal request that contains no registry data. It uses a small number of tokens.</summary>
    private async Task TestAsync()
    {
        _testing = true;
        Status = Strings.TestingTheConnection;
        try
        {
            var provider = _ai.CreateProvider(Draft(), NewKey.Trim().Length > 0 ? NewKey.Trim() : null);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(int.Parse(_timeout, CultureInfo.CurrentCulture), 10, 600)));
            var completion = await provider.CompleteAsync(new AiPrompt("Answer with JSON that follows the schema.", "Connection test. Set ok to true.", "connection_test", TestSchema, 1000), cts.Token);
            using var document = JsonDocument.Parse(completion.Text);
            Status = document.RootElement.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True
                ? string.Format(CultureInfo.CurrentCulture, Strings.ConnectionSucceededFormat, completion.Model)
                : Strings.TheProviderAnsweredButNotIn_08d6;
        }
        catch (AiProviderException ex)
        {
            Status = Strings.ConnectionFailed + ex.Message;
        }
        catch (JsonException)
        {
            Status = Strings.TheProviderAnsweredButNotWith_0f3d;
        }
        catch (OperationCanceledException)
        {
            Status = Strings.ConnectionFailedTheRequestTimedOut;
        }
        finally
        {
            _testing = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
