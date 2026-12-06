using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using RegLens.AI;
using RegLens.Core.Ai;
using RegLens.Core.Knowledge;
using RegLens.Core.Localization;
using RegLens.Core.Privacy;
using RegLens.Core.Registry;
using RegLens.Knowledge;

namespace RegLens.Tests.AI;

public class ResearchTests
{
    private const string Advanced = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private static readonly SensitiveDataRedactor Redactor = new("jdoe-test", "WKS-TEST-01");

    private static ResearchPlan Plan(RegistryEntryIdentity identity, KnowledgeRecord? local = null, RegistryValueData? value = null, bool include = false) =>
        new ResearchRequestBuilder(Redactor).Build(new ResearchContext
        {
            Identity = identity,
            WindowsVersion = "Windows 11 (build 26100)",
            LocalKnowledge = local,
            CurrentValue = value,
            IncludeCurrentValue = include,
        }, 4000);

    private static RegistryEntryIdentity HideFileExt => RegistryEntryIdentity.ForValue(RegistryPath.Parse(Advanced), "HideFileExt", (uint)RegValueType.DWord);

    private static string Answer(Action<JsonObject>? change = null)
    {
        var answer = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["recognized"] = true,
            ["title"] = "Hide extensions for known file types",
            ["shortDescription"] = "Controls whether File Explorer hides known file extensions.",
            ["plainLanguageDescription"] = null,
            ["technicalDescription"] = null,
            ["purpose"] = null,
            ["category"] = "File Explorer",
            ["scope"] = "CurrentUser",
            ["affectedComponents"] = new JsonArray("File Explorer"),
            ["interpretation"] = "Boolean",
            ["supportedValues"] = new JsonArray(new JsonObject { ["value"] = "0", ["meaning"] = "Show extensions" }, new JsonObject { ["value"] = "1", ["meaning"] = "Hide extensions" }),
            ["defaultValue"] = null,
            ["absentBehavior"] = null,
            ["modificationImpact"] = null,
            ["deletionImpact"] = null,
            ["securityImplications"] = null,
            ["restartRequirement"] = null,
            ["riskLevel"] = "Low",
            ["examples"] = new JsonArray(),
            ["sources"] = new JsonArray(
                new JsonObject { ["title"] = "Invented page", ["publisher"] = "Somebody", ["url"] = "https://example.invalid/made-up" },
                new JsonObject { ["title"] = "Provided page", ["publisher"] = null, ["url"] = "https://learn.microsoft.com/provided" }),
            ["uncertainty"] = null,
        };
        change?.Invoke(answer);
        return answer.ToJsonString();
    }

    [Fact]
    public void Request_contains_only_metadata_unless_the_value_is_approved()
    {
        var value = RegistryValueData.FromDWord("HideFileExt", 1);
        var plan = Plan(HideFileExt, value: value);
        Assert.Contains(Advanced, plan.PreviewText);
        Assert.Contains("Value name: HideFileExt", plan.PreviewText);
        Assert.Contains("Value type: REG_DWORD", plan.PreviewText);
        Assert.Contains("Windows 11 (build 26100)", plan.PreviewText);
        Assert.DoesNotContain("registry-data", plan.PreviewText);
        Assert.False(plan.IncludesCurrentValue);
        Assert.Equal(plan.PreviewText, plan.Prompt.User);

        var approved = Plan(HideFileExt, value: value, include: true);
        Assert.True(approved.IncludesCurrentValue);
        Assert.Contains("0x00000001 (1)", approved.PreviewText);
        Assert.Equal(plan.RecordId, approved.RecordId);
    }

    [Fact]
    public void Identifying_path_segments_are_redacted_and_stored_as_a_pattern()
    {
        var path = RegistryPath.Parse(@"HKEY_USERS\S-1-5-21-1111111111-2222222222-3333333333-1001\Software\jdoe-test");
        var plan = Plan(RegistryEntryIdentity.ForKey(path));
        Assert.DoesNotContain("1111111111", plan.PreviewText);
        Assert.DoesNotContain("jdoe-test", plan.PreviewText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Security identifier", plan.Redactions);
        Assert.True(plan.CanStore);
        Assert.True(plan.TargetIsPattern);
        Assert.Equal(@"HKEY_USERS\{SID}\Software\{Segment1}", plan.TargetPath);
        Assert.DoesNotContain("1111111111", plan.RecordId);

        var named = Plan(RegistryEntryIdentity.ForValue(RegistryPath.Parse(Advanced), "Path for jdoe-test", 1));
        Assert.False(named.CanStore);
    }

    [Fact]
    public void Local_documentation_is_sent_as_reference_material_but_AI_knowledge_is_not()
    {
        var local = Records.Value("local.hide", Advanced, "HideFileExt");
        local.Sources[0].Url = "https://learn.microsoft.com/provided";
        var plan = Plan(HideFileExt, local);
        Assert.Contains("<documentation>", plan.PreviewText);
        Assert.Contains("https://learn.microsoft.com/provided", plan.KnownSourceUrls);

        var ai = Records.Value("ai.x", Advanced, "HideFileExt", VerificationStatus.AIInferred, origin: KnowledgeOrigin.AI);
        Assert.DoesNotContain("<documentation>", Plan(HideFileExt, ai).PreviewText);
    }

    [Fact]
    public void Prompt_stays_English_when_the_user_interface_is_Turkish()
    {
        var local = Records.Value("local.hide", Advanced, "HideFileExt");
        var empty = new RegistryValueData("HideFileExt", (uint)RegValueType.Binary, []);
        var english = NeutralLanguage.Use(() => local.Verification.Status.DisplayName());
        var previous = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
            var turkish = local.Verification.Status.DisplayName();
            Assert.NotEqual(english, turkish); // the Turkish satellite resources are in use

            var prompt = Plan(HideFileExt, local, empty, include: true).Prompt.User;

            Assert.Contains("(" + english + ";", prompt, StringComparison.Ordinal);
            Assert.DoesNotContain(turkish, prompt, StringComparison.Ordinal);
            Assert.Contains("(zero-length binary value)", prompt, StringComparison.Ordinal);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Valid_answer_becomes_AI_inferred_knowledge_without_unverifiable_links()
    {
        var local = Records.Value("local.hide", Advanced, "HideFileExt");
        local.Sources[0].Url = "https://learn.microsoft.com/provided";
        var plan = Plan(HideFileExt, local);
        var result = ResearchResponseParser.Parse(Answer(), plan, "Test (model)", DateTimeOffset.UtcNow);

        var record = Assert.IsType<RegistryValueKnowledge>(result.Record);
        Assert.Equal(KnowledgeOrigin.AI, record.Origin);
        Assert.Equal(VerificationStatus.AIInferred, record.Verification.Status);
        Assert.Equal(plan.RecordId, record.Id);
        Assert.Equal(Advanced, record.Target.Path);
        Assert.Equal("HideFileExt", record.Target.ValueName);
        Assert.Equal(["REG_DWORD"], record.Target.ValueTypes);
        Assert.Equal(ValueInterpretation.Boolean, record.Interpretation);
        Assert.Equal(2, record.SupportedValues.Count);
        Assert.Null(record.Sources[0].Url);
        Assert.Equal("https://learn.microsoft.com/provided", record.Sources[1].Url);
        Assert.All(record.Sources, s => Assert.Equal(SourceAuthority.AIGenerated, s.Authority));
        Assert.Single(result.Notes);
        Assert.Empty(KnowledgeRecordValidator.Validate(record));
    }

    [Fact]
    public void Unrecognized_entries_stay_unknown()
    {
        var result = ResearchResponseParser.Parse(Answer(a => { a["recognized"] = false; a["uncertainty"] = "No information."; }), Plan(HideFileExt), "Test", DateTimeOffset.UtcNow);
        Assert.False(result.Recognized);
        Assert.Null(result.Record);
        Assert.Equal("No information.", result.Uncertainty);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("extra")]
    [InlineData("missing")]
    [InlineData("version")]
    [InlineData("risk")]
    [InlineData("type")]
    [InlineData("nodescription")]
    public void Malformed_answers_are_rejected(string defect)
    {
        var json = defect switch
        {
            "not json" => "Sure! Here is the JSON you asked for",
            "[]" => "[]",
            "extra" => Answer(a => a["verificationStatus"] = "Verified"),
            "missing" => Answer(a => a.Remove("riskLevel")),
            "version" => Answer(a => a["schemaVersion"] = 2),
            "risk" => Answer(a => a["riskLevel"] = "Harmless"),
            "type" => Answer(a => a["title"] = 5),
            _ => Answer(a => a["shortDescription"] = null),
        };
        var ex = Assert.Throws<AiProviderException>(() => ResearchResponseParser.Parse(json, Plan(HideFileExt), "Test", DateTimeOffset.UtcNow));
        Assert.Equal(AiFailureKind.InvalidResponse, ex.Kind);
    }

    [Fact]
    public void Schema_closes_every_object_and_requires_every_property()
    {
        static void Check(JsonElement schema)
        {
            if (schema.TryGetProperty("properties", out var properties))
            {
                Assert.False(schema.GetProperty("additionalProperties").GetBoolean());
                var required = schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()).ToHashSet();
                foreach (var p in properties.EnumerateObject())
                {
                    Assert.Contains(p.Name, required);
                    Check(p.Value);
                }
            }
            if (schema.TryGetProperty("items", out var items)) Check(items);
        }
        Check(ResearchResponseSchema.Schema);
    }

    private sealed class FakeProvider(Func<string> answer) : IAiProvider
    {
        public int Calls;
        public TaskCompletionSource? Gate;
        public string DisplayName => "Fake (model)";

        public async Task<AiCompletion> CompleteAsync(AiPrompt prompt, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            if (Gate is not null) await Gate.Task.WaitAsync(cancellationToken);
            return new AiCompletion(answer(), 100, 50, "model");
        }
    }

    private static KnowledgeEnrichmentService Service(TempDatabase db) =>
        new(db.Knowledge, db.UserData, KnowledgeRecordValidator.Validate, NullLogger<KnowledgeEnrichmentService>.Instance);

    [Fact]
    public async Task Research_stores_validated_knowledge_and_counts_usage()
    {
        using var db = new TempDatabase();
        var service = Service(db);
        var plan = Plan(HideFileExt);
        var provider = new FakeProvider(() => Answer());

        Assert.Null(service.GetStored(plan));
        var outcome = await service.ResearchAsync(plan, provider, new AiUsageLimits(10, null), CancellationToken.None);

        Assert.True(outcome.Recognized);
        Assert.True(outcome.Stored);
        var stored = service.GetStored(plan);
        Assert.NotNull(stored);
        Assert.Equal(VerificationStatus.AIInferred, stored.Verification.Status);
        Assert.Equal(new AiUsage(1, 150), service.GetUsage());

        // Resolution prefers verified knowledge over the stored AI answer.
        db.Knowledge.Upsert(Records.Value("verified.hide", Advanced, "HideFileExt"), "test");
        var resolver = new KnowledgeResolver(db.Knowledge, new FixedVersion(26100));
        Assert.Equal("verified.hide", resolver.Resolve(HideFileExt).Record!.Id);
    }

    [Fact]
    public async Task Unrecognized_answers_are_not_stored()
    {
        using var db = new TempDatabase();
        var service = Service(db);
        var plan = Plan(HideFileExt);
        var outcome = await service.ResearchAsync(plan, new FakeProvider(() => Answer(a => a["recognized"] = false)), new AiUsageLimits(10, null), CancellationToken.None);
        Assert.False(outcome.Recognized);
        Assert.Null(service.GetStored(plan));
    }

    [Fact]
    public async Task Limits_are_enforced_before_sending()
    {
        using var db = new TempDatabase();
        var service = Service(db);
        var provider = new FakeProvider(() => Answer());
        await service.ResearchAsync(Plan(HideFileExt), provider, new AiUsageLimits(1, null), CancellationToken.None);

        var ex = await Assert.ThrowsAsync<AiProviderException>(() => service.ResearchAsync(Plan(HideFileExt), provider, new AiUsageLimits(1, null), CancellationToken.None));
        Assert.Equal(AiFailureKind.LimitReached, ex.Kind);
        ex = await Assert.ThrowsAsync<AiProviderException>(() => service.ResearchAsync(Plan(HideFileExt), provider, new AiUsageLimits(10, 100), CancellationToken.None));
        Assert.Equal(AiFailureKind.LimitReached, ex.Kind);
        Assert.Equal(1, provider.Calls);
        Assert.NotNull(service.CheckLimits(new AiUsageLimits(0, null)));
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_entry_are_deduplicated()
    {
        using var db = new TempDatabase();
        var service = Service(db);
        var provider = new FakeProvider(() => Answer()) { Gate = new TaskCompletionSource() };
        var limits = new AiUsageLimits(10, null);
        var first = service.ResearchAsync(Plan(HideFileExt), provider, limits, CancellationToken.None);
        var second = service.ResearchAsync(Plan(HideFileExt), provider, limits, CancellationToken.None);
        provider.Gate.SetResult();
        await Task.WhenAll(first, second);
        Assert.Same(first, second);
        Assert.Equal(1, provider.Calls);

        // After completion a new request is sent again (explicit refresh).
        provider.Gate = null;
        await service.ResearchAsync(Plan(HideFileExt), provider, limits, CancellationToken.None);
        Assert.Equal(2, provider.Calls);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request;
        public string? RequestBody;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private sealed class SequenceHandler(params (HttpStatusCode Status, string Body)[] responses) : HttpMessageHandler
    {
        public List<string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestBodies.Add(await request.Content!.ReadAsStringAsync(cancellationToken));
            var (status, body) = responses[Math.Min(RequestBodies.Count, responses.Length) - 1];
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private static OpenAICompatibleProvider OpenAI(HttpMessageHandler handler, string endpoint = "https://api.example.test/v1/chat/completions") =>
        new(new AiProviderOptions("test-model", endpoint, TimeSpan.FromSeconds(5), () => "secret-key"), handler);

    private const string FormatRejected = "{\"error\":{\"message\":\"Invalid parameter: 'response_format' of type 'json_schema' is not supported with this model.\"}}";
    private const string JsonObjectRejected = "{\"error\":{\"message\":\"Invalid parameter: 'response_format' of type 'json_object' is not supported with this model.\"}}";

    [Fact]
    public async Task Rejected_json_schema_falls_back_to_json_mode_with_the_schema_in_the_instructions()
    {
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, FormatRejected),
            (HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"{\\\"a\\\":1}\"}}]}"));
        var completion = await OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None);
        Assert.Equal("{\"a\":1}", completion.Text);
        Assert.Equal(2, handler.RequestBodies.Count);
        var retry = JsonNode.Parse(handler.RequestBodies[1])!;
        Assert.Equal("json_object", (string?)retry["response_format"]!["type"]);
        Assert.Contains("schemaVersion", (string?)retry["messages"]![0]!["content"]);
    }

    [Fact]
    public async Task Rejected_json_mode_falls_back_to_no_format_and_strips_a_code_fence()
    {
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, FormatRejected), (HttpStatusCode.BadRequest, JsonObjectRejected),
            (HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"```json\\n{\\\"a\\\":1}\\n```\"}}]}"));
        var completion = await OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None);
        Assert.Equal("{\"a\":1}", completion.Text);
        Assert.Equal(3, handler.RequestBodies.Count);
        Assert.Null(JsonNode.Parse(handler.RequestBodies[2])!["response_format"]);
    }

    [Fact]
    public async Task Rejected_max_tokens_switches_to_max_completion_tokens_and_keeps_the_format()
    {
        const string tokensRejected = "{\"error\":{\"message\":\"Unsupported parameter: 'max_tokens' is not supported with this model. Use 'max_completion_tokens' instead.\"}}";
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, tokensRejected), (HttpStatusCode.BadRequest, FormatRejected),
            (HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"{}\"}}]}"));
        await OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None);
        Assert.Equal(3, handler.RequestBodies.Count);
        var second = JsonNode.Parse(handler.RequestBodies[1])!;
        Assert.Null(second["max_tokens"]);
        Assert.Equal(1000, (int)second["max_completion_tokens"]!);
        Assert.Equal("json_schema", (string?)second["response_format"]!["type"]);
        var third = JsonNode.Parse(handler.RequestBodies[2])!;
        Assert.Equal(1000, (int)third["max_completion_tokens"]!);
        Assert.Equal("json_object", (string?)third["response_format"]!["type"]);
    }

    [Fact]
    public async Task Other_bad_requests_are_not_retried()
    {
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"Unknown model.\"}}"));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(AiFailureKind.InvalidRequest, ex.Kind);
        Assert.Single(handler.RequestBodies);
    }

    [Fact]
    public async Task Format_rejected_in_every_mode_reports_the_last_error()
    {
        var handler = new SequenceHandler((HttpStatusCode.BadRequest, FormatRejected));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(AiFailureKind.InvalidRequest, ex.Kind);
        Assert.Equal(3, handler.RequestBodies.Count);
    }

    private static readonly AiPrompt TestPrompt = new("system", "user", ResearchResponseSchema.Name, ResearchResponseSchema.Schema, 1000);

    [Fact]
    public async Task OpenAI_compatible_provider_requests_strict_json_and_reads_usage()
    {
        var handler = new StubHandler(HttpStatusCode.OK,
            """{"model":"test-model-1","choices":[{"finish_reason":"stop","message":{"role":"assistant","content":"{\"a\":1}"}}],"usage":{"prompt_tokens":12,"completion_tokens":3}}""");
        var completion = await OpenAI(handler).CompleteAsync(TestPrompt, CancellationToken.None);

        Assert.Equal("{\"a\":1}", completion.Text);
        Assert.Equal(12, completion.InputTokens);
        Assert.Equal(3, completion.OutputTokens);
        Assert.Equal("Bearer", handler.Request!.Headers.Authorization!.Scheme);
        using var body = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal("json_schema", body.RootElement.GetProperty("response_format").GetProperty("type").GetString());
        Assert.True(body.RootElement.GetProperty("response_format").GetProperty("json_schema").GetProperty("strict").GetBoolean());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "{\"error\":{\"message\":\"bad key\"}}", AiFailureKind.Authentication)]
    [InlineData(HttpStatusCode.TooManyRequests, "{}", AiFailureKind.RateLimited)]
    [InlineData(HttpStatusCode.InternalServerError, "oops", AiFailureKind.ServerError)]
    [InlineData(HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"length\",\"message\":{\"content\":\"{\"}}]}", AiFailureKind.Truncated)]
    [InlineData(HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":null,\"refusal\":\"no\"}}]}", AiFailureKind.Refused)]
    [InlineData(HttpStatusCode.OK, "<html>", AiFailureKind.InvalidResponse)]
    public async Task OpenAI_compatible_failures_are_classified(HttpStatusCode status, string body, AiFailureKind kind)
    {
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => OpenAI(new StubHandler(status, body)).CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(kind, ex.Kind);
        Assert.DoesNotContain("secret-key", ex.Message);
    }

    [Theory]
    [InlineData("https://res.openai.azure.com", "https://res.openai.azure.com/openai/v1/chat/completions")]
    [InlineData("https://res.openai.azure.com/", "https://res.openai.azure.com/openai/v1/chat/completions")]
    [InlineData("https://res.cognitiveservices.azure.com", "https://res.cognitiveservices.azure.com/openai/v1/chat/completions")]
    [InlineData("https://res.openai.azure.com/openai/v1", "https://res.openai.azure.com/openai/v1/chat/completions")]
    [InlineData("https://api.example.test", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://api.example.test/v1/", "https://api.example.test/v1/chat/completions")]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1/chat/completions")]
    [InlineData("https://api.example.test/v1/chat/completions", "https://api.example.test/v1/chat/completions")]
    [InlineData("https://res.openai.azure.com/openai/deployments/d/chat/completions?api-version=2024-10-21",
        "https://res.openai.azure.com/openai/deployments/d/chat/completions?api-version=2024-10-21")]
    public void Base_addresses_are_completed_to_chat_completions(string endpoint, string expected)
    {
        Assert.True(OpenAICompatibleProvider.IsAllowedEndpoint(endpoint, out var uri));
        Assert.Equal(expected, OpenAICompatibleProvider.ResolveChatCompletionsUri(uri!).AbsoluteUri);
    }

    [Fact]
    public async Task Azure_resource_address_uses_v1_route_and_api_key_header()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{\"choices\":[{\"finish_reason\":\"stop\",\"message\":{\"content\":\"{}\"}}]}");
        await OpenAI(handler, "https://res.openai.azure.com").CompleteAsync(TestPrompt, CancellationToken.None);
        Assert.Equal("https://res.openai.azure.com/openai/v1/chat/completions", handler.Request!.RequestUri!.AbsoluteUri);
        Assert.True(handler.Request.Headers.Contains("api-key"));
        Assert.Null(handler.Request.Headers.Authorization);
    }

    [Fact]
    public async Task Empty_success_response_points_to_the_endpoint()
    {
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => OpenAI(new StubHandler(HttpStatusCode.OK, "")).CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(AiFailureKind.InvalidResponse, ex.Kind);
        Assert.Contains("empty response", ex.Message);
    }

    [Fact]
    public async Task Plain_http_is_refused_except_for_this_computer()
    {
        Assert.False(OpenAICompatibleProvider.IsAllowedEndpoint("http://api.example.test/v1", out _));
        Assert.True(OpenAICompatibleProvider.IsAllowedEndpoint("http://localhost:11434/v1/chat/completions", out _));
        var handler = new StubHandler(HttpStatusCode.OK, "{}");
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => OpenAI(handler, "http://api.example.test/v1").CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(AiFailureKind.NotConfigured, ex.Kind);
        Assert.Null(handler.Request);
    }

    [Fact]
    public async Task Anthropic_provider_requires_a_key_before_sending()
    {
        var provider = new AnthropicProvider(new AiProviderOptions(AnthropicProvider.DefaultModel, null, TimeSpan.FromSeconds(5), () => null));
        var ex = await Assert.ThrowsAsync<AiProviderException>(() => provider.CompleteAsync(TestPrompt, CancellationToken.None));
        Assert.Equal(AiFailureKind.NotConfigured, ex.Kind);
    }
}
