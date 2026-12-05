using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Documentation;

/// <summary>Cross-file lookups: categories and supportedOn definitions are often declared in another ADMX file.</summary>
public sealed class AdmxContext
{
    private readonly Dictionary<string, (AdmxCategory Category, AdmxFile File, AdmlResources Adml)> _categories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _supportedOn = new(StringComparer.OrdinalIgnoreCase);

    public void Add(AdmxFile file, AdmlResources adml)
    {
        foreach (var c in file.Categories) _categories[file.TargetNamespace + ":" + c.Name] = (c, file, adml);
        foreach (var d in file.SupportedOn)
        {
            var text = adml.ResolveString(d.DisplayNameRef);
            if (!string.IsNullOrWhiteSpace(text)) _supportedOn[file.TargetNamespace + ":" + d.Name] = text;
        }
    }

    /// <summary>"Windows Components > Windows Update > ..." or null when the category is unknown.</summary>
    public string? CategoryPath(AdmxFile file, string? categoryRef)
    {
        if (string.IsNullOrEmpty(categoryRef)) return null;
        var names = new List<string>();
        var key = file.QualifyReference(categoryRef);
        for (var depth = 0; depth < 16 && _categories.TryGetValue(key, out var entry); depth++)
        {
            names.Add(entry.Adml.ResolveString(entry.Category.DisplayNameRef) ?? entry.Category.Name);
            if (entry.Category.ParentRef is null) break;
            key = entry.File.QualifyReference(entry.Category.ParentRef);
        }
        if (names.Count == 0) return null;
        names.Reverse();
        return string.Join(" > ", names);
    }

    public string? SupportedOnText(AdmxFile file, string? supportedRef) =>
        string.IsNullOrEmpty(supportedRef) ? null : _supportedOn.GetValueOrDefault(file.QualifyReference(supportedRef));
}

/// <summary>
/// Converts administrative template policies into knowledge records. Only information present in the template is
/// used: when a template does not state the data written for a state, RegLens says so instead of assuming 1 and 0.
/// </summary>
public static class AdmxKnowledgeGenerator
{
    /// <summary>Increment when generation changes so that existing ingestion results are regenerated.</summary>
    public const int GeneratorVersion = 1;

    private const int MaxText = 8000;

    public static List<KnowledgeRecord> Generate(AdmxFile file, AdmlResources adml, AdmxContext context, DateTimeOffset? fileTimeUtc = null)
    {
        var records = new Dictionary<string, KnowledgeRecord>(StringComparer.OrdinalIgnoreCase);
        var keyUsage = new Dictionary<string, (RegistryPath Path, string Config, SortedSet<string> Policies, SortedSet<string> Values)>(StringComparer.OrdinalIgnoreCase);
        var isMicrosoft = file.TargetNamespace.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase);

        foreach (var policy in file.Policies)
        {
            var hives = policy.Class switch
            {
                AdmxPolicyClass.User => new[] { RegistryHive.CurrentUser },
                AdmxPolicyClass.Both => [RegistryHive.LocalMachine, RegistryHive.CurrentUser],
                _ => [RegistryHive.LocalMachine],
            };
            var policyName = Clean(adml.ResolveString(policy.DisplayNameRef)) ?? policy.Name;
            var explain = Truncate(Clean(adml.ResolveString(policy.ExplainTextRef)));
            var category = context.CategoryPath(file, policy.ParentCategoryRef);
            var supported = context.SupportedOnText(file, policy.SupportedOnRef);

            foreach (var hive in hives)
            {
                var config = hive == RegistryHive.LocalMachine ? "Computer Configuration" : "User Configuration";
                var gpPath = string.Join(" > ", new[] { config, "Administrative Templates", category, policyName }.Where(s => !string.IsNullOrEmpty(s)));
                var info = new PolicyInfo(file, adml, policy, hive, policyName, explain, category, supported, gpPath, isMicrosoft, fileTimeUtc);

                // The policy's own value.
                if (!string.IsNullOrEmpty(policy.ValueName) && KeyPath(hive, policy.Key) is { } mainKey)
                {
                    var record = GetValueRecord(records, info, mainKey, policy.ValueName, "value");
                    record.Title ??= policyName;
                    record.ShortDescription ??= $"Stores the state of the Group Policy setting \"{policyName}\".";
                    AddState(record, policy.EnabledValue, "Policy enabled");
                    AddState(record, policy.DisabledValue, "Policy disabled");
                    if (policy.EnabledValue is null && policy.DisabledValue is null)
                        AppendConstraint(record, "The template does not state the data written when the policy is enabled or disabled.");
                    if (record.SupportedValues.Count > 0) record.Interpretation = ValueInterpretation.Enumeration;
                    Track(keyUsage, mainKey, config, policyName, policy.ValueName);
                }

                AddList(records, keyUsage, info, policy.EnabledList, "Written when the policy is enabled");
                AddList(records, keyUsage, info, policy.DisabledList, "Written when the policy is disabled");

                foreach (var element in policy.Elements)
                {
                    var label = Clean(adml.ResolveLabel(policy.PresentationRef, element.Id)) ?? element.Id;
                    AddElement(records, keyUsage, info, element, label);
                }

                if (policy.ValueName is null && policy.Elements.Count == 0 && policy.EnabledList.Count == 0 && KeyPath(hive, policy.Key) is { } bareKey)
                    Track(keyUsage, bareKey, config, policyName, null);
            }
        }

