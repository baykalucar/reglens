using System.Windows.Markup;
using RegLens.App.Resources;

namespace RegLens.App.Infrastructure;

/// <summary>
/// Looks up a user interface string: <c>Text="{l:Loc FileMenu}"</c>. The language is chosen at startup
/// (Settings > General > Language) and does not change while the application runs, so the value is resolved once.
/// Keys are checked by a unit test against <c>Resources/Strings.resx</c>; a missing key shows as <c>[Key]</c>.
/// </summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class LocExtension : MarkupExtension
{
    public LocExtension()
    {
    }

    public LocExtension(string key) => Key = key;

    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider) => Get(Key);

    public static string Get(string key) => Strings.ResourceManager.GetString(key, Strings.Culture) ?? "[" + key + "]";
}
