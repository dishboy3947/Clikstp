namespace Clikstp.Core;

/// <summary>
/// Where to find MSFS's SimConnect client: SimConnect.dll and its .NET wrapper, from the MSFS 2024 SDK. Releases ship
/// both next to the app (the source repository never holds them); a user's own SDK can stand in. This is only the
/// search (which folders, in which order, what counts as found); the MSFS project does the loading.
/// </summary>
public static class SimConnectSearch
{
    public const string NativeName = "SimConnect.dll";
    public const string ManagedName = "Microsoft.FlightSimulator.SimConnect.dll";

    /// <summary>The SDK installer's default folder, and the variable it sets to wherever it was installed.</summary>
    public const string DefaultSdk = @"C:\MSFS 2024 SDK";
    public const string SdkVariable = "MSFS2024_SDK";

    /// <param name="Folder">The folder searched that had them.</param>
    /// <param name="Native">SimConnect.dll.</param>
    /// <param name="Managed">Microsoft.FlightSimulator.SimConnect.dll: in managed\ under the native one (the SDK's
    /// layout), or beside it.</param>
    public sealed record Found(string Folder, string Native, string Managed);

    /// <summary>
    /// The folders to look in, in order: the one set in settings.json (msfs.simConnect: a deliberate choice wins), the
    /// app's own folder (where releases ship them), then the SDK the MSFS2024_SDK variable names and the SDK's default
    /// folder. Each SDK one may be the SDK folder itself, its "SimConnect SDK" folder or that folder's "lib".
    /// </summary>
    public static IReadOnlyList<string> Folders(string? configured, Func<string, string?> environment, string appFolder)
    {
        var folders = new List<string>();
        void Add(string f) { if (!folders.Contains(f, StringComparer.OrdinalIgnoreCase)) folders.Add(f); }
        void AddSdk(string root) { Add(root); Add(Path.Combine(root, "lib")); Add(Path.Combine(root, "SimConnect SDK", "lib")); }

        if (!string.IsNullOrWhiteSpace(configured)) AddSdk(Environment.ExpandEnvironmentVariables(configured.Trim().Trim('"')));
        Add(appFolder);
        if (environment(SdkVariable) is { Length: > 0 } sdk) AddSdk(sdk);
        AddSdk(DefaultSdk);
        return folders;
    }

    /// <summary>The first folder with both files, or null.</summary>
    public static Found? Find(IEnumerable<string> folders, Func<string, bool> exists)
    {
        foreach (var folder in folders)
        {
            string native = Path.Combine(folder, NativeName);
            if (!exists(native)) continue;
            foreach (var managed in new[] { Path.Combine(folder, "managed", ManagedName), Path.Combine(folder, ManagedName) })
                if (exists(managed)) return new Found(folder, native, managed);
        }
        return null;
    }

    /// <summary>What to tell someone whose SimConnect wasn't found.</summary>
    public static string MissingMessage =>
        "MSFS needs SimConnect (SimConnect.dll and Microsoft.FlightSimulator.SimConnect.dll), which should be in CLIKSTP's " +
        "folder: reinstalling CLIKSTP puts them back. Or install the MSFS 2024 SDK (in MSFS 2024: Developer Mode, then " +
        "the SDK's Core download in its Help menu) and, if it isn't in " + DefaultSdk + ", set msfs.simConnect in " +
        "settings.json to its folder. CLIKSTP picks it up as soon as it's there.";
}
