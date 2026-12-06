using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using RegLens.App.Infrastructure;
using RegLens.App.Resources;
using RegLens.App.Services;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Core.Registry;
using RegLens.Knowledge;
using RegLens.Persistence;

namespace RegLens.App.ViewModels;

public sealed record Choice<T>(T Value, string Name);

/// <summary>Services used by the Settings window.</summary>
public sealed class SettingsServices(
    SettingsStore settings,
    ThemeManager theme,
    KnowledgeRepository knowledge,
    UserDataRepository userData,
    KnowledgePackageService packages,
    AppPaths paths,
    IWindowsVersionProvider version,
    AiResearchServices ai,
    IDialogService dialogs)
{
    public SettingsStore Settings { get; } = settings;
    public ThemeManager Theme { get; } = theme;
    public KnowledgeRepository Knowledge { get; } = knowledge;
    public UserDataRepository UserData { get; } = userData;
    public KnowledgePackageService Packages { get; } = packages;
    public AppPaths Paths { get; } = paths;
    public IWindowsVersionProvider Version { get; } = version;
    public AiResearchServices Ai { get; } = ai;
    public IDialogService Dialogs { get; } = dialogs;
}

/// <summary>
/// All settings categories. Values are edited as a draft and applied on OK; actions (package import/export,
/// maintenance) run immediately and say so.
/// </summary>
public sealed class SettingsViewModel : ObservableObject
{
    private static string PackageFilter => Strings.RegLensKnowledgePackagesJsonJsonAll_51f8;

    private readonly SettingsServices _s;
    private readonly Func<Task> _knowledgeChanged;
    private bool _restoreLocation;
    private RegistryViewKind _defaultView;
    private ThemePreference _theme;
    private double _textSize;
    private string _language = string.Empty;
    private string _templateLanguage;
    private bool _ingestAutomatically;
    private string? _selectedDirectory;
    private bool _startWithEditing;
    private string _backupRetention;
    private bool _keepHistory;
    private string _logRetention;
    private string _logLevel;
    private string? _error;
    private string _status = string.Empty;

    public SettingsViewModel(SettingsServices services, Func<Task> knowledgeChanged)
    {
        _s = services;
        _knowledgeChanged = knowledgeChanged;
        var c = services.Settings.Current;
        _restoreLocation = c.General.RestorePreviousLocation;
        _defaultView = c.General.DefaultView;
        _theme = c.Appearance.Theme;
        _textSize = ThemeManager.NormalizeTextSize(c.Appearance.FontSize);
        _language = UiLanguage.Normalize(c.General.Language) ?? string.Empty;
        TemplateDirectories = new ObservableCollection<string>(c.Knowledge.AdministrativeTemplateDirectories);
        _templateLanguage = c.Knowledge.TemplateLanguage ?? string.Empty;
        _ingestAutomatically = c.Knowledge.IngestTemplatesAutomatically;
        _startWithEditing = c.Security.StartWithEditingEnabled;
        _backupRetention = c.Security.BackupRetentionDays.ToString(CultureInfo.CurrentCulture);
        _keepHistory = c.Privacy.KeepBrowsingHistory;
        _logRetention = c.Privacy.LogRetentionDays.ToString(CultureInfo.CurrentCulture);
        _logLevel = c.Advanced.LogLevel;

        AddDirectoryCommand = new RelayCommand(AddDirectory);
        RemoveDirectoryCommand = new RelayCommand(() => { if (_selectedDirectory is { } d) TemplateDirectories.Remove(d); }, () => _selectedDirectory is not null);
        ImportPackageCommand = new AsyncRelayCommand(ImportPackageAsync, onError: Report);
        ExportPackageCommand = new RelayCommand(p => ExportPackage(p as string == "all"));
        ConfigureAiCommand = new RelayCommand(() => { _s.Dialogs.EditAiSettings(new AiSettingsViewModel(_s.Ai)); OnPropertyChanged(nameof(AiSummary)); });
        ClearHistoryCommand = new RelayCommand(() => { _s.UserData.ClearHistory(); Status = Strings.BrowsingHistoryCleared; });
        OpenFolderCommand = new RelayCommand(p => OpenFolder(p as string));
        CopyDiagnosticsCommand = new RelayCommand(() => { Clipboard.SetText(Diagnostics); Status = Strings.DiagnosticsCopiedToTheClipboard; });
        CompactCommand = new AsyncRelayCommand(CompactAsync, onError: Report);
        DeleteAiKnowledgeCommand = new AsyncRelayCommand(DeleteAiKnowledgeAsync, onError: Report);
        RefreshDiagnostics();
    }

