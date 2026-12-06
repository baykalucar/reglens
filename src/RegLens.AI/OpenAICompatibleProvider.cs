using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RegLens.Core.Ai;

namespace RegLens.AI;

/// <summary>
/// Chat Completions endpoints that follow the OpenAI wire format (OpenAI, Azure OpenAI deployments, local servers
/// such as llama.cpp or Ollama in compatible mode). Structured output is requested with a strict JSON schema; servers
/// that ignore it are still validated by <see cref="ResearchResponseParser"/>.
/// </summary>
public sealed class OpenAICompatibleProvider(AiProviderOptions options, HttpMessageHandler? handler = null) : IAiProvider
{
    public string DisplayName => "OpenAI-compatible (" + options.Model + ")";

    /// <summary>Endpoints must use HTTPS, except loopback addresses used by local models.</summary>
    public static bool IsAllowedEndpoint(string? endpoint, out Uri? uri)
    {
        uri = null;
        if (!Uri.TryCreate(endpoint?.Trim(), UriKind.Absolute, out var parsed)) return false;
        if (parsed.Scheme == Uri.UriSchemeHttps || (parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback))
        {
            uri = parsed;
            return true;
        }
        return false;
    }

    /// <summary>True for Azure OpenAI / Azure AI Foundry resource hosts, which authenticate with an api-key header.</summary>
    public static bool IsAzureHost(Uri uri) =>
        uri.Host.EndsWith(".openai.azure.com", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".cognitiveservices.azure.com", StringComparison.OrdinalIgnoreCase)
        || uri.Host.EndsWith(".services.ai.azure.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Completes a base address to the Chat Completions address: an Azure resource address without a path becomes
    /// <c>/openai/v1/chat/completions</c> (the Azure OpenAI v1 API, where the model is the deployment name); another
    /// address without a path, or one ending in <c>/v1</c>, gets <c>/v1/chat/completions</c> or <c>/chat/completions</c>.
    /// Any other path is used as entered.
    /// </summary>
    public static Uri ResolveChatCompletionsUri(Uri uri)
    {
        var path = uri.AbsolutePath.TrimEnd('/');
        string? completed = null;
        if (path.Length == 0) completed = IsAzureHost(uri) ? "/openai/v1/chat/completions" : "/v1/chat/completions";
        else if (path.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) completed = path + "/chat/completions";
        if (completed is null) return uri;
        return new UriBuilder(uri) { Path = completed }.Uri;
    }

    public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken cancellationToken)
    {
        if (!IsAllowedEndpoint(options.Endpoint, out var uri))
            throw new AiProviderException(AiFailureKind.NotConfigured, "The endpoint must be an HTTPS address (HTTP is allowed only for this computer).");
        uri = ResolveChatCompletionsUri(uri!);
        var key = options.ApiKey();
        if (string.IsNullOrWhiteSpace(key) && !uri!.IsLoopback)
            throw new AiProviderException(AiFailureKind.NotConfigured, "No API key is stored for this provider. Enter one in Tools > AI Provider Settings.");

        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = options.Timeout;

        // Models without structured outputs reject json_schema with a 400 that names response_format. The same
        // request is then repeated with JSON mode and the schema in the instructions, and finally without a format;
        // every answer is still validated by ResearchResponseParser.
        // Newer models reject max_tokens and ask for max_completion_tokens; that switch is made once, independently.
        var mode = OutputMode.JsonSchema;
        var completionTokens = false;
        while (true)
        {
            try
            {
                var completion = await SendAsync(http, uri!, key, BuildBody(prompt, mode, completionTokens), cancellationToken).ConfigureAwait(false);
                return mode == OutputMode.None ? completion with { Text = StripCodeFence(completion.Text) } : completion;
            }
            catch (AiProviderException ex) when (ex.Kind == AiFailureKind.InvalidRequest && !completionTokens && Names(ex, "max_tokens"))
            {
                completionTokens = true;
            }
            catch (AiProviderException ex) when (ex.Kind == AiFailureKind.InvalidRequest && mode < OutputMode.None && Names(ex, "response_format"))
            {
                mode++;
            }
        }

        static bool Names(AiProviderException ex, string parameter) => ex.Message.Contains(parameter, StringComparison.OrdinalIgnoreCase);
    }

    private enum OutputMode { JsonSchema, JsonObject, None }

