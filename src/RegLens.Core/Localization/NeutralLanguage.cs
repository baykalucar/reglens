using System.Globalization;

namespace RegLens.Core.Localization;

/// <summary>
/// Produces text in the neutral (English) resources regardless of the user interface language. Used for text that is
/// not shown to the user as interface text, such as AI prompts, which are written and validated in English.
/// </summary>
public static class NeutralLanguage
{
    /// <summary>Runs <paramref name="produce"/> on the calling thread with the invariant UI culture, which selects the neutral resources.</summary>
    public static T Use<T>(Func<T> produce)
    {
        ArgumentNullException.ThrowIfNull(produce);
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        try
        {
            return produce();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    public static void Use(Action produce)
    {
        ArgumentNullException.ThrowIfNull(produce);
        Use(() => { produce(); return 0; });
    }
}
