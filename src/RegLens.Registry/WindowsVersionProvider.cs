using System.Globalization;
using Microsoft.Win32;
using RegLens.Core.Abstractions;

namespace RegLens.Registry;

public sealed class WindowsVersionProvider : IWindowsVersionProvider
{
    public WindowsVersionProvider()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = key?.GetValue("CurrentBuild") as string;
            var display = key?.GetValue("DisplayVersion") as string;
            var product = key?.GetValue("ProductName") as string;
            CurrentBuild = int.TryParse(build, NumberStyles.Integer, CultureInfo.InvariantCulture, out var b) ? b : Environment.OSVersion.Version.Build;
            // ProductName reports "Windows 10" on Windows 11 for compatibility; derive the family from the build.
            var family = CurrentBuild >= 22000 ? "Windows 11" : "Windows 10";
            var edition = product?.Replace("Windows 10", string.Empty, StringComparison.Ordinal).Trim();
            DisplayVersion = $"{family} {edition} {display} (build {CurrentBuild})".Replace("  ", " ", StringComparison.Ordinal).Trim();
        }
        catch
        {
            CurrentBuild = Environment.OSVersion.Version.Build;
            DisplayVersion = $"Windows (build {CurrentBuild})";
        }
    }

    public int? CurrentBuild { get; }
    public string DisplayVersion { get; }
}
