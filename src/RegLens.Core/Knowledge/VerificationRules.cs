using RegLens.Core.Resources;
namespace RegLens.Core.Knowledge;

/// <summary>
/// Derives the verification status of a record from its origin and evidence. A claimed status is
/// only kept when the evidence supports it; otherwise it is lowered.
/// </summary>
public static class VerificationRules
{
    public sealed record Outcome(VerificationStatus Status, string? Reason);

    public static Outcome Evaluate(KnowledgeRecord record)
    {
        var claimed = record.Verification.Status;

        if (claimed == VerificationStatus.Conflicting)
            return new Outcome(VerificationStatus.Conflicting, null);

        // AI output is never self-verifying.
        if (record.Origin == KnowledgeOrigin.AI)
        {
            return claimed == VerificationStatus.AIInferred
                ? new Outcome(VerificationStatus.AIInferred, null)
                : new Outcome(VerificationStatus.AIInferred, Strings.AIGeneratedKnowledgeIsRecordedAs_6173);
        }

        var hasAuthoritative = record.Sources.Any(s => s.Authority is SourceAuthority.Official or SourceAuthority.Vendor &&
                                                       (!string.IsNullOrWhiteSpace(s.Url) || !string.IsNullOrWhiteSpace(s.LocalReference)));
        var hasCommunity = record.Sources.Any(s => s.Authority == SourceAuthority.Community);

        switch (claimed)
        {
            case VerificationStatus.Verified when hasAuthoritative:
                return new Outcome(VerificationStatus.Verified, null);
            case VerificationStatus.Verified when hasCommunity:
                return new Outcome(VerificationStatus.CommunityValidated, Strings.NoAuthoritativeSourceIsReferencedDowngraded_a9a2);
            case VerificationStatus.Verified:
                return new Outcome(VerificationStatus.Unknown, Strings.NoAuthoritativeSourceIsReferencedVerification_3fcd);
            case VerificationStatus.CommunityValidated when hasCommunity || hasAuthoritative:
                return new Outcome(VerificationStatus.CommunityValidated, null);
            case VerificationStatus.CommunityValidated:
                return new Outcome(VerificationStatus.Unknown, Strings.NoCommunityReviewSourceIsReferenced);
            default:
                return new Outcome(claimed, null);
        }
    }

    /// <summary>Applies <see cref="Evaluate"/> to the record and records the reason in its notes.</summary>
    public static void Apply(KnowledgeRecord record)
    {
        var outcome = Evaluate(record);
        if (outcome.Status != record.Verification.Status)
        {
            record.Verification.Status = outcome.Status;
            if (outcome.Reason is not null)
            {
                record.Verification.Notes = string.IsNullOrWhiteSpace(record.Verification.Notes)
                    ? outcome.Reason
                    : record.Verification.Notes + " " + outcome.Reason;
            }
        }
    }

    public static string DisplayName(this VerificationStatus status) => status switch
    {
        VerificationStatus.Verified => Strings.Verified,
        VerificationStatus.CommunityValidated => Strings.CommunityValidated,
        VerificationStatus.AIInferred => Strings.AIInferred,
        VerificationStatus.Conflicting => Strings.Conflicting,
        _ => Strings.Unknown,
    };
}
