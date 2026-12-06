using System.Globalization;
using RegLens.AI.Resources;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta;
using Anthropic.Models.Beta.Messages;
using RegLens.Core.Ai;

namespace RegLens.AI;

/// <summary>Connection settings for a provider. The API key is read from protected storage just before a request.</summary>
public sealed record AiProviderOptions(string Model, string? Endpoint, TimeSpan Timeout, Func<string?> ApiKey);

/// <summary>
/// Anthropic Messages API through the official SDK, with structured JSON output. Server-side refusal fallbacks are
/// enabled so that a request declined by a safety classifier is answered by a fallback model in the same call.
/// </summary>
public sealed class AnthropicProvider(AiProviderOptions options) : IAiProvider
{
    public const string DefaultModel = "claude-opus-5-5";

    public string DisplayName => "Anthropic (" + options.Model + ")";

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken cancellationToken)
    {
        var key = options.ApiKey();
        if (string.IsNullOrWhiteSpace(key)) throw new AiProviderException(AiFailureKind.NotConfigured, Strings.NoAPIKeyIsStoredFor_4a6c);

        var client = string.IsNullOrWhiteSpace(options.Endpoint)
            ? new AnthropicClient { ApiKey = key, Timeout = options.Timeout, MaxRetries = 2 }
            : new AnthropicClient { ApiKey = key, Timeout = options.Timeout, MaxRetries = 2, BaseUrl = options.Endpoint.Trim() };

        var schema = prompt.Schema.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        var parameters = new MessageCreateParams
        {
            Model = options.Model,
            MaxTokens = prompt.MaxOutputTokens,
            System = prompt.System,
            Messages = [new BetaUserMessageParam { Content = prompt.User }],
            OutputConfig = new BetaOutputConfig { Format = new BetaJsonOutputFormat { Schema = schema } },
            Betas = [AnthropicBeta.ServerSideFallback2026_07_01],
            Fallbacks = new Default(),
        };

        BetaMessage response;
        try
        {
            response = await client.Beta.Messages.Create(parameters, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new AiProviderException(AiFailureKind.Timeout, Strings.TheRequestTimedOut, ex);
        }
        catch (AnthropicUnauthorizedException ex)
        {
            throw new AiProviderException(AiFailureKind.Authentication, Strings.TheAPIKeyWasRejected, ex);
        }
        catch (AnthropicNotFoundException ex)
        {
            throw new AiProviderException(AiFailureKind.InvalidRequest, string.Format(CultureInfo.CurrentCulture, Strings.TheModelOrEndpointWasNot_acceFormat, options.Model), ex);
        }
        catch (AnthropicRateLimitException ex)
        {
            throw new AiProviderException(AiFailureKind.RateLimited, Strings.TheProviderSRateOrSpending_0723, ex);
        }
        catch (AnthropicBadRequestException ex)
        {
            throw new AiProviderException(AiFailureKind.InvalidRequest, Strings.TheProviderRejectedTheRequest + ex.Message, ex);
        }
        catch (Anthropic5xxException ex)
        {
            throw new AiProviderException(AiFailureKind.ServerError, Strings.TheProviderReportedAServerError_accb, ex);
        }
        catch (AnthropicIOException ex)
        {
            throw new AiProviderException(AiFailureKind.Network, Strings.TheProviderCouldNotBeReached + ex.Message, ex);
        }
        catch (AnthropicServiceException ex)
        {
            throw new AiProviderException(AiFailureKind.ServerError, Strings.TheProviderReturnedAnError + ex.Message, ex);
        }

        var stop = response.StopReason?.Raw();
        if (stop == "refusal") throw new AiProviderException(AiFailureKind.Refused, Strings.TheProviderDeclinedToAnswerThis_b9b9);
        if (stop == "max_tokens") throw new AiProviderException(AiFailureKind.Truncated, Strings.TheAnswerExceededTheOutputToken_3d7f);

        var text = new StringBuilder();
        foreach (var block in response.Content)
        {
            if (block.TryPickText(out var t)) text.Append(t.Text);
        }
        return new AiCompletion(text.ToString(), response.Usage.InputTokens, response.Usage.OutputTokens, response.Model.Raw());
    }
}
