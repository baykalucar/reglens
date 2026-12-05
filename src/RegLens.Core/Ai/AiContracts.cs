using System.Text.Json;

namespace RegLens.Core.Ai;

/// <summary>A provider-independent request for one structured JSON answer.</summary>
/// <param name="System">Operator instructions.</param>
/// <param name="User">The user message: the previewed, redacted research request.</param>
/// <param name="SchemaName">Name of the JSON schema (some providers require one).</param>
/// <param name="Schema">JSON schema the answer must conform to.</param>
/// <param name="MaxOutputTokens">Upper bound for generated tokens.</param>
public sealed record AiPrompt(string System, string User, string SchemaName, JsonElement Schema, int MaxOutputTokens);

/// <summary>The raw text answer of a provider with its token usage.</summary>
public sealed record AiCompletion(string Text, long InputTokens, long OutputTokens, string Model);

public enum AiFailureKind
{
    /// <summary>AI is disabled, or the provider, model or credential is not configured.</summary>
    NotConfigured,
    /// <summary>A local request or token limit would be exceeded.</summary>
    LimitReached,
    Authentication,
    RateLimited,
    /// <summary>The provider declined to answer.</summary>
    Refused,
    /// <summary>The answer was cut off by the output token limit.</summary>
    Truncated,
    InvalidRequest,
    Timeout,
    Network,
    ServerError,
    /// <summary>The answer did not conform to the schema or failed validation.</summary>
    InvalidResponse,
}

/// <summary>A failure that is safe to show to the user. Messages never contain credentials or registry data.</summary>
public sealed class AiProviderException(AiFailureKind kind, string message, Exception? inner = null) : Exception(message, inner)
{
    public AiFailureKind Kind { get; } = kind;
}

/// <summary>A language model service. Implementations only send what they are given; they never read the registry.</summary>
public interface IAiProvider
{
    /// <summary>Display name, for example "Anthropic (claude-opus-5-5)".</summary>
    string DisplayName { get; }

    Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken cancellationToken);
}

/// <summary>Protected storage for API credentials (Windows Credential Manager in the application).</summary>
public interface ICredentialStore
{
    string? Read(string target);
    void Write(string target, string secret);
    bool Delete(string target);
}
