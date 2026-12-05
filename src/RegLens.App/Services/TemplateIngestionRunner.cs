using System.Globalization;
using Microsoft.Extensions.Logging;
using RegLens.App.Infrastructure;
using RegLens.Documentation;

namespace RegLens.App.Services;

/// <summary>Runs administrative template ingestion on a background thread, one run at a time.</summary>
public sealed class TemplateIngestionRunner(AdmxIngestionService service, SettingsStore settings, ILogger<TemplateIngestionRunner> logger)
{
    private CancellationTokenSource? _cts;

    public bool IsRunning => _cts is not null;

    public CultureInfo Language
    {
        get
        {
            var configured = settings.Current.Knowledge.TemplateLanguage;
            if (!string.IsNullOrWhiteSpace(configured))
            {
                try
                {
                    return CultureInfo.GetCultureInfo(configured);
                }
                catch (CultureNotFoundException)
                {
                    logger.LogWarning("Unknown template language setting; using the display language");
                }
            }
            return CultureInfo.CurrentUICulture;
        }
    }

    /// <summary>Returns null when cancelled or when another run is in progress.</summary>
    public async Task<AdmxIngestionSummary?> RunAsync(bool rebuild, IProgress<AdmxIngestionProgress> progress)
    {
        if (_cts is not null) return null;
        var cts = _cts = new CancellationTokenSource();
        var directories = settings.Current.Knowledge.AdministrativeTemplateDirectories.ToList();
        var language = Language;
        try
        {
            return await Task.Run(() =>
            {
                if (rebuild) service.Reset();
                return service.Ingest(directories, language, progress, cts.Token);
            }, cts.Token);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Template ingestion cancelled");
            return null;
        }
        finally
        {
            _cts = null;
            cts.Dispose();
        }
    }

    public void Cancel() => _cts?.Cancel();
}
