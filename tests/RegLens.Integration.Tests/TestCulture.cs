namespace RegLens.Integration.Tests;

/// <summary>Tests assert English messages: the neutral resources are used whatever the language of this computer.</summary>
internal static class TestCulture
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void UseNeutralResources()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentUICulture = english;
    }
}
