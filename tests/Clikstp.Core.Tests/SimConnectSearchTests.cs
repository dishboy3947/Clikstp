using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// Where the app looks for MSFS's SimConnect: a setting first, then the copy shipped next to the app, then an MSFS 2024
/// SDK. Paths are built with Path.Combine, so the checks hold on any OS.
/// </summary>
public class SimConnectSearchTests
{
    private static readonly string App = Path.Combine("apps", "CLIKSTP");
    private static string Lib(params string[] root) => Path.Combine(Path.Combine(root), "SimConnect SDK", "lib");
    private static Func<string, string?> Env(string? sdk) => n => n == SimConnectSearch.SdkVariable ? sdk : null;

    [Fact]
    public void the_setting_comes_first_then_the_apps_own_copy_then_the_sdk_variable_then_the_default()
    {
        var folders = SimConnectSearch.Folders("D:\\Sims\\SDK", Env("E:\\MSFS 2024 SDK"), App).ToList();

        Assert.Equal("D:\\Sims\\SDK", folders[0]);
        int setting = folders.IndexOf(Lib("D:\\Sims\\SDK"));
        int app = folders.IndexOf(App);
        int variable = folders.IndexOf(Lib("E:\\MSFS 2024 SDK"));
        int fallback = folders.IndexOf(Lib(SimConnectSearch.DefaultSdk));
        Assert.True(setting >= 0 && setting < app && app < variable && variable < fallback, string.Join(" | ", folders));
    }

    [Fact]
    public void the_copy_shipped_with_the_app_wins_over_an_installed_sdk()
    {
        string lib = Lib(SimConnectSearch.DefaultSdk);
        var files = new HashSet<string>
        {
            Path.Combine(App, "SimConnect.dll"), Path.Combine(App, "Microsoft.FlightSimulator.SimConnect.dll"),
            Path.Combine(lib, "SimConnect.dll"), Path.Combine(lib, "managed", "Microsoft.FlightSimulator.SimConnect.dll"),
        };

        Assert.Equal(App, SimConnectSearch.Find(SimConnectSearch.Folders(null, Env(null), App), files.Contains)?.Folder);
    }

    [Fact]
    public void no_setting_and_no_variable_tries_the_app_then_the_default_sdk()
    {
        var folders = SimConnectSearch.Folders("  ", Env(null), App);

        Assert.Equal(App, folders[0]);
        Assert.Contains(Lib(SimConnectSearch.DefaultSdk), folders);
    }

    [Fact]
    public void the_sdk_layout_is_found_from_the_sdk_folder()
    {
        string lib = Lib("D:\\Sims\\SDK");
        var files = new HashSet<string> { Path.Combine(lib, "SimConnect.dll"), Path.Combine(lib, "managed", "Microsoft.FlightSimulator.SimConnect.dll") };

        var found = SimConnectSearch.Find(SimConnectSearch.Folders("D:\\Sims\\SDK", Env(null), App), files.Contains);

        Assert.NotNull(found);
        Assert.Equal(lib, found!.Folder);
        Assert.Equal(Path.Combine(lib, "managed", "Microsoft.FlightSimulator.SimConnect.dll"), found.Managed);
    }

    [Fact]
    public void both_files_side_by_side_count_too()
    {
        var files = new HashSet<string> { Path.Combine(App, "SimConnect.dll"), Path.Combine(App, "Microsoft.FlightSimulator.SimConnect.dll") };

        Assert.Equal(App, SimConnectSearch.Find(SimConnectSearch.Folders(null, Env(null), App), files.Contains)?.Folder);
    }

    [Fact]
    public void one_file_alone_is_not_enough()
    {
        string lib = Lib(SimConnectSearch.DefaultSdk);
        var onlyNative = new HashSet<string> { Path.Combine(lib, "SimConnect.dll") };
        var onlyManaged = new HashSet<string> { Path.Combine(lib, "managed", "Microsoft.FlightSimulator.SimConnect.dll") };
        var folders = SimConnectSearch.Folders(null, Env(null), App);

        Assert.Null(SimConnectSearch.Find(folders, onlyNative.Contains));
        Assert.Null(SimConnectSearch.Find(folders, onlyManaged.Contains));
    }

    [Fact]
    public void the_first_folder_that_has_them_wins()
    {
        string mine = Lib("D:\\Sims\\SDK"), fallback = Lib(SimConnectSearch.DefaultSdk);
        var files = new HashSet<string>
        {
            Path.Combine(mine, "SimConnect.dll"), Path.Combine(mine, "managed", "Microsoft.FlightSimulator.SimConnect.dll"),
            Path.Combine(fallback, "SimConnect.dll"), Path.Combine(fallback, "managed", "Microsoft.FlightSimulator.SimConnect.dll"),
        };

        Assert.Equal(mine, SimConnectSearch.Find(SimConnectSearch.Folders("D:\\Sims\\SDK", Env(null), App), files.Contains)?.Folder);
    }

    [Fact]
    public void the_build_ships_both_dlls_next_to_the_exe_but_the_repo_never_holds_them()
    {
        string msfs = File.ReadAllText(Repo.File("src", "Clikstp.Msfs", "Clikstp.Msfs.csproj"));
        Assert.Contains("<Private>true</Private>", msfs);
        Assert.Contains("<Link>SimConnect.dll</Link>", msfs);

        var ignored = File.ReadAllLines(Repo.File(".gitignore")).Select(l => l.Trim()).ToList();
        Assert.Contains("SimConnect.dll", ignored);
        Assert.Contains("Microsoft.FlightSimulator.SimConnect.dll", ignored);
        string root = Path.GetDirectoryName(Repo.File(".gitignore"))!;
        var committed = Directory.EnumerateFiles(root, "*SimConnect*.dll", SearchOption.AllDirectories)
            .Where(f => !f.StartsWith(Path.Combine(root, "artifacts") + Path.DirectorySeparatorChar))   // release builds (git-ignored)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        Assert.Empty(committed);
    }
}
