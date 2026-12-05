namespace RegLens.App.Infrastructure;

/// <summary>Per-user application data locations under %LOCALAPPDATA%\RegLens.</summary>
public sealed class AppPaths
{
    public AppPaths(string? root = null)
    {
        Root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RegLens");
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string DefaultKnowledgeDatabase => Path.Combine(Root, "knowledge.db");
    public string UserDataDatabase => Path.Combine(Root, "userdata.db");
    public string Backups => Path.Combine(Root, "Backups");
    public string Logs => Path.Combine(Root, "Logs");
    public string Exports => Path.Combine(Root, "Exports");
}
