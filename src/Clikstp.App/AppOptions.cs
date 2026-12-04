namespace Clikstp.App;

/// <summary>
/// Command-line switches. They override settings.json for this run only, which is handy for testing.
///   --config DIR       use DIR instead of %APPDATA%\CLIKSTP
///   --keys             drive the controller from the keyboard (no pad needed; opens a console window)
///   --console          open a console window with the log
///   --no-tray          no tray icon (with --console, the old console-app behaviour)
///   --no-audio / --no-speech / --no-tones / --speak-readouts
///   --from-sim         started by MSFS (exe.xml): start quietly, and do nothing when CLIKSTP already runs
/// MSFS 2024 add-ons (used by the installer and the Start menu; they do their work and exit):
///   --setup-msfs       install or update the bridge and panel packages; with --start-with-sim or --no-start-with-sim,
///                      add or take out CLIKSTP's exe.xml entry; --addons DIR puts the packages in DIR (an add-on
///                      manager's folder) and --addons community back in the sim's Community folder
///   --remove-msfs      take away what --setup-msfs installed, and the exe.xml entry
/// X-Plane 12 panel plugin (in each X-Plane 12 listed in %LOCALAPPDATA%\x-plane_install_12.txt):
///   --setup-xplane     install or update it (Resources\plugins\CLIKSTP; a panel.ini there is kept)
///   --remove-xplane    take away what --setup-xplane installed
///   --quiet            no message box at the end (the installer reads the exit code and logs\setup.log)
/// </summary>
/// <remarks>A console opens with --console or --keys.</remarks>
public sealed record AppOptions(
    string? ConfigDir,
    bool Keys,
    bool NoAudio,
    bool NoSpeech,
    bool NoTones,
    bool SpeakReadouts,
    bool Console = false,
    bool NoTray = false,
    bool FromSim = false,
    bool SetupMsfs = false,
    bool RemoveMsfs = false,
    string? Addons = null,
    bool? StartWithSim = null,
    bool Quiet = false,
    bool SetupXPlane = false,
    bool RemoveXPlane = false)
{
    /// <summary>A setup command: do it and exit, without starting the app.</summary>
    public bool IsSetupCommand => SetupMsfs || RemoveMsfs || SetupXPlane || RemoveXPlane;

    /// <summary>Open a console window: asked for, or needed to read keys.</summary>
    public bool WantsConsole => Console || Keys;

    public static AppOptions Parse(string[] args)
    {
        string? configDir = null, addons = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--config" && i + 1 < args.Length) configDir = args[++i];
            else if (args[i] == "--addons" && i + 1 < args.Length) addons = args[++i];
        }
        bool? startWithSim = args.Contains("--start-with-sim") ? true : args.Contains("--no-start-with-sim") ? false : null;

        return new AppOptions(
            configDir,
            args.Contains("--keys"),
            args.Contains("--no-audio"),
            args.Contains("--no-speech"),
            args.Contains("--no-tones"),
            args.Contains("--speak-readouts"),
            args.Contains("--console"),
            args.Contains("--no-tray"),
            args.Contains("--from-sim"),
            args.Contains("--setup-msfs"),
            args.Contains("--remove-msfs"),
            addons,
            startWithSim,
            args.Contains("--quiet"),
            args.Contains("--setup-xplane"),
            args.Contains("--remove-xplane"));
    }
}
