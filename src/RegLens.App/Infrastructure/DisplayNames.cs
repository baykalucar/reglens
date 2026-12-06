using RegLens.Core.Knowledge;

namespace RegLens.App.Infrastructure;

/// <summary>Localized names for enum values shown in the user interface. Styles keep using the enum names.</summary>
public static class DisplayNames
{
    public static string Risk(RiskLevel level) => level.DisplayName();
}
