using System.Globalization;
using RegLens.Core.Resources;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;

namespace RegLens.Core.Safety;

public sealed record RiskAssessment(RiskLevel Level, IReadOnlyList<string> Reasons)
{
    public bool RequiresStrongConfirmation => Level is RiskLevel.High or RiskLevel.Critical;
}

/// <summary>
/// Advisory, rule-based classification of the risk of modifying a registry location.
/// It considers the registry area, the operation and, when available, the knowledge record's own risk level.
/// </summary>
public static class RiskClassifier
{
    private sealed record Rule(string Prefix, RiskLevel Level, string Reason);

    // Ordered most specific first. Prefixes use full hive names and are compared case-insensitively.
    // "CurrentControlSet" rules are also applied to ControlSet00n paths by normalization below.
    private static readonly Rule[] Rules =
    [
        new(@"HKEY_LOCAL_MACHINE\SAM", RiskLevel.Critical, "Security Accounts Manager database (local accounts and credentials)."),
        new(@"HKEY_LOCAL_MACHINE\SECURITY", RiskLevel.Critical, "Local security authority policy and secrets."),
        new(@"HKEY_LOCAL_MACHINE\BCD00000000", RiskLevel.Critical, "Boot Configuration Data store; errors can prevent Windows from starting."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\Select", RiskLevel.Critical, "Selects the control set used at boot."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Lsa", RiskLevel.Critical, "Authentication and credential protection configuration."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\SafeBoot", RiskLevel.Critical, "Defines which drivers and services load in Safe Mode."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Session Manager", RiskLevel.Critical, "Session Manager configuration used during system startup."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", RiskLevel.Critical, "Sign-in process configuration; errors can prevent users from signing in."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control\Class", RiskLevel.High, "Device class and driver configuration."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services", RiskLevel.High, "Service and device driver configuration."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Enum", RiskLevel.High, "Plug and Play device enumeration data."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Control", RiskLevel.High, "System-wide control parameters used during startup."),
        new(@"HKEY_LOCAL_MACHINE\SYSTEM", RiskLevel.High, "System hive used to start Windows."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options", RiskLevel.High, "Can change how executables are launched (security relevant)."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList", RiskLevel.High, "User profile locations; errors can cause temporary profiles."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies", RiskLevel.High, "Machine policy settings, normally managed by Group Policy."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies", RiskLevel.High, "Machine policy settings, normally managed by Group Policy."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Defender", RiskLevel.High, "Microsoft Defender configuration."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Cryptography", RiskLevel.High, "Cryptographic configuration."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Run", RiskLevel.Medium, "Startup programs for all users (security relevant persistence location)."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", RiskLevel.Medium, "Installed application registration used by Settings and Control Panel."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes", RiskLevel.Medium, "Machine-wide file associations and COM registration."),
        new(@"HKEY_LOCAL_MACHINE\SOFTWARE", RiskLevel.Medium, "Machine-wide software configuration."),
        new(@"HKEY_LOCAL_MACHINE\HARDWARE", RiskLevel.Medium, "Volatile hardware description rebuilt at every startup."),
        new(@"HKEY_LOCAL_MACHINE", RiskLevel.High, "Machine-wide configuration."),
        new(@"HKEY_CLASSES_ROOT\CLSID", RiskLevel.High, "COM class registration used by Windows and applications."),
        new(@"HKEY_CLASSES_ROOT", RiskLevel.Medium, "File associations and COM registration (merged machine and user view)."),
        new(@"HKEY_CURRENT_USER\Software\Policies", RiskLevel.Medium, "User policy settings, normally managed by Group Policy."),
        new(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Policies", RiskLevel.Medium, "User policy settings, normally managed by Group Policy."),
        new(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run", RiskLevel.Medium, "Startup programs for the current user (security relevant persistence location)."),
        new(@"HKEY_CURRENT_USER\Software\Classes", RiskLevel.Medium, "Per-user file associations and COM registration."),
        new(@"HKEY_CURRENT_USER\Environment", RiskLevel.Medium, "User environment variables used by applications."),
        new(@"HKEY_CURRENT_USER", RiskLevel.Low, "Settings of the current user only."),
        new(@"HKEY_USERS", RiskLevel.Medium, "Settings of loaded user profiles, possibly including other users."),
        new(@"HKEY_CURRENT_CONFIG", RiskLevel.Medium, "Current hardware profile."),
    ];

    public static RiskAssessment Classify(RegistryPath path, RegistryOperationKind? operation = null, RiskLevel knowledgeRisk = RiskLevel.Unknown)
    {
        var reasons = new List<string>();
        var normalized = NormalizeControlSet(path.FullPath);
        var level = RiskLevel.Unknown;

        foreach (var rule in Rules)
        {
            if (normalized.Equals(rule.Prefix, StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith(rule.Prefix + "\\", StringComparison.OrdinalIgnoreCase))
            {
                level = rule.Level;
                reasons.Add(rule.Reason);
                break;
            }
        }

        if (knowledgeRisk > level)
        {
            level = knowledgeRisk;
            reasons.Add(string.Format(CultureInfo.CurrentCulture, Strings.TheKnowledgeBaseRatesThisEntry_5d88Format, knowledgeRisk.DisplayName()));
        }

        if (operation is RegistryOperationKind.DeleteKey or RegistryOperationKind.RenameKey)
        {
            if (path.Depth <= 1)
            {
                level = RiskLevel.Critical;
                reasons.Add(Strings.TheOperationAffectsATopLevel_6e0a);
            }
            else if (level is RiskLevel.Low or RiskLevel.Unknown)
            {
                level = level == RiskLevel.Unknown ? RiskLevel.Medium : Raise(level);
                reasons.Add(Strings.DeletingOrRenamingAKeyAffects_3e50);
            }
            else
            {
                level = Raise(level);
                reasons.Add(Strings.DeletingOrRenamingAKeyAffects_3e50);
            }
        }

        if (level == RiskLevel.Unknown) reasons.Add(Strings.NoRiskRuleMatchesThisLocation);
        return new RiskAssessment(level, reasons);
    }

    private static RiskLevel Raise(RiskLevel level) => level >= RiskLevel.Critical ? RiskLevel.Critical : level + 1;

    /// <summary>Maps <c>SYSTEM\ControlSet00n</c> to <c>SYSTEM\CurrentControlSet</c> for rule evaluation.</summary>
    public static string NormalizeControlSet(string fullPath)
    {
        const string prefix = @"HKEY_LOCAL_MACHINE\SYSTEM\ControlSet";
        if (fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && fullPath.Length >= prefix.Length + 3 &&
            char.IsDigit(fullPath[prefix.Length]) && char.IsDigit(fullPath[prefix.Length + 1]) && char.IsDigit(fullPath[prefix.Length + 2]))
        {
            return @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet" + fullPath[(prefix.Length + 3)..];
        }
        return fullPath;
    }
}
