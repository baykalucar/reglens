using System.ComponentModel;
using RegLens.AI;
using RegLens.App.Infrastructure;
using RegLens.Core.Abstractions;
using RegLens.Core.Ai;

namespace RegLens.App.Services;

/// <summary>Everything the research and provider-settings dialogs need, configured from the current settings.</summary>
public sealed class AiResearchServices(
    SettingsStore settings,
    ICredentialStore credentials,
    ResearchRequestBuilder builder,
    KnowledgeEnrichmentService enrichment,
    IWindowsVersionProvider version)
{
    public static readonly IReadOnlyList<string> Providers = ["Anthropic", "OpenAICompatible"];

    public SettingsStore Settings { get; } = settings;
    public ICredentialStore Credentials { get; } = credentials;
    public ResearchRequestBuilder Builder { get; } = builder;
    public KnowledgeEnrichmentService Enrichment { get; } = enrichment;

    public AiSettings Current => Settings.Current.AI;

    /// <summary>Only the Windows family and build are sent; the edition is omitted.</summary>
    public string WindowsVersionForRequests => version.CurrentBuild is { } build
        ? (build >= 22000 ? "Windows 11" : "Windows 10") + $" (build {build})"
        : "Windows (build unknown)";

    public AiUsageLimits Limits => new(Current.MaxRequestsPerDay, Current.MonthlyTokenBudget);

    public static string ProviderDisplayName(string provider) => provider == "OpenAICompatible" ? "OpenAI-compatible" : "Anthropic";

    /// <summary>Whether an API key is stored for the provider; false when Credential Manager cannot be read.</summary>
    public bool HasStoredKey(string provider)
    {
        try
        {
            return !string.IsNullOrEmpty(Credentials.Read(WindowsCredentialStore.AiTarget(provider)));
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    /// <summary>Creates the configured provider. The key is read from Credential Manager only when a request is sent.</summary>
    public IAiProvider CreateProvider(AiSettings? settingsOverride = null, string? keyOverride = null)
    {
        var s = settingsOverride ?? Current;
        var provider = s.Provider;
        var options = new AiProviderOptions(
            string.IsNullOrWhiteSpace(s.Model) ? (provider == "Anthropic" ? AnthropicProvider.DefaultModel : string.Empty) : s.Model.Trim(),
            string.IsNullOrWhiteSpace(s.Endpoint) ? null : s.Endpoint.Trim(),
            TimeSpan.FromSeconds(Math.Clamp(s.TimeoutSeconds, 10, 600)),
            () =>
            {
                if (!string.IsNullOrEmpty(keyOverride)) return keyOverride;
                try
                {
                    return Credentials.Read(WindowsCredentialStore.AiTarget(provider));
                }
                catch (Win32Exception ex)
                {
                    throw new AiProviderException(AiFailureKind.NotConfigured, "The API key could not be read from Windows Credential Manager: " + ex.Message, ex);
                }
            });
        return provider == "OpenAICompatible" ? new OpenAICompatibleProvider(options) : new AnthropicProvider(options);
    }

    /// <summary>Why research cannot run with the current configuration, or null.</summary>
    public string? ConfigurationProblem()
    {
        var s = Current;
        if (!s.Enabled) return "AI research is turned off.";
        if (!Providers.Contains(s.Provider)) return $"The provider '{s.Provider}' is not supported.";
        if (s.Provider == "OpenAICompatible")
        {
            if (string.IsNullOrWhiteSpace(s.Model)) return "No model is configured.";
            if (!OpenAICompatibleProvider.IsAllowedEndpoint(s.Endpoint, out var uri)) return "The endpoint must be an HTTPS address (HTTP is allowed only for this computer).";
            if (!uri!.IsLoopback && !HasStoredKey(s.Provider)) return "No API key is stored.";
            return null;
        }
        return HasStoredKey(s.Provider) ? null : "No API key is stored.";
    }
}
