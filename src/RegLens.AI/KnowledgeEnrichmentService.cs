using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using RegLens.Core.Abstractions;
using RegLens.Core.Ai;
using RegLens.Core.Knowledge;

namespace RegLens.AI;

/// <summary>Local limits for AI use. They are enforced before anything is sent.</summary>
public sealed record AiUsageLimits(int MaxRequestsPerDay, long? MonthlyTokenBudget);

public sealed record AiUsage(long RequestsToday, long TokensThisMonth);

/// <summary>The result of one research request.</summary>
public sealed class ResearchOutcome
{
    /// <summary>False when the model said it does not know the entry; nothing was stored.</summary>
    public required bool Recognized { get; init; }
    public KnowledgeRecord? Record { get; init; }
    /// <summary>True when the record was saved to the local knowledge base.</summary>
    public bool Stored { get; init; }
    public IReadOnlyList<string> Notes { get; init; } = [];
    public string? Uncertainty { get; init; }
    public long InputTokens { get; init; }
    public long OutputTokens { get; init; }
    public required string Provider { get; init; }
}

/// <summary>
/// Runs research requests that the user approved: enforces limits, deduplicates concurrent requests for the same
/// entry, validates the answer and stores it as AI Inferred knowledge. It never accesses the registry.
/// </summary>
public sealed class KnowledgeEnrichmentService(
    IKnowledgeRepository knowledge,
    IUserDataRepository userData,
    Func<KnowledgeRecord, IReadOnlyList<string>> validate,
    ILogger<KnowledgeEnrichmentService> logger,
    TimeProvider? time = null)
{
    public const string ChangeSource = "AI research";

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, Lazy<Task<ResearchOutcome>>> _inFlight = new(StringComparer.Ordinal);
    private readonly Lock _counterLock = new();

    private string DayKey => "ai.requests." + _time.GetLocalNow().ToString("yyyyMMdd", CultureInfo.InvariantCulture);
    private string MonthKey => "ai.tokens." + _time.GetLocalNow().ToString("yyyyMM", CultureInfo.InvariantCulture);

    public AiUsage GetUsage()
    {
        lock (_counterLock) return new AiUsage(userData.GetCounter(DayKey), userData.GetCounter(MonthKey));
    }

    /// <summary>Previously stored AI knowledge for the planned entry, reused instead of a new request.</summary>
    public KnowledgeRecord? GetStored(ResearchPlan plan) => knowledge.GetById(plan.RecordId) is { Origin: KnowledgeOrigin.AI } r ? r : null;

    /// <summary>Why a request cannot be sent now, or null.</summary>
    public string? CheckLimits(AiUsageLimits limits)
    {
        var usage = GetUsage();
        if (limits.MaxRequestsPerDay <= 0) return "AI requests are limited to 0 per day in Tools > AI Provider Settings.";
        if (usage.RequestsToday >= limits.MaxRequestsPerDay)
            return string.Create(CultureInfo.CurrentCulture, $"The daily limit of {limits.MaxRequestsPerDay} AI requests has been reached. It resets tomorrow; you can change it in Tools > AI Provider Settings.");
        if (limits.MonthlyTokenBudget is { } budget && usage.TokensThisMonth >= budget)
            return string.Create(CultureInfo.CurrentCulture, $"The monthly budget of {budget:N0} tokens has been used. It resets next month; you can change it in Tools > AI Provider Settings.");
        return null;
    }

    /// <summary>
    /// Sends the plan. A second request for the same entry while one is running joins the running request.
    /// </summary>
    public Task<ResearchOutcome> ResearchAsync(ResearchPlan plan, IAiProvider provider, AiUsageLimits limits, CancellationToken cancellationToken)
    {
        var key = plan.RecordId + (plan.IncludesCurrentValue ? "+value" : string.Empty);
        // Lazy ensures that only one request is started even if two callers race to add the entry.
        Lazy<Task<ResearchOutcome>>? candidate = null;
        candidate = new Lazy<Task<ResearchOutcome>>(() => RunAndReleaseAsync(key, candidate!, plan, provider, limits, cancellationToken));
        return _inFlight.GetOrAdd(key, candidate).Value;
    }

    // The entry is removed before the returned task completes, so a request made after completion is sent again.
    private async Task<ResearchOutcome> RunAndReleaseAsync(string key, Lazy<Task<ResearchOutcome>> entry, ResearchPlan plan, IAiProvider provider, AiUsageLimits limits, CancellationToken cancellationToken)
    {
        try
        {
            return await RunAsync(plan, provider, limits, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _inFlight.TryRemove(new KeyValuePair<string, Lazy<Task<ResearchOutcome>>>(key, entry));
        }
    }

    private async Task<ResearchOutcome> RunAsync(ResearchPlan plan, IAiProvider provider, AiUsageLimits limits, CancellationToken cancellationToken)
    {
        await Task.Yield();
        lock (_counterLock)
        {
            if (CheckLimits(limits) is { } reason) throw new AiProviderException(AiFailureKind.LimitReached, reason);
            // A request counts as soon as it is sent, whatever its outcome.
            userData.SetCounter(DayKey, userData.GetCounter(DayKey) + 1);
        }

        logger.LogInformation("AI research started for {RecordId} using {Provider}", plan.RecordId, provider.DisplayName);
        AiCompletion completion;
        try
        {
            completion = await provider.CompleteAsync(plan.Prompt, cancellationToken).ConfigureAwait(false);
        }
        catch (AiProviderException ex)
        {
            logger.LogWarning("AI research for {RecordId} failed: {Kind}", plan.RecordId, ex.Kind);
            throw;
        }

        lock (_counterLock) userData.SetCounter(MonthKey, userData.GetCounter(MonthKey) + completion.InputTokens + completion.OutputTokens);

        var providerName = provider.DisplayName;
        ResearchParseResult parsed;
        try
        {
            parsed = ResearchResponseParser.Parse(completion.Text, plan, providerName, _time.GetUtcNow());
        }
        catch (AiProviderException ex)
        {
            logger.LogWarning("AI research for {RecordId} returned an invalid answer: {Kind}", plan.RecordId, ex.Kind);
            throw;
        }

        if (!parsed.Recognized || parsed.Record is null)
        {
            logger.LogInformation("AI research for {RecordId}: entry not recognized", plan.RecordId);
            return new ResearchOutcome
            {
                Recognized = false, Uncertainty = parsed.Uncertainty, Provider = providerName,
                InputTokens = completion.InputTokens, OutputTokens = completion.OutputTokens,
            };
        }

        var record = parsed.Record;
        var errors = validate(record);
        if (errors.Count > 0)
            throw new AiProviderException(AiFailureKind.InvalidResponse, "The AI answer was rejected: " + string.Join(" ", errors));

        var notes = parsed.Notes.ToList();
        var stored = false;
        if (plan.CanStore)
        {
            if (knowledge.GetById(record.Id) is { Origin: not KnowledgeOrigin.AI })
            {
                notes.Add("A non-AI record already uses this identifier; the answer was not saved.");
            }
            else
            {
                knowledge.Upsert(record, ChangeSource);
                stored = true;
            }
        }
        else
        {
            notes.Add("The entry's path contains identifying information, so the answer is shown but not saved.");
        }

        logger.LogInformation("AI research for {RecordId} completed ({Input} input, {Output} output tokens, stored: {Stored})",
            plan.RecordId, completion.InputTokens, completion.OutputTokens, stored);
        return new ResearchOutcome
        {
            Recognized = true, Record = record, Stored = stored, Notes = notes, Uncertainty = parsed.Uncertainty, Provider = providerName,
            InputTokens = completion.InputTokens, OutputTokens = completion.OutputTokens,
        };
    }
}