    // ------------------------------------------------------------ General

    public IReadOnlyList<Choice<RegistryViewKind>> Views { get; } =
    [
        new(RegistryViewKind.Default, Strings.Native64BitOn64Bit_4e32),
        new(RegistryViewKind.Registry32, Strings.N32BitWOW6432Node),
    ];

    public IReadOnlyList<Choice<ThemePreference>> Themes { get; } =
        [new(ThemePreference.System, Strings.UseWindowsSetting), new(ThemePreference.Light, Strings.Light2), new(ThemePreference.Dark, Strings.Dark2)];

    public bool RestorePreviousLocation { get => _restoreLocation; set => Set(ref _restoreLocation, value); }
    public RegistryViewKind DefaultView { get => _defaultView; set => Set(ref _defaultView, value); }
    public ThemePreference Theme { get => _theme; set => Set(ref _theme, value); }

    public IReadOnlyList<Choice<double>> TextSizes { get; } =
        [new(12, Strings.N9PtWindowsDefault), new(13, Strings.N10Pt), new(14, Strings.N105Pt), new(16, Strings.N12Pt)];

    public double TextSize { get => _textSize; set => Set(ref _textSize, value); }

    /// <summary>Language names are shown in their own language so they can be found in any user interface language.</summary>
    public IReadOnlyList<Choice<string>> Languages { get; } =
        [new(string.Empty, Strings.UseWindowsLanguage), new("en", "English"), new("tr", "Türkçe")];

    public string Language { get => _language; set => Set(ref _language, value ?? string.Empty); }

    /// <summary>True when the user interface language changed; it takes effect after a restart.</summary>
    public bool LanguageChanged { get; private set; }

    // ------------------------------------------------------------ Knowledge

    public ObservableCollection<string> TemplateDirectories { get; }

    public string? SelectedDirectory
    {
        get => _selectedDirectory;
        set { if (Set(ref _selectedDirectory, value)) CommandManager.InvalidateRequerySuggested(); }
    }

    public string TemplateLanguage { get => _templateLanguage; set => Set(ref _templateLanguage, value); }
    public bool IngestTemplatesAutomatically { get => _ingestAutomatically; set => Set(ref _ingestAutomatically, value); }

    public ObservableCollection<KnowledgePackageInfo> Packages { get; } = [];

    public string KnowledgeStatistics { get; private set; } = string.Empty;

    public ICommand AddDirectoryCommand { get; }
    public ICommand RemoveDirectoryCommand { get; }
    public ICommand ImportPackageCommand { get; }
    public ICommand ExportPackageCommand { get; }

    // ------------------------------------------------------------ AI

    public string AiSummary
    {
        get
        {
            var ai = _s.Ai.Current;
            if (!ai.Enabled) return Strings.AIResearchIsTurnedOffRegLens_c4d3;
            var usage = _s.Ai.Enrichment.GetUsage();
            return string.Format(CultureInfo.CurrentCulture, Strings.AiResearchAllowedUsingFormat, AiResearchServices.ProviderDisplayName(ai.Provider), ai.Model.Length == 0 ? Strings.DefaultModel : ai.Model)
                   + string.Format(CultureInfo.CurrentCulture, Strings.UsedTodayOfRequestsThisMonth_b7e6Format, usage.RequestsToday, ai.MaxRequestsPerDay, usage.TokensThisMonth)
                   + (_s.Ai.ConfigurationProblem() is { } problem ? " " + problem : string.Empty);
        }
    }

    public ICommand ConfigureAiCommand { get; }

    // ------------------------------------------------------------ Security and privacy