        // One key record per policy key in this file.
        foreach (var (_, usage) in keyUsage)
        {
            var id = MakeId(file.FileName, "key", usage.Path.FullPath, null);
            var policies = usage.Policies.ToList();
            var key = new RegistryKeyKnowledge
            {
                Id = id,
                Target = new KnowledgeTarget { Path = usage.Path.FullPath },
                Title = "Group Policy registry key",
                ShortDescription = policies.Count == 1
                    ? $"Written by the administrative template policy \"{policies[0]}\" ({file.FileName}.admx)."
                    : $"Written by {policies.Count} administrative template policies in {file.FileName}.admx.",
                PlainLanguageDescription = Truncate("Policies that write to this key:\n" + string.Join("\n", policies.Select(p => "• " + p))),
                CommonValues = usage.Values.ToList(),
                Scope = usage.Config == "Computer Configuration" ? "Machine (Computer Configuration policy)" : "Current user (User Configuration policy)",
                Purpose = "Group Policy and MDM store administrative settings under policy keys. Components read them to enforce the configured behavior.",
                ModificationImpact = "Values under this key are normally managed by Group Policy or MDM. Direct changes can be overwritten at the next policy refresh.",
                DeletionImpact = "Removing policy values returns the affected settings to Not Configured unless a policy writes them again.",
            };
            FillCommon(key, file, usage.Config, null, null, null, isMicrosoft, fileTimeUtc, policyName: null);
            records[id] = key;
        }

