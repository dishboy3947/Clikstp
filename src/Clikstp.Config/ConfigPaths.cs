namespace Clikstp.Config;

/// <summary>
/// Where the editable configuration lives: %APPDATA%\CLIKSTP by default. Beside the exe, "defaults" holds the
/// shipped files: settings.json is a template copied in on first run; tools.json and avionics.json are libraries read
/// fresh on every start, which your files in the config folder only add to.
/// </summary>
public sealed class ConfigPaths
{
    /// <param name="legacyRoot">Where an older install kept its config (%APPDATA%\MegalodonSim, before the rename);
    /// copied over the first time <paramref name="root"/> doesn't exist yet.</param>
    public ConfigPaths(string root, string defaultsDir, string? legacyRoot = null)
    {
        Root = Path.GetFullPath(root);
        DefaultsDir = Path.GetFullPath(defaultsDir);
        LegacyRoot = legacyRoot is null ? null : Path.GetFullPath(legacyRoot);
    }

    public static string DefaultRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CLIKSTP");

    /// <summary>The config folder of the app before it was renamed to CLIKSTP.</summary>
    public static string DefaultLegacyRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MegalodonSim");

    public string? LegacyRoot { get; }

    public static string ShippedDefaultsDir => Path.Combine(AppContext.BaseDirectory, "defaults");

    public string Root { get; }
    public string DefaultsDir { get; }

    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string ToolsFile => Path.Combine(Root, "tools.json");
    public string LogsDir => Path.Combine(Root, "logs");

    public string DefaultSettingsFile => Path.Combine(DefaultsDir, "settings.json");
    public string DefaultToolsFile => Path.Combine(DefaultsDir, "tools.json");
    public string AvionicsFile => Path.Combine(Root, "avionics.json");
    public string DefaultAvionicsFile => Path.Combine(DefaultsDir, "avionics.json");
}
