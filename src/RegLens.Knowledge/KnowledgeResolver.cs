using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Knowledge;

public interface IKnowledgeResolver
{
    KnowledgeResolutionResult Resolve(RegistryEntryIdentity identity);
    void Invalidate();
}

/// <summary>
/// Deterministic knowledge resolution. Candidates come from exact records (for the path and its documented
/// aliases) and from patterns, and are ranked by:
/// applicability (incompatible last) → trust (Verified, Community Validated, Conflicting, Unknown, AI Inferred)
/// → match type (exact, alias, pattern) → specificity and priority → source authority → freshness.
/// An AI-inferred record therefore never overrides verified knowledge, even when it is more specific.
/// Results are cached and invalidated whenever the repository changes. Never calls AI.
/// </summary>
public sealed class KnowledgeResolver : IKnowledgeResolver
{
    private const int MaxCacheEntries = 4096;

    private readonly IKnowledgeRepository _repository;
    private readonly IWindowsVersionProvider? _version;
    private readonly ILogger _logger;
    private readonly ConcurrentDictionary<string, KnowledgeResolutionResult> _cache = new();
    private readonly object _patternLock = new();
    private Dictionary<KnowledgeEntryKind, List<(KnowledgeRecord Record, KnowledgePattern Pattern, List<KnowledgePattern> Exceptions)>>? _patterns;

    public KnowledgeResolver(IKnowledgeRepository repository, IWindowsVersionProvider? version = null, ILogger<KnowledgeResolver>? logger = null)
    {
        _repository = repository;
        _version = version;
        _logger = logger ?? (ILogger)NullLogger.Instance;
        _repository.Changed += (_, _) => Invalidate();
    }

    public void Invalidate()
    {
        _cache.Clear();
        lock (_patternLock) _patterns = null;
    }

