using RegLens.Core.Resources;
namespace RegLens.Core.Registry;

/// <summary>
/// Registry view used to open keys. On 64-bit Windows, <see cref="Registry32"/> exposes the
/// WOW64 redirected view used by 32-bit applications.
/// </summary>
public enum RegistryViewKind
{
    /// <summary>Native view of the operating system (64-bit on 64-bit Windows).</summary>
    Default = 0,
    Registry64 = 1,
    Registry32 = 2,
}

public static class RegistryViewKindExtensions
{
    public static string DisplayName(this RegistryViewKind view) => view switch
    {
        RegistryViewKind.Registry32 => Strings.View32Bit,
        RegistryViewKind.Registry64 => Strings.View64Bit,
        _ => Environment.Is64BitOperatingSystem ? Strings.View64Bit : Strings.View32Bit,
    };

    /// <summary>Resolves <see cref="RegistryViewKind.Default"/> to the concrete native view.</summary>
    public static RegistryViewKind Normalize(this RegistryViewKind view) =>
        view == RegistryViewKind.Default
            ? (Environment.Is64BitOperatingSystem ? RegistryViewKind.Registry64 : RegistryViewKind.Registry32)
            : view;
}
