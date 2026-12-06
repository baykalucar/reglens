using System.Globalization;
using RegLens.Knowledge.Resources;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using RegLens.Core.Abstractions;

namespace RegLens.Knowledge;

/// <summary>Installs or upgrades the curated starter knowledge packages embedded in the application.</summary>
public sealed class SeedKnowledge(IKnowledgeRepository repository, IKnowledgePackageRegistry registry, ILogger<SeedKnowledge>? logger = null)
{
    public const string ResourcePrefix = "RegLens.Knowledge.Seed.";

    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;

    public static IReadOnlyList<string> ResourceNames() =>
        typeof(SeedKnowledge).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();

    public static string ReadEmbeddedJson(string resourceName)
    {
        using var stream = typeof(SeedKnowledge).Assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, Strings.TheBuiltInKnowledgePackageIs_2d48Format, resourceName));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static IReadOnlyList<KnowledgePackageImportPreview> LoadEmbedded() =>
        ResourceNames().Select(n => KnowledgePackageService.Load(ReadEmbeddedJson(n), trusted: true)).ToList();

    /// <summary>Imports each embedded package that is missing or whose version differs. Returns the number installed.</summary>
    public int EnsureInstalled()
    {
        var installedPackages = registry.GetPackages();
        var service = new KnowledgePackageService(repository, registry);
        var count = 0;
        foreach (var preview in LoadEmbedded())
        {
            var manifest = preview.Package.Manifest;
            var installed = installedPackages.FirstOrDefault(p => p.Id == manifest.Id);
            if (installed is not null && installed.Version == manifest.Version) continue;

            foreach (var rejected in preview.RejectedEntries)
                _logger.LogWarning("Built-in knowledge entry {Id} rejected: {Reason}", rejected.Id, rejected.Reason);

            var entries = service.Commit(preview);
            _logger.LogInformation("Installed built-in knowledge package {Id} {Version} with {Count} entries", manifest.Id, manifest.Version, entries);
            count++;
        }
        return count;
    }
}
