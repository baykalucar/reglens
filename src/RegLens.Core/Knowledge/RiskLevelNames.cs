using RegLens.Core.Resources;

namespace RegLens.Core.Knowledge;

public static class RiskLevelNames
{
    /// <summary>The localized name of a risk level, for display. Styles and stored data use the enum name.</summary>
    public static string DisplayName(this RiskLevel level) => level switch
    {
        RiskLevel.Low => Strings.RiskLow,
        RiskLevel.Medium => Strings.RiskMedium,
        RiskLevel.High => Strings.RiskHigh,
        RiskLevel.Critical => Strings.RiskCritical,
        _ => Strings.Unknown,
    };
}
