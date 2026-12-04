using System.Runtime.InteropServices;

namespace Clikstp.App.Tray;

/// <summary>
/// CLIKSTP is a windowless app (it lives in the tray), so Windows gives it no console. --console and --keys open one,
/// for watching the log live or driving the controller from the keyboard. Closing that window quits the app.
/// </summary>
public static class ConsoleWindow
{
    /// <summary>True when there's a console to write to (one was opened, or this isn't Windows).</summary>
    public static bool Open()
    {
        if (!OperatingSystem.IsWindows()) return true;
        if (GetConsoleWindow() != IntPtr.Zero) return true;   // started as a console app after all (dotnet run)
        if (!AllocConsole()) return false;
        Console.Title = "CLIKSTP";
        // The standard streams were looked up as "none" at startup; point them at the new console.
        Console.SetOut(new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        Console.SetError(new StreamWriter(Console.OpenStandardError()) { AutoFlush = true });
        Console.SetIn(new StreamReader(Console.OpenStandardInput()));
        return true;
    }

    /// <summary>True when the process has a console window (so console logging is worth doing).</summary>
    public static bool Present => !OperatingSystem.IsWindows() || GetConsoleWindow() != IntPtr.Zero;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool AllocConsole();
    [DllImport("kernel32.dll")] private static extern IntPtr GetConsoleWindow();
}
