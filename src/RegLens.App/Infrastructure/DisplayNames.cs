using RegLens.App.Resources;
using RegLens.Core.Knowledge;

namespace RegLens.App.Infrastructure;

/// <summary>Localized names for enum values shown in the user interface. Styles keep using the enum names.</summary>
public static class DisplayNames
{
    public static string Risk(RiskLevel level) => level switch
    {
        RiskLevel.Low => Strings.RiskLow,
        RiskLevel.Medium => Strings.RiskMedium,
        RiskLevel.High => Strings.RiskHigh,
        RiskLevel.Critical => Strings.RiskCritical,
        _ => Strings.RiskLevelUnknown,
    };
}
