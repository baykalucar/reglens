using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using RegLens.Core.Registry;

namespace RegLens.App.Infrastructure;

public enum ThemePreference
{
    System,
    Light,
    Dark,
}

public sealed class GeneralSettings
{
    public bool RestorePreviousLocation { get; set; } = true;
    public RegistryViewKind DefaultView { get; set; } = RegistryViewKind.Default;
    public string? LastLocation { get; set; }
    /// <summary>User interface language: null follows Windows, otherwise "en" or "tr". Applied at startup.</summary>
    public string? Language { get; set; }
}

public sealed class AppearanceSettings
{
    public ThemePreference Theme { get; set; } = ThemePreference.System;
    public double FontSize { get; set; } = 12;
    public bool InspectorVisible { get; set; } = true;
    public bool AddressBarVisible { get; set; } = true;
    public bool StatusBarVisible { get; set; } = true;
    public bool ShowDescriptionColumn { get; set; }
    public bool ShowKnowledgeColumn { get; set; }
    public bool ShowRiskColumn { get; set; }
}

public sealed class WindowSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double Width { get; set; } = 1100;
    public double Height { get; set; } = 720;
    public bool Maximized { get; set; }
    public double TreeWidth { get; set; } = 320;
    public double InspectorHeight { get; set; } = 300;
    public double NameColumnWidth { get; set; } = 220;
    public double TypeColumnWidth { get; set; } = 130;
    public double DataColumnWidth { get; set; } = 360;
}

public sealed class KnowledgeSettings
{
    /// <summary>Custom knowledge database file. Null uses the default location.</summary>
    public string? DatabasePath { get; set; }
    public List<string> AdministrativeTemplateDirectories { get; set; } = [];
    /// <summary>Preferred ADML language (for example en-US). Null follows the Windows display language.</summary>
    public string? TemplateLanguage { get; set; }
    public bool IngestTemplatesAutomatically { get; set; } = true;
}

public sealed class AiSettings
{
    /// <summary>Master switch. AI requests are impossible while disabled.</summary>
    public bool Enabled { get; set; }
    /// <summary>"Anthropic" or "OpenAICompatible".</summary>
    public string Provider { get; set; } = "Anthropic";
    /// <summary>Endpoint address. Empty uses the provider's standard endpoint (Anthropic only).</summary>
    public string Endpoint { get; set; } = string.Empty;
    public string Model { get; set; } = "claude-opus-5-5";
    public int TimeoutSeconds { get; set; } = 120;
    /// <summary>Output token limit per request. Reasoning models count their thinking against it.</summary>
    public int MaxOutputTokens { get; set; } = 16000;
    public int MaxRequestsPerDay { get; set; } = 50;
    /// <summary>Optional monthly token budget (input + output). Null means no limit.</summary>
    public long? MonthlyTokenBudget { get; set; }
    /// <summary>Allow sending the current value data when the user explicitly ticks the option per request.</summary>
    public bool AllowCurrentValueSubmission { get; set; }
}

public sealed class SecuritySettings
{
    /// <summary>Start in editing mode. Defaults to read-only.</summary>
    public bool StartWithEditingEnabled { get; set; }
    public int BackupRetentionDays { get; set; } = 90;
}

public sealed class PrivacySettings
{
    public bool KeepBrowsingHistory { get; set; } = true;
    public int LogRetentionDays { get; set; } = 14;
}

public sealed class AdvancedSettings
{
    public string LogLevel { get; set; } = "Information";
}

/// <summary>User settings. Defaults come from appsettings.json; user changes are saved to settings.json.</summary>
public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public AppearanceSettings Appearance { get; set; } = new();
    public WindowSettings Window { get; set; } = new();
    public KnowledgeSettings Knowledge { get; set; } = new();
    public AiSettings AI { get; set; } = new();
    public SecuritySettings Security { get; set; } = new();
    public PrivacySettings Privacy { get; set; } = new();
    public AdvancedSettings Advanced { get; set; } = new();
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public SettingsStore(string userSettingsFile, string defaultsFile)
    {
        UserSettingsFile = userSettingsFile;
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(defaultsFile, optional: true, reloadOnChange: false)
            .AddJsonFile(userSettingsFile, optional: true, reloadOnChange: false)
            .Build();
        Configuration = configuration;
        Current = new AppSettings();
        try
        {
            configuration.GetSection("RegLens").Bind(Current);
        }
        catch (InvalidOperationException)
        {
            Current = new AppSettings();
        }
        // Configuration binding appends to lists; remove duplicates introduced by layered files.
        Current.Knowledge.AdministrativeTemplateDirectories = Current.Knowledge.AdministrativeTemplateDirectories
            .Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (Current.Knowledge.AdministrativeTemplateDirectories.Count == 0)
        {
            Current.Knowledge.AdministrativeTemplateDirectories.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "PolicyDefinitions"));
        }
    }

    public string UserSettingsFile { get; }

    public IConfiguration Configuration { get; }

    public AppSettings Current { get; private set; }

    public event EventHandler? Saved;

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UserSettingsFile)!);
        var json = JsonSerializer.Serialize(new { RegLens = Current }, JsonOptions);
        var temp = UserSettingsFile + ".tmp";
        File.WriteAllText(temp, json);
        File.Move(temp, UserSettingsFile, overwrite: true);
        Saved?.Invoke(this, EventArgs.Empty);
    }
}