    public bool StartWithEditingEnabled { get => _startWithEditing; set => Set(ref _startWithEditing, value); }
    public string BackupRetentionDays { get => _backupRetention; set => Set(ref _backupRetention, value); }
    public bool KeepBrowsingHistory { get => _keepHistory; set => Set(ref _keepHistory, value); }
    public string LogRetentionDays { get => _logRetention; set => Set(ref _logRetention, value); }
    public ICommand ClearHistoryCommand { get; }

    public string BackupsFolder => _s.Paths.Backups;

    // ------------------------------------------------------------ Advanced

    public IReadOnlyList<string> LogLevels { get; } = ["Debug", "Information", "Warning", "Error"];
    public string LogLevel { get => _logLevel; set => Set(ref _logLevel, value); }
    public string DataFolder => _s.Paths.Root;
    public string Diagnostics { get; private set; } = string.Empty;
    public ICommand OpenFolderCommand { get; }
    public ICommand CopyDiagnosticsCommand { get; }
    public ICommand CompactCommand { get; }
    public ICommand DeleteAiKnowledgeCommand { get; }

    public string? Error { get => _error; private set => Set(ref _error, value); }
    public string Status { get => _status; private set => Set(ref _status, value); }

    /// <summary>True when template sources changed, so the caller can offer to update template knowledge.</summary>
    public bool TemplateSourcesChanged { get; private set; }

    public bool Save()
    {
        if (!int.TryParse(_backupRetention, NumberStyles.Integer, CultureInfo.CurrentCulture, out var backupDays) || backupDays < 1 || backupDays > 3650)
        {
            Error = Strings.KeepBackupsFor1To3650_8e6d;
            return false;
        }
        if (!int.TryParse(_logRetention, NumberStyles.Integer, CultureInfo.CurrentCulture, out var logDays) || logDays < 1 || logDays > 365)
        {
            Error = Strings.KeepLogsFor1To365_8345;
            return false;
        }
        var language = _templateLanguage.Trim();
        if (language.Length > 0)
        {
            try
            {
                language = CultureInfo.GetCultureInfo(language, predefinedOnly: true).Name;
            }
            catch (CultureNotFoundException)
            {
                Error = string.Format(CultureInfo.CurrentCulture, Strings.IsNotAKnownLanguageName_9395Format, language);
                return false;
            }
        }

        var c = _s.Settings.Current;
        var oldDirectories = c.Knowledge.AdministrativeTemplateDirectories;
        TemplateSourcesChanged = !oldDirectories.SequenceEqual(TemplateDirectories, StringComparer.OrdinalIgnoreCase)
                                 || !string.Equals(c.Knowledge.TemplateLanguage ?? string.Empty, language, StringComparison.OrdinalIgnoreCase);
        c.General.RestorePreviousLocation = _restoreLocation;
        c.General.DefaultView = _defaultView;
        var newLanguage = UiLanguage.Normalize(_language);
        LanguageChanged = !string.Equals(UiLanguage.Normalize(c.General.Language), newLanguage, StringComparison.Ordinal);
        c.General.Language = newLanguage;
        c.Appearance.Theme = _theme;
        c.Appearance.FontSize = ThemeManager.NormalizeTextSize(_textSize);
        c.Knowledge.AdministrativeTemplateDirectories = TemplateDirectories.ToList();
        c.Knowledge.TemplateLanguage = language.Length == 0 ? null : language;
        c.Knowledge.IngestTemplatesAutomatically = _ingestAutomatically;
        c.Security.StartWithEditingEnabled = _startWithEditing;
        c.Security.BackupRetentionDays = backupDays;
        c.Privacy.KeepBrowsingHistory = _keepHistory;
        c.Privacy.LogRetentionDays = logDays;
        c.Advanced.LogLevel = LogLevels.Contains(_logLevel) ? _logLevel : "Information";
        _s.Settings.Save();
        _s.Theme.Apply(_theme);
        _s.Theme.ApplyTextSize(c.Appearance.FontSize);
        Error = null;
        return true;
    }

    private void Report(Exception ex) => Status = ex.Message;

    private void AddDirectory()
    {
        var folder = _s.Dialogs.PickFolder(Strings.AdministrativeTemplateFolder);
        if (folder is null || TemplateDirectories.Contains(folder, StringComparer.OrdinalIgnoreCase)) return;
        TemplateDirectories.Add(folder);
        SelectedDirectory = folder;
    }

