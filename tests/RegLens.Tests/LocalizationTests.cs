using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RegLens.Tests;

/// <summary>
/// Checks the string resources of every project from source, so the test project does not need to
/// reference the WPF application: every key used in XAML exists, every translation has exactly the English keys
/// with the same format placeholders and access keys, and no view contains literal user interface text.
/// </summary>
public sealed partial class LocalizationTests
{
    private static readonly string SourceDirectory = Path.Combine(FindRepositoryRoot(), "src");
    private static readonly string AppDirectory = Path.Combine(SourceDirectory, "RegLens.App");
    private static readonly string ResourceDirectory = Path.Combine(AppDirectory, "Resources");

    [Fact]
    public void Every_key_used_in_XAML_exists_in_the_English_resources()
    {
        var keys = ReadResx(Path.Combine(ResourceDirectory, "Strings.resx"));
        var missing = XamlFiles()
            .SelectMany(file => LocKeyRegex().Matches(File.ReadAllText(file)).Select(m => (File: Path.GetFileName(file), Key: m.Groups[1].Value)))
            .Where(use => !keys.ContainsKey(use.Key))
            .Select(use => $"{use.File}: {use.Key}")
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Views_contain_no_literal_user_interface_text()
    {
        var literals = XamlFiles()
            .SelectMany(file => LiteralTextRegex().Matches(File.ReadAllText(file))
                .Where(m => m.Groups[2].Value != "ab") // the string value type glyph, as in Registry Editor
                .Select(m => $"{Path.GetFileName(file)}: {m.Value}"))
            .ToList();
        Assert.Empty(literals);
    }

    [Fact]
    public void Every_project_with_strings_has_a_Turkish_translation()
    {
        var projects = ResourceDirectories().ToList();
        Assert.Contains(ResourceDirectory, projects);
        Assert.True(projects.Count >= 7, "Expected string resources in the app and the six libraries.");
        Assert.All(projects, dir => Assert.True(File.Exists(Path.Combine(dir, "Strings.tr.resx")), dir));
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Translation_has_exactly_the_English_keys(string project, string fileName)
    {
        var english = ReadResx(Path.Combine(SourceDirectory, project, "Resources", "Strings.resx"));
        var translated = ReadResx(Path.Combine(SourceDirectory, project, "Resources", fileName));
        Assert.Empty(english.Keys.Except(translated.Keys));
        Assert.Empty(translated.Keys.Except(english.Keys));
        Assert.Empty(translated.Where(kv => kv.Value.Trim().Length == 0 && english[kv.Key].Trim().Length > 0).Select(kv => kv.Key));
    }

    [Theory]
    [MemberData(nameof(Translations))]
    public void Translation_keeps_placeholders_access_keys_and_surrounding_whitespace(string project, string fileName)
    {
        var english = ReadResx(Path.Combine(SourceDirectory, project, "Resources", "Strings.resx"));
        var translated = ReadResx(Path.Combine(SourceDirectory, project, "Resources", fileName));
        var problems = new List<string>();
        foreach (var (key, text) in translated)
        {
            if (!english.TryGetValue(key, out var source)) continue;
            if (!Placeholders(source).SequenceEqual(Placeholders(text))) problems.Add($"{key}: placeholders differ");
            if (AccessKeys(source) != AccessKeys(text)) problems.Add($"{key}: access key count differs");
            if (LeadingBreak(source) != LeadingBreak(text) || source.EndsWith(' ') != text.EndsWith(' ') || source.StartsWith(' ') != text.StartsWith(' '))
                problems.Add($"{key}: surrounding whitespace differs");
        }
        Assert.Empty(problems);
    }

    public static TheoryData<string, string> Translations()
    {
        var data = new TheoryData<string, string>();
        foreach (var dir in ResourceDirectories())
        {
            foreach (var file in Directory.GetFiles(dir, "Strings.*.resx").Order(StringComparer.Ordinal))
                data.Add(Path.GetFileName(Path.GetDirectoryName(dir)!), Path.GetFileName(file));
        }
        return data;
    }

    private static IEnumerable<string> ResourceDirectories() =>
        Directory.GetDirectories(SourceDirectory)
            .Select(project => Path.Combine(project, "Resources"))
            .Where(dir => File.Exists(Path.Combine(dir, "Strings.resx")))
            .Order(StringComparer.Ordinal);

    private static IEnumerable<string> XamlFiles() =>
        Directory.EnumerateFiles(AppDirectory, "*.xaml", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal));

    private static Dictionary<string, string> ReadResx(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(e => (string)e.Attribute("name")!, e => (string?)e.Element("value") ?? string.Empty, StringComparer.Ordinal);

    private static IEnumerable<string> Placeholders(string text) =>
        PlaceholderRegex().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal);

    /// <summary>A single underscore marks the access key in WPF; "__" is a literal underscore.</summary>
    private static int AccessKeys(string text) => text.Replace("__", string.Empty, StringComparison.Ordinal).Count(c => c == '_');

    private static bool LeadingBreak(string text) => text.StartsWith('\n') || text.StartsWith("\r\n", StringComparison.Ordinal);

    private static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "RegLens.sln"))) return dir.FullName;
        }
        throw new InvalidOperationException("RegLens.sln was not found above the test output folder.");
    }

    [GeneratedRegex(@"\{l:Loc\s+(?:Key=)?(\w+)\s*\}")]
    private static partial Regex LocKeyRegex();

    [GeneratedRegex(@"\b(Text|Content|Header|ToolTip|Title|AutomationProperties\.Name|AutomationProperties\.HelpText)=""([^""{&]*[A-Za-z]{2}[^""]*)""")]
    private static partial Regex LiteralTextRegex();

    [GeneratedRegex(@"\{\d+(?::[^}]*)?\}")]
    private static partial Regex PlaceholderRegex();
}
