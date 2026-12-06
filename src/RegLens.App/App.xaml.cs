using System.Globalization;
using RegLens.App.Resources;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.App.Services;
using RegLens.App.ViewModels;
using RegLens.Core.Abstractions;
using RegLens.Documentation;
using RegLens.Knowledge;
using RegLens.Persistence;
using RegLens.Registry;

namespace RegLens.App;

/// <summary>Composition root: settings, logging, databases, services and the main window.</summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private FileLoggerProvider? _fileLogger;
    private ILogger<App>? _logger;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => _logger?.LogCritical(args.ExceptionObject as Exception, "Unhandled exception");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            _logger?.LogError(args.Exception, "Unobserved task exception");
            args.SetObserved();
        };

        var arguments = CommandLine.Parse(e.Args);
        AppPaths paths;
        SettingsStore settings;
        try
        {
            paths = new AppPaths(arguments.DataDirectory);
            settings = new SettingsStore(paths.SettingsFile, Path.Combine(AppContext.BaseDirectory, "appsettings.json"));
        }
        catch (Exception ex)
        {
            MessageBox.Show(string.Format(CultureInfo.CurrentCulture, Strings.RegLensCouldNotPrepareItsData_0e0cFormat, ex.Message), "RegLens", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        UiLanguage.Apply(settings.Current.General.Language);
        var level = Enum.TryParse<LogLevel>(settings.Current.Advanced.LogLevel, true, out var parsed) ? parsed : LogLevel.Information;
        _fileLogger = new FileLoggerProvider(paths.Logs, level, settings.Current.Privacy.LogRetentionDays);

        var theme = new ThemeManager(this);
        theme.Apply(settings.Current.Appearance.Theme);
        theme.ApplyTextSize(settings.Current.Appearance.FontSize);

        var services = new ServiceCollection();
        services.AddLogging(b =>
        {
            b.ClearProviders();
            b.SetMinimumLevel(level);
            b.AddProvider(_fileLogger);
        });
        services.AddSingleton(paths);
        services.AddSingleton(settings);
        services.AddSingleton(theme);
        services.AddSingleton(sp => new KnowledgeRepository(
            string.IsNullOrWhiteSpace(settings.Current.Knowledge.DatabasePath) ? paths.DefaultKnowledgeDatabase : settings.Current.Knowledge.DatabasePath,
            sp.GetRequiredService<ILogger<KnowledgeRepository>>()));
        services.AddSingleton<IKnowledgeRepository>(sp => sp.GetRequiredService<KnowledgeRepository>());
        services.AddSingleton<IKnowledgePackageRegistry>(sp => sp.GetRequiredService<KnowledgeRepository>());
        services.AddSingleton(sp => new UserDataRepository(paths.UserDataDatabase, sp.GetRequiredService<ILogger<UserDataRepository>>()));
        services.AddSingleton<IUserDataRepository>(sp => sp.GetRequiredService<UserDataRepository>());
        services.AddSingleton<IRegistryReader, WindowsRegistryReader>();
        services.AddSingleton<IRegistryWriter, WindowsRegistryWriter>();
        services.AddSingleton<IWindowsVersionProvider, WindowsVersionProvider>();
        services.AddSingleton<AccessModeState>();
        services.AddSingleton(_ => new RegistryBackupStore(paths.Backups));
        services.AddSingleton<RegistryChangeService>();
        services.AddSingleton<RegistrySearchService>();
        services.AddSingleton<IKnowledgeResolver, KnowledgeResolver>();
        services.AddSingleton<SeedKnowledge>();
        services.AddSingleton<RegistryBrowser>();
        services.AddSingleton(sp => new AdmxIngestionService(sp.GetRequiredService<IKnowledgeRepository>(), KnowledgeRecordValidator.Validate,
            sp.GetRequiredService<ILogger<AdmxIngestionService>>()));
        services.AddSingleton<TemplateIngestionRunner>();
        services.AddSingleton<RegFileAnalyzer>();
        services.AddSingleton<RegLens.Core.Ai.ICredentialStore, WindowsCredentialStore>();
        services.AddSingleton(_ => new RegLens.AI.ResearchRequestBuilder(new RegLens.Core.Privacy.SensitiveDataRedactor()));
        services.AddSingleton(sp => new RegLens.AI.KnowledgeEnrichmentService(sp.GetRequiredService<IKnowledgeRepository>(),
            sp.GetRequiredService<IUserDataRepository>(), KnowledgeRecordValidator.Validate,
            sp.GetRequiredService<ILogger<RegLens.AI.KnowledgeEnrichmentService>>()));
        services.AddSingleton<AiResearchServices>();
        services.AddSingleton(sp => new KnowledgePackageService(sp.GetRequiredService<IKnowledgeRepository>(), sp.GetRequiredService<IKnowledgePackageRegistry>()));
        services.AddSingleton<SettingsServices>();
        services.AddSingleton<IDialogService, DialogService>();
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
        _services = services.BuildServiceProvider();
        _logger = _services.GetRequiredService<ILogger<App>>();
        _logger.LogInformation("RegLens starting (elevated: {Elevated})", Elevation.IsElevated);

        if (!InitializeData(_services, settings)) return;

        var access = _services.GetRequiredService<AccessModeState>();
        access.IsEditingEnabled = settings.Current.Security.StartWithEditingEnabled;

        var window = _services.GetRequiredService<MainWindow>();
        theme.Attach(window);
        MainWindow = window;
        window.Show();
        _ = window.Dispatcher.BeginInvoke(async () =>
        {
            try
            {
                var vm = _services.GetRequiredService<MainViewModel>();
                await vm.InitializeAsync(arguments.StartPath);
                if (arguments.RegFile is not null) await vm.OpenRegFileAsync(arguments.RegFile);
                if (settings.Current.Knowledge.IngestTemplatesAutomatically)
                    await vm.RunTemplateIngestionAsync(rebuild: false, interactive: false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Initial navigation failed");
            }
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Opens both databases and installs the bundled knowledge. Returns false if RegLens cannot run.</summary>
    private bool InitializeData(IServiceProvider services, SettingsStore settings)
    {
        var dialogs = services.GetRequiredService<IDialogService>();
        var knowledge = services.GetRequiredService<KnowledgeRepository>();
        var userData = services.GetRequiredService<UserDataRepository>();
        try
        {
            knowledge.Initialize();
            userData.Initialize();
        }
        catch (Exception ex)
        {
            _logger!.LogCritical(ex, "Database initialization failed");
            dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.RegLensCouldNotOpenItsDatabasesFormat, ex.Message));
            Shutdown(1);
            return false;
        }

        foreach (var notice in new[] { knowledge.RecoveryNotice, userData.RecoveryNotice })
        {
            if (notice is not null) dialogs.ShowInfo(notice, Strings.DatabaseRecovered);
        }

        try
        {
            var installed = services.GetRequiredService<SeedKnowledge>().EnsureInstalled();
            if (installed > 0) _logger!.LogInformation("Installed {Count} bundled knowledge packages", installed);
        }
        catch (Exception ex)
        {
            // Browsing works without knowledge; report and continue.
            _logger!.LogError(ex, "Bundled knowledge could not be installed");
            dialogs.ShowError(string.Format(CultureInfo.CurrentCulture, Strings.TheBundledKnowledgeBaseCouldNot_354aFormat, ex.Message));
        }

        try
        {
            var pruned = services.GetRequiredService<RegistryBackupStore>().Prune(TimeSpan.FromDays(Math.Max(1, settings.Current.Security.BackupRetentionDays)));
            if (pruned > 0) _logger!.LogInformation("Removed {Count} expired backups", pruned);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger!.LogWarning(ex, "Backup pruning failed");
        }
        return true;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _logger?.LogError(e.Exception, "Unhandled UI exception");
        MessageBox.Show(string.Format(CultureInfo.CurrentCulture, Strings.AnUnexpectedErrorOccurredDetailsWere_8360Format, e.Exception.Message), "RegLens", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _logger?.LogInformation("RegLens exiting");
        _services?.GetService<TemplateIngestionRunner>()?.Cancel();
        _services?.Dispose();
        _fileLogger?.Dispose();
        base.OnExit(e);
    }
}

/// <summary>
/// Command-line options: <c>--path=&lt;registry path&gt;</c>, <c>--data=&lt;folder&gt;</c>, a bare registry path, or a .reg file
/// to open in the viewer (never imported automatically).
/// </summary>
public sealed record CommandLine(string? StartPath, string? DataDirectory, string? RegFile = null)
{
    public static CommandLine Parse(IReadOnlyList<string> args)
    {
        string? path = null, data = null, regFile = null;
        foreach (var arg in args)
        {
            if (arg.StartsWith("--path=", StringComparison.OrdinalIgnoreCase)) path = arg[7..];
            else if (arg.StartsWith("--data=", StringComparison.OrdinalIgnoreCase)) data = arg[7..];
            else if (!arg.StartsWith('-') && arg.EndsWith(".reg", StringComparison.OrdinalIgnoreCase) && File.Exists(arg)) regFile ??= Path.GetFullPath(arg);
            else if (!arg.StartsWith('-')) path ??= arg;
        }
        return new CommandLine(string.IsNullOrWhiteSpace(path) ? null : path, string.IsNullOrWhiteSpace(data) ? null : data, regFile);
    }
}
