using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Clikstp.Core;

namespace Clikstp.Msfs;

/// <summary>
/// Loads MSFS's SimConnect client: the copy shipped next to the app, or an SDK on this computer (see
/// <see cref="SimConnectSearch"/>). Call <see cref="TryLoad"/> before anything touches a SimConnect type: the .NET wrapper
/// (Microsoft.FlightSimulator.SimConnect.dll) is then found wherever it lies, and SimConnect.dll, which it calls,
/// is already loaded from beside it. Until it succeeds, nothing that uses SimConnect may run: without the wrapper,
/// such code can't even be compiled (the app never creates an <see cref="MsfsAdapter"/> then).
/// This class itself uses no SimConnect type.
/// </summary>
public static class SimConnectLibrary
{
    private const string AssemblyName = "Microsoft.FlightSimulator.SimConnect";
    private static readonly object Gate = new();
    private static string? _managed;
    private static bool _hooked;

    /// <summary>The folder it was loaded from, or null while it hasn't been.</summary>
    public static string? Folder { get; private set; }

    public static bool Loaded => Folder is not null;

    /// <summary>The folders looked in last time, for the log.</summary>
    public static IReadOnlyList<string> Searched { get; private set; } = Array.Empty<string>();

    /// <summary>Why the last attempt failed, when it found the files but couldn't load them.</summary>
    public static string? Problem { get; private set; }

    /// <summary>
    /// Find and load it (Windows only). True once it's loaded; again on later calls. <paramref name="configured"/>
    /// is settings.json's msfs.simConnect.
    /// </summary>
    public static bool TryLoad(string? configured)
    {
        if (!OperatingSystem.IsWindows()) return false;
        lock (Gate)
        {
            if (Loaded) return true;
            var folders = SimConnectSearch.Folders(configured, Environment.GetEnvironmentVariable, AppContext.BaseDirectory);
            Searched = folders;
            Problem = null;
            if (SimConnectSearch.Find(folders, File.Exists) is not { } found) return false;

            try
            {
                // SimConnect.dll first, by its full path: the wrapper asks Windows for it by name, and gets this one.
                // The folder is also added to the DLL search path for anything it loads in turn.
                SetDllDirectoryW(Path.GetDirectoryName(found.Native));
                NativeLibrary.Load(found.Native);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                Problem = $"{found.Native} couldn't be loaded ({ex.Message}). It needs to be the 64-bit one from the MSFS 2024 SDK.";
                return false;
            }

            _managed = found.Managed;
            if (!_hooked)
            {
                AssemblyLoadContext.Default.Resolving += Resolve;
                _hooked = true;
            }
            Folder = found.Folder;
            return true;
        }
    }

    private static Assembly? Resolve(AssemblyLoadContext context, AssemblyName name) =>
        string.Equals(name.Name, AssemblyName, StringComparison.OrdinalIgnoreCase) && _managed is { } path
            ? context.LoadFromAssemblyPath(path)
            : null;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectoryW(string? path);
}
