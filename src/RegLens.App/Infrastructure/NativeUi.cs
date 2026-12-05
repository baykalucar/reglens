using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace RegLens.App.Infrastructure;

/// <summary>Shell stock icons (SHGetStockIconInfo) so that folders look exactly like the system's.</summary>
public static partial class StockIcons
{
    // SHSTOCKICONID values from shellapi.h.
    private const int SIID_FOLDER = 3;
    private const int SIID_FOLDEROPEN = 4;
    private const int SIID_DESKTOPPC = 94;
    private const int SIID_SHIELD = 77;

    private const uint SHGSI_ICON = 0x000000100;
    private const uint SHGSI_SMALLICON = 0x000000001;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szPath;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetStockIconInfo(int siid, uint uFlags, ref SHSTOCKICONINFO psii);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly Dictionary<int, ImageSource?> Cache = [];

    public static ImageSource? Folder => Get(SIID_FOLDER);
    public static ImageSource? FolderOpen => Get(SIID_FOLDEROPEN);
    public static ImageSource? Computer => Get(SIID_DESKTOPPC);
    public static ImageSource? Shield => Get(SIID_SHIELD);

    private static ImageSource? Get(int id)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(id, out var cached)) return cached;
            ImageSource? image = null;
            try
            {
                var info = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
                if (SHGetStockIconInfo(id, SHGSI_ICON | SHGSI_SMALLICON, ref info) == 0 && info.hIcon != IntPtr.Zero)
                {
                    try
                    {
                        var source = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        source.Freeze();
                        image = source;
                    }
                    finally
                    {
                        DestroyIcon(info.hIcon);
                    }
                }
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException)
            {
                image = null;
            }
            Cache[id] = image;
            return image;
        }
    }
}

public static class WindowChrome
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>Matches the title bar to the theme (supported on Windows 10 20H1 and later; ignored elsewhere).</summary>
    public static void ApplyTitleBarTheme(Window window, bool dark)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var value = dark ? 1 : 0;
        try
        {
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        }
        catch (DllNotFoundException)
        {
        }
    }
}

public static class Elevation
{
    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>Starts a new elevated instance. Returns false if the user declined the UAC prompt.</summary>
    public static bool RestartElevated(string? startPath)
    {
        var exe = Environment.ProcessPath;
        if (exe is null) return false;
        var info = new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" };
        if (!string.IsNullOrEmpty(startPath)) info.ArgumentList.Add("--path=" + startPath);
        try
        {
            Process.Start(info);
            return true;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false; // ERROR_CANCELLED: the user declined elevation.
        }
    }
}

public static class ShellLauncher
{
    /// <summary>Opens an http(s) URL in the default browser. Any other scheme is refused.</summary>
    public static bool OpenUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)) return false;
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
        return true;
    }

    /// <summary>Opens a local folder in File Explorer.</summary>
    public static void OpenFolder(string path)
    {
        if (!Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { path }, UseShellExecute = false });
    }

    /// <summary>Shows a local file in File Explorer.</summary>
    public static void RevealFile(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", path }, UseShellExecute = false });
    }
}