    private JsonObject BuildBody(AiPrompt prompt, OutputMode mode, bool completionTokens)
    {
        var system = mode == OutputMode.JsonSchema
            ? prompt.System
            : prompt.System + "\n\nReply with only the JSON object, without code fences or other text. It must match this JSON schema exactly:\n" + prompt.Schema.GetRawText();
        var body = new JsonObject
        {
            ["model"] = options.Model,
            [completionTokens ? "max_completion_tokens" : "max_tokens"] = prompt.MaxOutputTokens,
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = system },
                new JsonObject { ["role"] = "user", ["content"] = prompt.User },
            },
        };
        if (mode == OutputMode.JsonSchema)
        {
            body["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = prompt.SchemaName,
                    ["strict"] = true,
                    ["schema"] = JsonNode.Parse(prompt.Schema.GetRawText()),
                },
            };
        }
        else if (mode == OutputMode.JsonObject)
        {
            body["response_format"] = new JsonObject { ["type"] = "json_object" };
        }
        return body;
    }

    /// <summary>Removes a surrounding Markdown code fence that models sometimes add when no format is enforced.</summary>
    internal static string StripCodeFence(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal) || !trimmed.EndsWith("```", StringComparison.Ordinal) || trimmed.Length < 6) return text;
        var firstLine = trimmed.IndexOf('\n');
        if (firstLine < 0) return text;
        return trimmed[(firstLine + 1)..^3].Trim();
    }

    private async Task<AiCompletion> SendAsync(HttpClient http, Uri uri, string? key, JsonObject body, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, uri) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        if (!string.IsNullOrWhiteSpace(key))
        {
            // Azure OpenAI uses an api-key header; other services use a bearer token.
            if (IsAzureHost(uri)) request.Headers.Add("api-key", key);
            else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        HttpResponseMessage response;
        string text;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (TaskCanceledException ex)
        {
            throw new AiProviderException(AiFailureKind.Timeout, "The request timed out.", ex);
        }
        catch (HttpRequestException ex)
        {
            throw new AiProviderException(AiFailureKind.Network, "The provider could not be reached: " + ex.Message, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var detail = ErrorMessage(text);
                throw response.StatusCode switch
                {
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new AiProviderException(AiFailureKind.Authentication, "The API key was rejected." + detail),
                    HttpStatusCode.TooManyRequests => new AiProviderException(AiFailureKind.RateLimited, "The provider's rate or spending limit was reached. Try again later." + detail),
                    HttpStatusCode.NotFound => new AiProviderException(AiFailureKind.InvalidRequest, $"The model '{options.Model}' or endpoint was not found." + detail),
                    >= HttpStatusCode.InternalServerError => new AiProviderException(AiFailureKind.ServerError, "The provider reported a server error." + detail),
                    _ => new AiProviderException(AiFailureKind.InvalidRequest, $"The provider rejected the request ({(int)response.StatusCode})." + detail),
                };
            }
            return ParseCompletion(text, options.Model);
        }
    }

    internal static AiCompletion ParseCompletion(string text, string requestedModel)
    {
        try
        {
            using var document = JsonDocument.Parse(text);
            var root = document.RootElement;
            var choice = root.GetProperty("choices")[0];
            var message = choice.GetProperty("message");
            var finish = choice.TryGetProperty("finish_reason", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString() : null;
            if (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String)
                throw new AiProviderException(AiFailureKind.Refused, "The provider declined to answer this request.");
            if (finish == "content_filter") throw new AiProviderException(AiFailureKind.Refused, "The provider's content filter blocked the answer.");
            if (finish == "length") throw new AiProviderException(AiFailureKind.Truncated, "The answer exceeded the output token limit. Increase it in Tools > AI Provider Settings.");
            var content = message.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString()! : string.Empty;
            long input = 0, output = 0;
            if (root.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
            {
                if (usage.TryGetProperty("prompt_tokens", out var p) && p.TryGetInt64(out var pi)) input = pi;
                if (usage.TryGetProperty("completion_tokens", out var o) && o.TryGetInt64(out var oi)) output = oi;
            }
            var model = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString()! : requestedModel;
            return new AiCompletion(content, input, output, model);
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new AiProviderException(AiFailureKind.InvalidResponse,
                string.IsNullOrWhiteSpace(text)
                    ? "The provider returned an empty response. Check that the endpoint is the Chat Completions address (for example …/v1/chat/completions)."
                    : "The provider's response is not a Chat Completions answer. Check that the endpoint is the Chat Completions address (for example …/v1/chat/completions).", ex);
        }
    }

    private static string ErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("error", out var error))
            {
                var message = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("message", out var m) ? m.GetString()
                    : error.ValueKind == JsonValueKind.String ? error.GetString() : null;
                if (!string.IsNullOrWhiteSpace(message)) return " " + (message.Length > 300 ? message[..300] + "…" : message);
            }
        }
        catch (JsonException)
        {
        }
        return string.Empty;
    }
}