    private static void OpenFolder(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return;
        Directory.CreateDirectory(folder);
        ShellLauncher.OpenFolder(folder);
    }

    private async Task ImportPackageAsync()
    {
        var file = _s.Dialogs.OpenFile(Strings.ImportKnowledgePackage, PackageFilter);
        if (file is null) return;
        KnowledgePackageImportPreview preview;
        IReadOnlyList<string> conflicts;
        try
        {
            preview = await Task.Run(() => _s.Packages.LoadFile(file));
            conflicts = await Task.Run(() => _s.Packages.FindConflicts(preview));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _s.Dialogs.ShowError(Strings.ThePackageCannotBeImported + ex.Message, Strings.ImportKnowledgePackage);
            return;
        }

        var m = preview.Package.Manifest;
        var importable = preview.AcceptedEntries.Count - conflicts.Count;
        var text = new StringBuilder();
        text.AppendLine($"{m.Name} {m.Version}" + (m.Publisher is null ? string.Empty : " from " + m.Publisher));
        if (!string.IsNullOrWhiteSpace(m.Description)) text.AppendLine(m.Description);
        text.AppendLine();
        text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.OfEntriesCanBeImportedFormat, importable, preview.Package.Entries.Count));
        if (preview.RejectedEntries.Count > 0)
            text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.EntriesAreInvalidAndWillBe_136dFormat, preview.RejectedEntries.Count, preview.RejectedEntries[0].Id, preview.RejectedEntries[0].Reason));
        if (conflicts.Count > 0)
            text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.EntriesWouldReplaceKnowledgeFromAnother_6e13Format, conflicts.Count));
        if (preview.Notices.Count > 0)
            text.AppendLine(string.Format(CultureInfo.CurrentCulture, Strings.VerificationClaimsWereLoweredBecauseThe_38f3Format, preview.Notices.Count));
        text.AppendLine();
        text.Append(Strings.PackagesAreSharedKnowledgeFromOther_eb21);
        if (importable <= 0)
        {
            _s.Dialogs.ShowInfo(text.ToString(), Strings.ImportKnowledgePackage);
            return;
        }
        if (!_s.Dialogs.ConfirmWithAcknowledgement(Strings.ImportKnowledgePackage, text.ToString(), null, Strings.Import)) return;

        var count = await Task.Run(() => _s.Packages.Commit(preview));
        Status = string.Format(CultureInfo.CurrentCulture, Strings.ImportedEntriesFromFormat, count, m.Name);
        RefreshDiagnostics();
        await _knowledgeChanged();
    }

    private void ExportPackage(bool all)
    {
        var records = all
            ? _s.Knowledge.GetAll()
            : _s.Knowledge.GetAll(KnowledgeOrigin.AI).Concat(_s.Knowledge.GetAll(KnowledgeOrigin.User)).ToList();
        if (records.Count == 0)
        {
            _s.Dialogs.ShowInfo(Strings.ThereIsNoAIResearchedOr_f13b, Strings.ExportKnowledgePackage);
            return;
        }
        var stamp = DateTime.Now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        var file = _s.Dialogs.SaveFile(Strings.ExportKnowledgePackage, PackageFilter, $"RegLens-knowledge-{stamp}.json");
        if (file is null) return;
        var manifest = new KnowledgePackageManifest
        {
            Id = "export." + stamp,
            Name = all ? "RegLens knowledge export" : "RegLens researched knowledge",
            Description = all ? "All knowledge from a RegLens knowledge base." : "AI-researched and user knowledge from a RegLens knowledge base.",
        };
        try
        {
            _s.Packages.Export(file, manifest, records);
            Status = string.Format(CultureInfo.CurrentCulture, Strings.ExportedEntriesToFormat, records.Count, Path.GetFileName(file));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _s.Dialogs.ShowError(Strings.ThePackageCouldNotBeWritten + ex.Message, Strings.ExportKnowledgePackage);
        }
    }

    private async Task CompactAsync()
    {
        Status = Strings.CompactingDatabases;
        await Task.Run(() =>
        {
            _s.Knowledge.Compact();
            _s.UserData.Compact();
        });
        RefreshDiagnostics();
        Status = Strings.DatabasesCompacted;
    }

    private async Task DeleteAiKnowledgeAsync()
    {
        var records = _s.Knowledge.GetAll(KnowledgeOrigin.AI);
        var researched = records.Where(r => r.Provenance?.StartsWith("ai:", StringComparison.Ordinal) == true).ToList();
        if (researched.Count == 0)
        {
            Status = Strings.ThereIsNoAIResearchedKnowledge;
            return;
        }
        if (!_s.Dialogs.Confirm(string.Format(CultureInfo.CurrentCulture, Strings.DeleteEntriesCreatedByAIResearch_1330Format, researched.Count), Strings.DeleteAIKnowledge, warning: true)) return;
        await Task.Run(() => { foreach (var r in researched) _s.Knowledge.Delete(r.Id); });
        Status = string.Format(CultureInfo.CurrentCulture, Strings.DeletedAIResearchedEntriesFormat, researched.Count);
        RefreshDiagnostics();
        await _knowledgeChanged();
    }

    private void RefreshDiagnostics()
    {
        var stats = _s.Knowledge.GetStatistics();
        Packages.Clear();
        foreach (var p in _s.Knowledge.GetPackages()) Packages.Add(p);
        KnowledgeStatistics = (
            string.Format(CultureInfo.CurrentCulture, Strings.EntriesKeysValuesPatternsSourcesFormat, stats.TotalEntries, stats.KeyEntries, stats.ValueEntries, stats.PatternEntries, stats.Sources))
            + string.Join(", ", stats.ByStatus.Where(kv => kv.Value > 0).Select(kv => string.Create(CultureInfo.CurrentCulture, $"{kv.Key.DisplayName()}: {kv.Value:N0}")));
        OnPropertyChanged(nameof(KnowledgeStatistics));

        var ingestion = _s.Knowledge.GetIngestionRecords();
        var text = new StringBuilder();
        text.AppendLine("RegLens " + (Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ?? "unknown"));
        text.AppendLine(".NET " + Environment.Version + ", " + RuntimeInformation.ProcessArchitecture);
        text.AppendLine(_s.Version.DisplayVersion);
        text.AppendLine("Running as: " + (Elevation.IsElevated ? "Administrator" : Strings.StandardUser));
        text.AppendLine();
        text.AppendLine("Data folder: " + _s.Paths.Root);
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Knowledge database: {_s.Knowledge.FilePath} (schema {_s.Knowledge.SchemaVersion}, {FileSize(_s.Knowledge.FilePath)})"));
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"User data database: {_s.UserData.FilePath} (schema {_s.UserData.SchemaVersion}, {FileSize(_s.UserData.FilePath)})"));
        text.AppendLine("Knowledge: " + KnowledgeStatistics);
        text.AppendLine("By origin: " + string.Join(", ", stats.ByOrigin.Where(kv => kv.Value > 0).Select(kv => string.Create(CultureInfo.InvariantCulture, $"{kv.Key}: {kv.Value}"))));
        text.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Packages: {Packages.Count}; template files: {ingestion.Count} ({ingestion.Count(i => i.Status is not ("OK" or "Removed"))} with problems)"));
        text.AppendLine("AI research: " + (_s.Ai.Current.Enabled ? AiResearchServices.ProviderDisplayName(_s.Ai.Current.Provider) + ", key stored: " + (_s.Ai.HasStoredKey(_s.Ai.Current.Provider) ? "yes" : "no") : "off"));
        text.AppendLine("Telemetry: none");
        Diagnostics = text.ToString().TrimEnd();
        OnPropertyChanged(nameof(Diagnostics));
        OnPropertyChanged(nameof(AiSummary));
    }

    private static string FileSize(string path)
    {
        try
        {
            var bytes = new FileInfo(path).Length;
            return bytes >= 1024 * 1024 ? (bytes / 1024d / 1024d).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : (bytes / 1024).ToString(CultureInfo.InvariantCulture) + " KB";
        }
        catch (IOException)
        {
            return "size unknown";
        }
    }
}
