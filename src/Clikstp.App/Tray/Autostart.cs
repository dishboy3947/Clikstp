using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Clikstp.App.Tray;

/// <summary>
/// "Start with Windows": a value under HKCU\Software\Microsoft\Windows\CurrentVersion\Run, the per-user list Windows
/// starts at sign-in. Per-user, so it needs no administrator rights, and it points at the exe as it is now (moving the
/// app means ticking it again).
/// </summary>
[SupportedOSPlatform("windows")]
public static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "CLIKSTP";

    /// <summary>The command Windows runs: the exe, quoted (the path may have spaces).</summary>
    public static string Command(string exePath) => "\"" + exePath + "\"";

    public static bool IsEnabled(string exePath)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value && string.Equals(value, Command(exePath), StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(string exePath, bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command(exePath));
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
