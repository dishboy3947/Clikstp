using System.Text.Json;

namespace Clikstp.Config;

/// <summary>What X-Plane setup works on: this user's folders, the plugin shipped with the app, and a check for the sim.</summary>
/// <param name="LocalAppData">Where X-Plane's installer lists its installs (x-plane_install_12.txt).</param>
/// <param name="ConfigRoot">CLIKSTP's config folder, where the record of what was installed is kept.</param>
/// <param name="ShippedDir">The plugin shipped with the app: the install folder's xplane\ (holding CLIKSTP\64\win.xpl).</param>
/// <param name="XPlaneRunning">True while X-Plane runs (it holds the plugin open then).</param>
public sealed record XPlaneSetupContext(string LocalAppData, string ConfigRoot, string ShippedDir, Func<bool> XPlaneRunning);

/// <summary>
/// Puts CLIKSTP's X-Plane 12 panel plugin in each X-Plane 12 found (Resources\plugins\CLIKSTP), and takes it away
/// again: CLIKSTP --setup-xplane / --remove-xplane. What it installed is recorded in xplane-plugin.json in the config
/// folder. An update replaces the plugin folder as a whole but keeps the user's panel.ini.
/// </summary>
public static class XPlaneSetup
{
    public const int Ok = 0, Failed = 1, SimIsRunning = 2, NoSim = 3;

    public const string PluginName = "CLIKSTP";
    public const string ProcessName = "X-Plane";

    /// <summary>The file X-Plane 12's installer writes, one install folder per line.</summary>
    public const string InstallsFile = "x-plane_install_12.txt";

    /// <summary>The user's own files in the plugin folder, carried over by an update.</summary>
    public static readonly string[] UserFiles = { "panel.ini" };

    public sealed record Record(List<string> Installed);

    public static string RecordFile(string configRoot) => Path.Combine(configRoot, "xplane-plugin.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Every X-Plane 12 listed in x-plane_install_12.txt whose folder (with Resources\plugins) still exists.</summary>
    public static IReadOnlyList<string> FindInstalls(string localAppData)
    {
        string list = Path.Combine(localAppData, InstallsFile);
        if (!File.Exists(list)) return Array.Empty<string>();
        try
        {
            return File.ReadAllLines(list)
                .Select(l => l.Trim().TrimEnd('/', '\\'))
                .Where(l => l.Length > 0 && Directory.Exists(Path.Combine(l, "Resources", "plugins")))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (IOException) { return Array.Empty<string>(); }
    }

    public static string PluginFolder(string xplane) => Path.Combine(xplane, "Resources", "plugins", PluginName);

    /// <summary>Is <paramref name="dir"/> our plugin (a CLIKSTP folder with a 64\ plugin in it)?</summary>
    public static bool IsPlugin(string dir) =>
        string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), PluginName, StringComparison.OrdinalIgnoreCase)
        && Directory.Exists(Path.Combine(dir, "64"))
        && Directory.EnumerateFiles(Path.Combine(dir, "64"), "*.xpl").Any();

    public static Record? ReadRecord(string configRoot)
    {
        try
        {
            string file = RecordFile(configRoot);
            if (!File.Exists(file)) return null;
            var r = JsonSerializer.Deserialize<Record>(File.ReadAllText(file), Json);
            return r is null ? null : new Record(r.Installed ?? new List<string>());
        }
        catch (JsonException) { return null; }
        catch (IOException) { return null; }
    }

    private static void SaveRecord(string configRoot, List<string> installed)
    {
        string file = RecordFile(configRoot);
        if (installed.Count == 0) { if (File.Exists(file)) File.Delete(file); return; }
        Directory.CreateDirectory(configRoot);
        File.WriteAllText(file, JsonSerializer.Serialize(new Record(installed), Json));
    }

    /// <summary>Installs (or replaces) the plugin in every X-Plane 12 found.</summary>
    public static MsfsSetup.Result Install(XPlaneSetupContext ctx)
    {
        string shipped = Path.Combine(ctx.ShippedDir, PluginName);
        if (!IsPlugin(shipped))
            return new MsfsSetup.Result(Failed, new[] { $"No X-Plane plugin was shipped in {ctx.ShippedDir}." });
        if (ctx.XPlaneRunning())
            return new MsfsSetup.Result(SimIsRunning, new[] { "X-Plane is running. Close it, then run the setup again." });

        var installs = FindInstalls(ctx.LocalAppData);
        if (installs.Count == 0)
            return new MsfsSetup.Result(NoSim, new[] { $"X-Plane 12 wasn't found for this Windows user (no {InstallsFile})." });

        var lines = new List<string>();
        var installed = ReadRecord(ctx.ConfigRoot)?.Installed ?? new List<string>();
        int code = Ok;
        foreach (string xp in installs)
        {
            string target = PluginFolder(xp);
            try
            {
                bool existed = Directory.Exists(target);
                MsfsAddons.ReplaceFolder(shipped, target, UserFiles);
                if (!installed.Contains(target, StringComparer.OrdinalIgnoreCase)) installed.Add(target);
                lines.Add($"X-Plane plugin {(existed ? "updated" : "installed")} in {target}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"Couldn't install the X-Plane plugin in {target}: {e.Message}");
                code = Failed;
            }
        }
        SaveRecord(ctx.ConfigRoot, installed);
        return new MsfsSetup.Result(code, lines);
    }

    /// <summary>Takes away the plugin copies <see cref="Install"/> put in place.</summary>
    public static MsfsSetup.Result Remove(XPlaneSetupContext ctx)
    {
        var record = ReadRecord(ctx.ConfigRoot);
        if (record is null || record.Installed.Count == 0) return new MsfsSetup.Result(Ok, Array.Empty<string>());
        bool running = ctx.XPlaneRunning();
        var lines = new List<string>();
        var left = new List<string>();
        int code = Ok;
        foreach (string dir in record.Installed)
        {
            try
            {
                if (Directory.Exists(dir) && IsPlugin(dir))
                {
                    MsfsAddons.DeleteDir(dir);
                    lines.Add($"Removed {dir}");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Add($"Couldn't remove {dir}: {e.Message}");
                left.Add(dir);
                code = running ? SimIsRunning : Failed;
            }
        }
        SaveRecord(ctx.ConfigRoot, left);
        return new MsfsSetup.Result(code, lines);
    }
}