    public KnowledgeResolutionResult Resolve(RegistryEntryIdentity identity)
    {
        var build = _version?.CurrentBuild;
        var cacheKey = identity.CacheKey(build?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (_cache.TryGetValue(cacheKey, out var cached)) return cached;

        KnowledgeResolutionResult result;
        try
        {
            result = ResolveCore(identity, build);
        }
        catch (Exception ex)
        {
            // A knowledge failure must never prevent registry browsing.
            _logger.LogWarning(ex, "Knowledge resolution failed");
            return new KnowledgeResolutionResult { Identity = identity, Warnings = ["Knowledge could not be loaded: " + ex.Message] };
        }

        if (_cache.Count > MaxCacheEntries) _cache.Clear();
        _cache[cacheKey] = result;
        return result;
    }

    private KnowledgeResolutionResult ResolveCore(RegistryEntryIdentity identity, int? build)
    {
        var candidates = FindCandidates(identity.KeyPath, identity.Kind, identity.ValueName, identity.ValueType, identity.View, build);
        var warnings = new List<string>();
        InheritedKnowledge? inherited = null;

        if (candidates.Count == 0)
        {
            inherited = FindInherited(identity, build);
            return new KnowledgeResolutionResult { Identity = identity, Inherited = inherited };
        }

        var ranked = Rank(candidates);
        var primary = ranked[0];

        if (primary.Compatibility == CompatibilityStatus.Incompatible)
            warnings.Add("This knowledge is documented for a different Windows version than the one running on this computer.");
        if (primary.Record.Verification.Status == VerificationStatus.AIInferred)
            warnings.Add("This explanation is AI inferred: it is not backed by an authoritative source and has not been independently verified. Treat it as a hypothesis.");
        if (identity.Kind == KnowledgeEntryKind.Value && identity.ValueType is { } actual && primary.Record.Target.ValueTypes.Count > 0 &&
            !primary.Record.Target.ValueTypes.Any(t => string.Equals(t, RegValueTypeInfo.Name(actual), StringComparison.OrdinalIgnoreCase)))
        {
            warnings.Add($"The value is stored as {RegValueTypeInfo.Name(actual)}, but the documented type is {string.Join(" or ", primary.Record.Target.ValueTypes)}.");
        }

        var conflicting = primary.Record.Verification.Status == VerificationStatus.Conflicting;
        if (DetectConflict(ranked) is { } conflict)
        {
            conflicting = true;
            warnings.Add(conflict);
        }

        return new KnowledgeResolutionResult
        {
            Identity = identity,
            Primary = primary,
            Alternatives = ranked.Skip(1).ToList(),
            Warnings = warnings,
            IsConflicting = conflicting,
        };
    }

    private List<ResolvedKnowledge> FindCandidates(RegistryPath keyPath, KnowledgeEntryKind kind, string? valueName, uint? valueType, RegistryViewKind view, int? build)
    {
        var candidates = new List<ResolvedKnowledge>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalizedView = view.Normalize();
        var aliasIndex = 0;

        foreach (var alias in KnowledgePathAliases.GetCandidates(keyPath))
        {
            foreach (var record in _repository.GetExact(alias.Path.NormalizedKey, kind, valueName))
            {
                if (!seen.Add(record.Id) || !ViewApplies(record, normalizedView)) continue;
                candidates.Add(new ResolvedKnowledge(record,
                    aliasIndex == 0 ? KnowledgeMatchType.Exact : KnowledgeMatchType.Alias,
                    10_000 - aliasIndex,
                    record.Compatibility.Evaluate(build),
                    alias.Note));
            }

            foreach (var (record, pattern, exceptions) in GetPatterns(kind))
            {
                if (seen.Contains(record.Id) || !ViewApplies(record, normalizedView)) continue;
                if (!pattern.IsMatch(alias.Path) || exceptions.Any(e => e.IsMatch(alias.Path))) continue;
                if (kind == KnowledgeEntryKind.Value)
                {
                    if (!KnowledgePattern.ValueNameMatches(record.Target.ValueName, valueName ?? string.Empty)) continue;
                    // Type constraints prevent patterns from explaining unrelated values with the same name.
                    if (valueType is { } vt && record.Target.ValueTypes.Count > 0 &&
                        !record.Target.ValueTypes.Any(t => string.Equals(t, RegValueTypeInfo.Name(vt), StringComparison.OrdinalIgnoreCase))) continue;
                }
                seen.Add(record.Id);
                var specificity = pattern.Specificity + (KnowledgePattern.IsValueNamePattern(record.Target.ValueName) ? 0 : 25) - aliasIndex;
                var note = "Derived from the recognized registry pattern " + pattern.Source + "." + (alias.Note is null ? string.Empty : " " + alias.Note);
                candidates.Add(new ResolvedKnowledge(record, KnowledgeMatchType.Pattern, specificity, record.Compatibility.Evaluate(build), note));
            }
            aliasIndex++;
        }
        return candidates;
    }

    private static bool ViewApplies(KnowledgeRecord record, RegistryViewKind normalizedView) =>
        record.Target.View is null || record.Target.View == RegistryViewKind.Default || record.Target.View.Value.Normalize() == normalizedView;

    public static List<ResolvedKnowledge> Rank(IEnumerable<ResolvedKnowledge> candidates) =>
        candidates
            .OrderBy(c => c.Compatibility == CompatibilityStatus.Incompatible ? 1 : 0)
            .ThenBy(c => TrustRank(c.Record))
            .ThenBy(c => c.MatchType)
            .ThenByDescending(c => c.Specificity)
            .ThenByDescending(c => c.Record.Target.Priority)
            .ThenBy(c => c.Compatibility == CompatibilityStatus.Compatible ? 0 : 1)
            .ThenBy(c => BestAuthority(c.Record))
            .ThenByDescending(c => c.Record.UpdatedUtc)
            .ThenBy(c => c.Record.Id, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Trust tiers in the documented resolution order: verified knowledge (exact, then pattern, ordered by match type
    /// afterwards), then documentation-derived knowledge (administrative templates), then community, unknown and
    /// AI-inferred knowledge.
    /// </summary>
    private static int TrustRank(KnowledgeRecord record) => record.Verification.Status switch
    {
        VerificationStatus.Verified when record.Origin == KnowledgeOrigin.AdministrativeTemplate => 1,
        VerificationStatus.Verified => 0,
        VerificationStatus.CommunityValidated => 2,
        VerificationStatus.Conflicting => 3,
        VerificationStatus.Unknown => 4,
        VerificationStatus.AIInferred => 5,
        _ => 6,
    };

    private static int BestAuthority(KnowledgeRecord record) =>
        record.Sources.Count == 0 ? 99 : record.Sources.Min(s => s.Authority switch
        {
            SourceAuthority.Official => 0,
            SourceAuthority.Vendor => 1,
            SourceAuthority.Community => 2,
            SourceAuthority.User => 3,
            SourceAuthority.AIGenerated => 4,
            _ => 5,
        });

    /// <summary>
    /// Two verified, directly matching value records that define different supported values are in conflict.
    /// Administrative-template records are excluded: they describe the data one policy writes, not every valid value,
    /// so different value sets from different policies are expected.
    /// </summary>
    private static string? DetectConflict(List<ResolvedKnowledge> ranked)
    {
        var verified = ranked
            .Where(c => c.MatchType is KnowledgeMatchType.Exact or KnowledgeMatchType.Alias &&
                        c.Compatibility != CompatibilityStatus.Incompatible &&
                        c.Record.Origin != KnowledgeOrigin.AdministrativeTemplate &&
                        c.Record.Verification.Status == VerificationStatus.Verified)
            .Select(c => c.Record)
            .OfType<RegistryValueKnowledge>()
            .Where(r => r.SupportedValues.Count > 0)
            .ToList();
        if (verified.Count < 2) return null;

        static string Signature(RegistryValueKnowledge r) =>
            string.Join("|", r.SupportedValues.Select(v => NormalizeValueText(v.Value)).OrderBy(v => v, StringComparer.Ordinal));

        var first = Signature(verified[0]);
        return verified.Skip(1).Any(r => Signature(r) != first)
            ? "Verified sources define different supported values for this entry. Review the alternatives on the Sources tab."
            : null;
    }

    private static string NormalizeValueText(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
            ulong.TryParse(t[2..], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hex))
            return hex.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return t.ToUpperInvariant();
    }

    private InheritedKnowledge? FindInherited(RegistryEntryIdentity identity, int? build)
    {
        // For a value, the containing key is the nearest context; for a key, start with its parent.
        var start = identity.Kind == KnowledgeEntryKind.Value ? identity.KeyPath : identity.KeyPath.Parent;
        for (var ancestor = start; ancestor is not null; ancestor = ancestor.Parent)
        {
            var candidates = FindCandidates(ancestor, KnowledgeEntryKind.Key, null, null, identity.View, build);
            if (candidates.Count == 0) continue;
            var best = Rank(candidates)[0];
            return new InheritedKnowledge(ancestor, best.Record, best.MatchType);
        }
        return null;
    }

    private List<(KnowledgeRecord Record, KnowledgePattern Pattern, List<KnowledgePattern> Exceptions)> GetPatterns(KnowledgeEntryKind kind)
    {
        lock (_patternLock)
        {
            _patterns ??= new Dictionary<KnowledgeEntryKind, List<(KnowledgeRecord, KnowledgePattern, List<KnowledgePattern>)>>();
            if (_patterns.TryGetValue(kind, out var list)) return list;
            list = [];
            foreach (var record in _repository.GetPatterns(kind))
            {
                if (!KnowledgePattern.TryCompile(record.Target.Path, out var pattern, out var error))
                {
                    _logger.LogWarning("Ignoring knowledge pattern {Id}: {Error}", record.Id, error);
                    continue;
                }
                var exceptions = new List<KnowledgePattern>();
                foreach (var ex in record.Target.Exceptions)
                {
                    if (KnowledgePattern.TryCompile(ex, out var compiledException, out _)) exceptions.Add(compiledException!);
                }
                list.Add((record, pattern!, exceptions));
            }
            _patterns[kind] = list;
            return list;
        }
    }
}
