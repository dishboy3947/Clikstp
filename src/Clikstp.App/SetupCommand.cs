using System.Diagnostics;
using System.Runtime.InteropServices;
using Clikstp.Config;

namespace Clikstp.App;

/// <summary>
/// CLIKSTP --setup-msfs / --remove-msfs / --setup-xplane / --remove-xplane: the add-on work for the installer, the
/// uninstaller and the Start menu's "Set up MSFS add-ons". Runs, writes what it did to logs\setup.log, says so in a
/// message box unless --quiet, and exits with a code (0 done, 1 something failed, 2 the sim is running, 3 no sim found).
/// </summary>
public static class SetupCommand
{
    /// <summary>The packages shipped with the app: the install folder's msfs\.</summary>
    public static string ShippedDir => Path.Combine(AppContext.BaseDirectory, "msfs");

    public static MsfsSetupContext Context(ConfigPaths paths) => new(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        paths.Root,
        ShippedDir,
        Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "CLIKSTP.exe"),
        SimRunning);

    /// <summary>The X-Plane plugin shipped with the app: the install folder's xplane\.</summary>
    public static string ShippedXPlaneDir => Path.Combine(AppContext.BaseDirectory, "xplane");

    public static XPlaneSetupContext XPlaneContext(ConfigPaths paths) => new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        paths.Root,
        ShippedXPlaneDir,
        () => Running(XPlaneSetup.ProcessName));

    public static bool SimRunning() => Running(MsfsAddons.SimProcess);

    private static bool Running(string process)
    {
        var found = Process.GetProcessesByName(process);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    public static int Run(AppOptions options, ConfigPaths paths)
    {
        if (!OperatingSystem.IsWindows())
        {
            System.Console.Error.WriteLine("The MSFS 2024 add-ons are set up on Windows only.");
            return MsfsSetup.Failed;
        }

        bool xplane = options.SetupXPlane || options.RemoveXPlane;
        bool removing = options.RemoveMsfs || options.RemoveXPlane;
        MsfsSetup.Result result;
        try
        {
            result = options.RemoveXPlane ? XPlaneSetup.Remove(XPlaneContext(paths))
                : options.SetupXPlane ? XPlaneSetup.Install(XPlaneContext(paths))
                : options.RemoveMsfs ? MsfsSetup.Remove(Context(paths))
                : MsfsSetup.Install(Context(paths), options.Addons, options.StartWithSim);
        }
        catch (Exception e)
        {
            result = new MsfsSetup.Result(MsfsSetup.Failed, new[] { "Setup failed: " + e.Message });
        }

        string title = xplane
            ? (removing ? "CLIKSTP: remove the X-Plane plugin" : "CLIKSTP: X-Plane plugin")
            : (removing ? "CLIKSTP: remove MSFS add-ons" : "CLIKSTP: MSFS add-ons");
        Log(paths, title, result);
        if (!options.Quiet)
        {
            string text = result.Lines.Count == 0 ? "Nothing to do." : result.ToString();
            if (result.ExitCode == MsfsSetup.Ok && !options.RemoveMsfs && !xplane)
                text += "\n\nRestart MSFS 2024 if it was open, so it picks up the add-ons.";
            MessageBox(title, text, result.ExitCode == MsfsSetup.Ok ? IconInfo : IconWarning);
        }
        return result.ExitCode;
    }

    /// <summary>Also used by the app's update check at start.</summary>
    public static void Log(ConfigPaths paths, string title, MsfsSetup.Result result)
    {
        try
        {
            Directory.CreateDirectory(paths.LogsDir);
            var lines = new List<string> { $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {title} (exit {result.ExitCode})" };
            lines.AddRange(result.Lines.Select(l => "  " + l));
            File.AppendAllLines(Path.Combine(paths.LogsDir, "setup.log"), lines);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private const uint IconInfo = 0x40, IconWarning = 0x30;

    private static void MessageBox(string title, string text, uint icon)
    {
        try { MessageBoxW(IntPtr.Zero, text, title, icon | 0x10000 /* MB_SETFOREGROUND */); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
