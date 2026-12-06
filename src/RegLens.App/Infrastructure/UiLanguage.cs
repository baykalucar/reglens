using System.Globalization;
using RegLens.App.Resources;

namespace RegLens.App.Infrastructure;

/// <summary>
/// User interface language. English is the neutral language; Turkish is provided as a satellite resource. The language
/// is applied once at startup, before any window is created, because strings are resolved when views load.
/// </summary>
public static class UiLanguage
{
    /// <summary>Language codes that have a translation (besides following Windows).</summary>
    public static IReadOnlyList<string> Supported { get; } = ["en", "tr"];

    /// <summary>Returns a supported code, or null to follow Windows.</summary>
    public static string? Normalize(string? code)
    {
        var trimmed = code?.Trim();
        return Supported.FirstOrDefault(s => string.Equals(s, trimmed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The culture used for user interface strings. Number and date formats keep the Windows format settings.</summary>
    public static CultureInfo Resolve(string? code, CultureInfo windowsUiCulture) => Normalize(code) switch
    {
        "en" => CultureInfo.GetCultureInfo("en"),
        "tr" => CultureInfo.GetCultureInfo("tr-TR"),
        _ => windowsUiCulture,
    };

    public static void Apply(string? code)
    {
        var culture = Resolve(code, CultureInfo.CurrentUICulture);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        Strings.Culture = culture;
    }
}
