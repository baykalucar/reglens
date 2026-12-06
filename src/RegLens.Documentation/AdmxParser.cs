using RegLens.Documentation.Resources;
using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace RegLens.Documentation;

public sealed class AdmxParseException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Parses ADMX and ADML files (Group Policy administrative templates). The files are treated as untrusted
/// data: DTDs and external resolution are disabled and document size is bounded.
/// </summary>
public static class AdmxParser
{
    private const long MaxCharacters = 64L * 1024 * 1024;

    private static XDocument Load(Stream stream)
    {
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaxCharacters,
            IgnoreComments = true,
            IgnoreWhitespace = false,
        };
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.None);
    }

    public static AdmxFile ParseAdmxFile(string path)
    {
        using var stream = File.OpenRead(path);
        return ParseAdmx(stream, path);
    }

    public static AdmxFile ParseAdmx(Stream stream, string path)
    {
        XDocument doc;
        try
        {
            doc = Load(stream);
        }
        catch (XmlException ex)
        {
            throw new AdmxParseException(string.Format(CultureInfo.CurrentCulture, Strings.IsNotValidXMLFormat, Path.GetFileName(path), ex.Message), ex);
        }

        var root = doc.Root ?? throw new AdmxParseException(string.Format(CultureInfo.CurrentCulture, Strings.IsEmptyFormat, Path.GetFileName(path)));
        if (root.Name.LocalName != "policyDefinitions") throw new AdmxParseException(string.Format(CultureInfo.CurrentCulture, Strings.IsNotAnADMXFileFormat, Path.GetFileName(path)));

        var namespaces = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string targetPrefix = string.Empty, targetNamespace = string.Empty;
        var pn = Child(root, "policyNamespaces");
        if (pn is not null)
        {
            foreach (var e in pn.Elements())
            {
                var prefix = Attr(e, "prefix");
                var ns = Attr(e, "namespace");
                if (prefix is null || ns is null) continue;
                namespaces[prefix] = ns;
                if (e.Name.LocalName == "target")
                {
                    targetPrefix = prefix;
                    targetNamespace = ns;
                }
            }
        }
        if (targetNamespace.Length == 0) throw new AdmxParseException(string.Format(CultureInfo.CurrentCulture, Strings.HasNoTargetNamespaceFormat, Path.GetFileName(path)));

        var categories = Child(root, "categories")?.Elements().Where(e => e.Name.LocalName == "category")
            .Select(e => new AdmxCategory(Attr(e, "name") ?? string.Empty, Attr(e, "displayName") ?? string.Empty, Attr(Child(e, "parentCategory"), "ref")))
            .Where(c => c.Name.Length > 0)
            .ToList() ?? [];

        var supportedOn = Child(Child(root, "supportedOn"), "definitions")?.Elements().Where(e => e.Name.LocalName == "definition")
            .Select(e => new AdmxSupportedOnDefinition(Attr(e, "name") ?? string.Empty, Attr(e, "displayName") ?? string.Empty))
            .Where(d => d.Name.Length > 0)
            .ToList() ?? [];

        var policies = new List<AdmxPolicy>();
        foreach (var e in Child(root, "policies")?.Elements().Where(x => x.Name.LocalName == "policy") ?? [])
        {
            var key = Attr(e, "key");
            var name = Attr(e, "name");
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(name)) continue;
            policies.Add(new AdmxPolicy
            {
                Name = name,
                Class = Attr(e, "class") switch
                {
                    "User" => AdmxPolicyClass.User,
                    "Both" => AdmxPolicyClass.Both,
                    _ => AdmxPolicyClass.Machine,
                },
                DisplayNameRef = Attr(e, "displayName") ?? name,
                ExplainTextRef = Attr(e, "explainText"),
                PresentationRef = Attr(e, "presentation"),
                Key = key.Trim('\\'),
                ValueName = Attr(e, "valueName"),
                ParentCategoryRef = Attr(Child(e, "parentCategory"), "ref"),
                SupportedOnRef = Attr(Child(e, "supportedOn"), "ref"),
                EnabledValue = ParseValue(Child(e, "enabledValue")),
                DisabledValue = ParseValue(Child(e, "disabledValue")),
                EnabledList = ParseList(Child(e, "enabledList")),
                DisabledList = ParseList(Child(e, "disabledList")),
                Elements = Child(e, "elements")?.Elements().Select(ParseElement).OfType<AdmxElement>().ToList() ?? [],
            });
        }

        return new AdmxFile
        {
            Path = path,
            TargetPrefix = targetPrefix,
            TargetNamespace = targetNamespace,
            Namespaces = namespaces,
            Categories = categories,
            SupportedOn = supportedOn,
            Policies = policies,
        };
    }

    public static AdmlResources ParseAdmlFile(string path, string? language)
    {
        using var stream = File.OpenRead(path);
        return ParseAdml(stream, path, language);
    }

    public static AdmlResources ParseAdml(Stream stream, string? path, string? language)
    {
        XDocument doc;
        try
        {
            doc = Load(stream);
        }
        catch (XmlException ex)
        {
            throw new AdmxParseException(string.Format(CultureInfo.CurrentCulture, Strings.IsNotValidXMLFormat, Path.GetFileName(path), ex.Message), ex);
        }
        var resources = Child(doc.Root, "resources");
        var strings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in Child(resources, "stringTable")?.Elements().Where(e => e.Name.LocalName == "string") ?? [])
        {
            var id = Attr(s, "id");
            if (id is not null) strings[id] = NormalizeText(s.Value);
        }

        var presentations = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var p in Child(resources, "presentationTable")?.Elements().Where(e => e.Name.LocalName == "presentation") ?? [])
        {
            var id = Attr(p, "id");
            if (id is null) continue;
            var labels = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var control in p.Elements())
            {
                var refId = Attr(control, "refId");
                if (refId is null) continue;
                // textBox and comboBox carry their caption in a <label> child; other controls use their text content.
                var label = Child(control, "label")?.Value ?? control.Nodes().OfType<XText>().Select(t => t.Value).FirstOrDefault() ?? control.Value;
                label = NormalizeText(label).TrimEnd(':', ' ');
                if (label.Length > 0) labels[refId] = label;
            }
            presentations[id] = labels;
        }
        return new AdmlResources { Path = path, Language = language, Strings = strings, Presentations = presentations };
    }

    private static AdmxElement? ParseElement(XElement e)
    {
        var kind = e.Name.LocalName switch
        {
            "boolean" => AdmxElementKind.Boolean,
            "decimal" => AdmxElementKind.Decimal,
            "longDecimal" => AdmxElementKind.LongDecimal,
            "text" => AdmxElementKind.Text,
            "multiText" => AdmxElementKind.MultiText,
            "enum" => AdmxElementKind.Enum,
            "list" => AdmxElementKind.List,
            _ => (AdmxElementKind?)null,
        };
        if (kind is null) return null;
        return new AdmxElement
        {
            Kind = kind.Value,
            Id = Attr(e, "id") ?? string.Empty,
            Key = Attr(e, "key")?.Trim('\\'),
            ValueName = Attr(e, "valueName"),
            Required = Bool(Attr(e, "required")),
            MinValue = Long(Attr(e, "minValue")),
            MaxValue = Long(Attr(e, "maxValue")),
            StoreAsText = Bool(Attr(e, "storeAsText")),
            Expandable = Bool(Attr(e, "expandable")),
            MaxLength = (int?)Long(Attr(e, "maxLength")),
            TrueValue = ParseValue(Child(e, "trueValue")),
            FalseValue = ParseValue(Child(e, "falseValue")),
            TrueList = ParseList(Child(e, "trueList")),
            FalseList = ParseList(Child(e, "falseList")),
            Items = e.Elements().Where(i => i.Name.LocalName == "item")
                .Select(i => new AdmxEnumItem(Attr(i, "displayName") ?? string.Empty, ParseValue(Child(i, "value")), ParseList(Child(i, "valueList"))))
                .ToList(),
            ValuePrefix = Attr(e, "valuePrefix"),
            Additive = Bool(Attr(e, "additive")),
            ExplicitValue = Bool(Attr(e, "explicitValue")),
        };
    }

    /// <summary>Parses a container such as &lt;enabledValue&gt; holding one decimal, longDecimal, string or delete element.</summary>
    private static AdmxValue? ParseValue(XElement? container)
    {
        var v = container?.Elements().FirstOrDefault();
        if (v is null) return null;
        return v.Name.LocalName switch
        {
            "decimal" => new AdmxValue(AdmxValueKind.Decimal, Attr(v, "value")),
            "longDecimal" => new AdmxValue(AdmxValueKind.LongDecimal, Attr(v, "value")),
            "string" => new AdmxValue(AdmxValueKind.String, v.Value),
            "delete" => new AdmxValue(AdmxValueKind.Delete, null),
            _ => null,
        };
    }

    private static List<AdmxListItem> ParseList(XElement? list)
    {
        if (list is null) return [];
        var defaultKey = Attr(list, "defaultKey")?.Trim('\\');
        var items = new List<AdmxListItem>();
        foreach (var item in list.Elements().Where(i => i.Name.LocalName == "item"))
        {
            var valueName = Attr(item, "valueName");
            var value = ParseValue(Child(item, "value"));
            if (valueName is null || value is null) continue;
            items.Add(new AdmxListItem(Attr(item, "key")?.Trim('\\') ?? defaultKey, valueName, value));
        }
        return items;
    }

    private static XElement? Child(XElement? parent, string localName) =>
        parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);

    private static string? Attr(XElement? element, string name) => element?.Attribute(name)?.Value;

    private static bool Bool(string? text) => string.Equals(text, "true", StringComparison.OrdinalIgnoreCase);

    private static long? Long(string? text) =>
        long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Normalizes line endings and trims; keeps paragraph breaks.</summary>
    private static string NormalizeText(string text) =>
        text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
}
