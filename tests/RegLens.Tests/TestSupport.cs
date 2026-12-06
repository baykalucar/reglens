using Microsoft.Data.Sqlite;
using RegLens.Core.Abstractions;
using RegLens.Core.Knowledge;
using RegLens.Persistence;

namespace RegLens.Tests;

/// <summary>Creates isolated SQLite databases in a temporary folder.</summary>
public sealed class TempDatabase : IDisposable
{
    public TempDatabase()
    {
        Directory = Path.Combine(Path.GetTempPath(), "RegLensTests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(Directory);
        Knowledge = new KnowledgeRepository(Path.Combine(Directory, "knowledge.db"));
        Knowledge.Initialize();
        UserData = new UserDataRepository(Path.Combine(Directory, "userdata.db"));
        UserData.Initialize();
    }

    public string Directory { get; }
    public KnowledgeRepository Knowledge { get; }
    public UserDataRepository UserData { get; }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public sealed class FixedVersion(int? build) : IWindowsVersionProvider
{
    public int? CurrentBuild { get; } = build;
    public string DisplayVersion => $"Test build {CurrentBuild}";
}

public static class Records
{
    public static KnowledgeSource Official(string url = "https://learn.microsoft.com/test") =>
        new() { Title = "Official doc", Publisher = "Microsoft", Url = url, Authority = SourceAuthority.Official };

    public static RegistryKeyKnowledge Key(string id, string path, VerificationStatus status = VerificationStatus.Verified, bool pattern = false, KnowledgeOrigin origin = KnowledgeOrigin.Curated) => new()
    {
        Id = id,
        Target = new KnowledgeTarget { Path = path, IsPattern = pattern },
        ShortDescription = "Key " + id,
        Origin = origin,
        Sources = status == VerificationStatus.Verified ? [Official()] : [],
        Verification = new KnowledgeVerification { Status = status },
    };

    public static RegistryValueKnowledge Value(string id, string path, string valueName, VerificationStatus status = VerificationStatus.Verified,
        bool pattern = false, KnowledgeOrigin origin = KnowledgeOrigin.Curated, params string[] types) => new()
    {
        Id = id,
        Target = new KnowledgeTarget { Path = path, IsPattern = pattern, ValueName = valueName, ValueTypes = types.ToList() },
        ShortDescription = "Value " + id,
        Origin = origin,
        Sources = status == VerificationStatus.Verified ? [Official()] : [],
        Verification = new KnowledgeVerification { Status = status },
    };
}

/// <summary>Tests assert English messages: the neutral resources are used whatever the language of this computer.</summary>
internal static class TestCulture
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void UseNeutralResources()
    {
        var english = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = english;
        System.Globalization.CultureInfo.CurrentUICulture = english;
    }
}
