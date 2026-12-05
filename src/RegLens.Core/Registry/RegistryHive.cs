namespace RegLens.Core.Registry;

/// <summary>The predefined registry root keys that RegLens exposes.</summary>
public enum RegistryHive
{
    ClassesRoot,
    CurrentUser,
    LocalMachine,
    Users,
    CurrentConfig,
}

public static class RegistryHiveInfo
{
    public static readonly IReadOnlyList<RegistryHive> All =
    [
        RegistryHive.ClassesRoot,
        RegistryHive.CurrentUser,
        RegistryHive.LocalMachine,
        RegistryHive.Users,
        RegistryHive.CurrentConfig,
    ];

    public static string FullName(this RegistryHive hive) => hive switch
    {
        RegistryHive.ClassesRoot => "HKEY_CLASSES_ROOT",
        RegistryHive.CurrentUser => "HKEY_CURRENT_USER",
        RegistryHive.LocalMachine => "HKEY_LOCAL_MACHINE",
        RegistryHive.Users => "HKEY_USERS",
        RegistryHive.CurrentConfig => "HKEY_CURRENT_CONFIG",
        _ => throw new ArgumentOutOfRangeException(nameof(hive)),
    };

    public static string ShortName(this RegistryHive hive) => hive switch
    {
        RegistryHive.ClassesRoot => "HKCR",
        RegistryHive.CurrentUser => "HKCU",
        RegistryHive.LocalMachine => "HKLM",
        RegistryHive.Users => "HKU",
        RegistryHive.CurrentConfig => "HKCC",
        _ => throw new ArgumentOutOfRangeException(nameof(hive)),
    };

    public static bool TryParse(string text, out RegistryHive hive)
    {
        switch (text.Trim().ToUpperInvariant())
        {
            case "HKEY_CLASSES_ROOT": case "HKCR": hive = RegistryHive.ClassesRoot; return true;
            case "HKEY_CURRENT_USER": case "HKCU": hive = RegistryHive.CurrentUser; return true;
            case "HKEY_LOCAL_MACHINE": case "HKLM": hive = RegistryHive.LocalMachine; return true;
            case "HKEY_USERS": case "HKU": hive = RegistryHive.Users; return true;
            case "HKEY_CURRENT_CONFIG": case "HKCC": hive = RegistryHive.CurrentConfig; return true;
            default: hive = default; return false;
        }
    }
}
