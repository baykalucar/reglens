using System.Windows;
using Microsoft.Win32;

namespace RegLens.App.Infrastructure;

/// <summary>Switches between the light, dark and high-contrast color dictionaries and keeps title bars in sync.</summary>
public sealed class ThemeManager
{
    private readonly Application _app;
    private ResourceDictionary? _current;
    private ThemePreference _preference = ThemePreference.System;

    public ThemeManager(Application app)
    {
        _app = app;
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.Accessibility)
                _app.Dispatcher.BeginInvoke(() => Apply(_preference));
        };
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) _app.Dispatcher.BeginInvoke(() => Apply(_preference));
        };
    }

    public bool IsDark { get; private set; }

    public bool IsHighContrast { get; private set; }

    public event EventHandler? ThemeChanged;

    public void Apply(ThemePreference preference)
    {
        _preference = preference;
        IsHighContrast = SystemParameters.HighContrast;
        IsDark = !IsHighContrast && preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => SystemUsesDarkTheme(),
        };

        var name = IsHighContrast ? "HighContrast" : IsDark ? "Dark" : "Light";
        var dictionary = new ResourceDictionary { Source = new Uri($"pack://application:,,,/RegLens;component/Themes/{name}.xaml", UriKind.Absolute) };
        var merged = _app.Resources.MergedDictionaries;
        if (_current is not null) merged.Remove(_current);
        merged.Insert(0, dictionary);
        _current = dictionary;

        foreach (Window window in _app.Windows) WindowChrome.ApplyTitleBarTheme(window, IsDark);
        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Reads the documented personalization setting used by Windows apps (AppsUseLightTheme).</summary>
    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Applies the title bar theme to a window once its handle exists.</summary>
    public void Attach(Window window)
    {
        window.SourceInitialized += (_, _) => WindowChrome.ApplyTitleBarTheme(window, IsDark);
    }
}