        foreach (var r in records.Values) VerificationRules.Apply(r);
        return records.Values.ToList();
    }

    private sealed record PolicyInfo(AdmxFile File, AdmlResources Adml, AdmxPolicy Policy, RegistryHive Hive, string PolicyName, string? Explain, string? Category,
        string? Supported, string GpPath, bool IsMicrosoft, DateTimeOffset? FileTime)
    {
        public string Config => Hive == RegistryHive.LocalMachine ? "Computer Configuration" : "User Configuration";
    }

    private static void AddElement(Dictionary<string, KnowledgeRecord> records, Dictionary<string, (RegistryPath, string, SortedSet<string>, SortedSet<string>)> keyUsage,
        PolicyInfo info, AdmxElement element, string label)
    {
        var keyText = element.Key ?? info.Policy.Key;
        if (KeyPath(info.Hive, keyText) is not { } keyPath) return;

        if (element.Kind == AdmxElementKind.List)
        {
            var id = MakeId(info.File.FileName, info.Policy.Name + "." + element.Id, keyPath.FullPath, null);
            var details = new List<string>();
            if (element.ValuePrefix is not null) details.Add($"Value names start with the prefix \"{element.ValuePrefix}\" (template attribute valuePrefix).");
            if (element.ExplicitValue) details.Add("The administrator enters both value names and data (template attribute explicitValue).");
            if (element.Additive) details.Add("Entries are added to existing values instead of replacing them (template attribute additive).");
            if (element.Expandable) details.Add("Entries are stored as REG_EXPAND_SZ.");
            var list = new RegistryKeyKnowledge
            {
                Id = id,
                Target = new KnowledgeTarget { Path = keyPath.FullPath },
                Title = $"{info.PolicyName}: {label}",
                ShortDescription = $"Holds the list \"{label}\" of the Group Policy setting \"{info.PolicyName}\".",
                PlainLanguageDescription = info.Explain,
                TechnicalDescription = details.Count == 0 ? null : string.Join(" ", details),
            };
            FillCommon(list, info.File, info.Config, info.Category, info.Supported, info.GpPath, info.IsMicrosoft, info.FileTime, info.PolicyName);
            list.ModificationImpact = PolicyModificationImpact(info.PolicyName);
            records[id] = list;
            Track(keyUsage, keyPath, info.Config, info.PolicyName, null);
            return;
        }

        if (string.IsNullOrEmpty(element.ValueName)) return;
        var record = GetValueRecord(records, info, keyPath, element.ValueName, element.Id);
        record.Title ??= $"{info.PolicyName}: {label}";
        record.ShortDescription ??= $"Option \"{label}\" of the Group Policy setting \"{info.PolicyName}\".";
        Track(keyUsage, keyPath, info.Config, info.PolicyName, element.ValueName);

        switch (element.Kind)
        {
            case AdmxElementKind.Boolean:
                record.Interpretation = ValueInterpretation.Boolean;
                AddState(record, element.TrueValue, $"\"{label}\" selected");
                AddState(record, element.FalseValue, $"\"{label}\" not selected");
                if (element.TrueValue is null && element.FalseValue is null)
                    AppendConstraint(record, "The template does not state the data written when this option is selected or cleared.");
                AddList(records, keyUsage, info, element.TrueList, $"Written when \"{label}\" is selected");
                AddList(records, keyUsage, info, element.FalseList, $"Written when \"{label}\" is not selected");
                break;
            case AdmxElementKind.Decimal:
            case AdmxElementKind.LongDecimal:
                record.Interpretation = element.MinValue is not null || element.MaxValue is not null ? ValueInterpretation.IntegerRange : ValueInterpretation.Number;
                record.MinValue = element.MinValue;
                record.MaxValue = element.MaxValue;
                AddType(record, element.Kind == AdmxElementKind.LongDecimal ? "REG_QWORD" : element.StoreAsText ? "REG_SZ" : "REG_DWORD");
                if (element.StoreAsText) AppendConstraint(record, "The number is stored as text (template attribute storeAsText).");
                break;
            case AdmxElementKind.Text:
                record.Interpretation = element.Expandable ? ValueInterpretation.EnvironmentPath : ValueInterpretation.FreeFormString;
                AddType(record, element.Expandable ? "REG_EXPAND_SZ" : "REG_SZ");
                if (element.MaxLength is { } max) AppendConstraint(record, string.Create(CultureInfo.InvariantCulture, $"At most {max} characters."));
                break;
            case AdmxElementKind.MultiText:
                record.Interpretation = ValueInterpretation.MultiString;
                AddType(record, "REG_MULTI_SZ");
                break;
            case AdmxElementKind.Enum:
                record.Interpretation = ValueInterpretation.Enumeration;
                foreach (var item in element.Items)
                {
                    var itemName = Clean(info.Adml.ResolveString(item.DisplayNameRef)) ?? "(unnamed option)";
                    if (item.Value is not null) AddState(record, item.Value, itemName);
                    AddList(records, keyUsage, info, item.ValueList, $"Written when \"{itemName}\" is selected for \"{label}\"");
                }
                break;
        }
        if (element.Required) AppendConstraint(record, "Required when the policy is enabled.");
    }

    private static void AddList(Dictionary<string, KnowledgeRecord> records, Dictionary<string, (RegistryPath, string, SortedSet<string>, SortedSet<string>)> keyUsage,
        PolicyInfo info, IReadOnlyList<AdmxListItem> items, string meaning)
    {
        foreach (var item in items)
        {
            if (KeyPath(info.Hive, item.Key ?? info.Policy.Key) is not { } keyPath) continue;
            var record = GetValueRecord(records, info, keyPath, item.ValueName, "list");
            record.Title ??= info.PolicyName;
            record.ShortDescription ??= $"Set by the Group Policy setting \"{info.PolicyName}\".";
            AddState(record, item.Value, meaning);
            Track(keyUsage, keyPath, info.Config, info.PolicyName, item.ValueName);
        }
    }

    private static RegistryValueKnowledge GetValueRecord(Dictionary<string, KnowledgeRecord> records, PolicyInfo info, RegistryPath key, string valueName, string part)
    {
        var id = MakeId(info.File.FileName, info.Policy.Name, key.FullPath, valueName);
        if (records.TryGetValue(id, out var existing) && existing is RegistryValueKnowledge v) return v;
        var record = new RegistryValueKnowledge
        {
            Id = id,
            Target = new KnowledgeTarget { Path = key.FullPath, ValueName = valueName },
            PlainLanguageDescription = info.Explain,
            ModificationImpact = PolicyModificationImpact(info.PolicyName),
            DeletionImpact = "Deleting the value returns this part of the policy to Not Configured, unless a policy writes it again.",
            AbsentBehavior = "Policy not configured: the component uses its own default behavior.",
        };
        FillCommon(record, info.File, info.Config, info.Category, info.Supported, info.GpPath, info.IsMicrosoft, info.FileTime, info.PolicyName);
        records[id] = record;
        return record;
    }

    private static string PolicyModificationImpact(string policyName) =>
        $"Equivalent to configuring the Group Policy setting \"{policyName}\". If the setting is managed by Group Policy or MDM, a direct change can be overwritten at the next policy refresh.";

    private static void FillCommon(KnowledgeRecord record, AdmxFile file, string config, string? category, string? supported, string? gpPath,
        bool isMicrosoft, DateTimeOffset? fileTime, string? policyName)
    {
        record.Origin = KnowledgeOrigin.AdministrativeTemplate;
        record.Provenance = ProvenanceFor(file.Path);
        record.Category = category is null ? "Group Policy" : "Group Policy > " + category;
        record.Owner = isMicrosoft ? "Microsoft Windows (Group Policy)" : file.TargetNamespace;
        record.Scope ??= config == "Computer Configuration" ? "Machine (Computer Configuration policy)" : "Current user (User Configuration policy)";
        record.Technical.GroupPolicy = gpPath;
        record.Technical.RequiredPermissions = config == "Computer Configuration"
            ? "Administrators can write machine policy keys; standard users can read them."
            : null;
        record.Compatibility.WindowsVersions = supported;
        record.Sources =
        [
            new KnowledgeSource
            {
                Title = policyName is null ? $"Administrative template {file.FileName}.admx" : $"\"{policyName}\" in {file.FileName}.admx",
                Publisher = isMicrosoft ? "Microsoft" : null,
                Authority = isMicrosoft ? SourceAuthority.Official : SourceAuthority.Vendor,
                LocalReference = file.Path,
                Section = gpPath,
                AcquiredOn = fileTime,
            },
        ];
        record.Verification = new KnowledgeVerification
        {
            Status = VerificationStatus.Verified,
            Notes = "Derived automatically from the administrative template installed on this computer. It describes the registry data the policy writes; it does not cover other uses of the value.",
        };
        record.CreatedUtc = record.UpdatedUtc = DateTimeOffset.UtcNow;
    }

    public static string ProvenanceFor(string admxPath) => "admx:" + Path.GetFullPath(admxPath).ToUpperInvariant();

    private static void AddState(RegistryValueKnowledge record, AdmxValue? value, string meaning)
    {
        if (value is null) return;
        if (value.Kind == AdmxValueKind.Delete)
        {
            AppendConstraint(record, $"{meaning}: the value is deleted.");
            return;
        }
        if (string.IsNullOrEmpty(value.Text))
        {
            AppendConstraint(record, $"{meaning}: an empty string is written.");
            AddType(record, value.RegistryType);
            return;
        }
        AddType(record, value.RegistryType);
        var existing = record.SupportedValues.FirstOrDefault(s => string.Equals(s.Value, value.Text, StringComparison.OrdinalIgnoreCase));
        if (existing is null) record.SupportedValues.Add(new SupportedValueDefinition { Value = value.Text, Meaning = meaning });
        else if (!existing.Meaning.Contains(meaning, StringComparison.Ordinal)) existing.Meaning += "; " + meaning;
    }

    private static void AddType(RegistryValueKnowledge record, string type)
    {
        if (type.Length > 0 && !record.Target.ValueTypes.Contains(type, StringComparer.OrdinalIgnoreCase)) record.Target.ValueTypes.Add(type);
    }

    private static void AppendConstraint(RegistryValueKnowledge record, string text)
    {
        if (record.Constraints?.Contains(text, StringComparison.Ordinal) == true) return;
        record.Constraints = record.Constraints is null ? text : record.Constraints + " " + text;
    }

    private static void Track(Dictionary<string, (RegistryPath Path, string Config, SortedSet<string> Policies, SortedSet<string> Values)> usage,
        RegistryPath key, string config, string policyName, string? valueName)
    {
        if (!usage.TryGetValue(key.FullPath, out var entry))
        {
            entry = (key, config, new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase), new SortedSet<string>(StringComparer.OrdinalIgnoreCase));
            usage[key.FullPath] = entry;
        }
        entry.Policies.Add(policyName);
        if (!string.IsNullOrEmpty(valueName)) entry.Values.Add(valueName);
    }

    private static RegistryPath? KeyPath(RegistryHive hive, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        return RegistryPath.TryParse(hive.FullName() + "\\" + key.Trim('\\'), out var path, out _) ? path : null;
    }

    /// <summary>Readable, unique identifier within the validator's character set and length limit.</summary>
    private static string MakeId(string file, string policy, string keyPath, string? valueName)
    {
        var raw = $"{file}|{policy}|{keyPath}|{valueName}".ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)))[..10].ToLowerInvariant();
        var readable = $"admx:{Sanitize(file, 30)}:{Sanitize(policy, 50)}:{Sanitize(valueName ?? "key", 40)}";
        return readable + ":" + hash;
    }

    private static string Sanitize(string text, int max)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max));
        foreach (var c in text)
        {
            if (sb.Length >= max) break;
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? char.ToLowerInvariant(c) : '-');
        }
        return sb.Length == 0 ? "x" : sb.ToString();
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static string? Truncate(string? text) => text is null || text.Length <= MaxText ? text : text[..(MaxText - 1)] + "…";
}
