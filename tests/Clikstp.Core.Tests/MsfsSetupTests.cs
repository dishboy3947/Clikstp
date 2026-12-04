using System.Text;
using Clikstp.Config;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The installer's MSFS work, on a made-up user profile in a temp folder: finding the sim from UserCfg.opt, putting the
/// bridge and panel packages in its Community folder (or a chosen one), the exe.xml entry, updates, and removal.
/// </summary>
public sealed class MsfsSetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clikstp-setup-" + Guid.NewGuid().ToString("N"));
    private string AppData => Path.Combine(_root, "Roaming");
    private string LocalAppData => Path.Combine(_root, "Local");
    private string Config => Path.Combine(AppData, "CLIKSTP");
    private string Shipped => Path.Combine(_root, "app", "msfs");
    private string Exe => Path.Combine(_root, "app", "CLIKSTP.exe");
    private string SteamDir => Path.Combine(AppData, MsfsAddons.SteamFolder);
    private string Packages => Path.Combine(_root, "MSFS Packages");
    private bool _simRunning;

    private MsfsSetupContext Ctx => new(AppData, LocalAppData, Config, Shipped, Exe, () => _simRunning);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void SteamSim(string? exeXml = null)
    {
        Directory.CreateDirectory(SteamDir);
        Directory.CreateDirectory(Path.Combine(Packages, "Community"));
        File.WriteAllText(Path.Combine(SteamDir, "UserCfg.opt"),
            "Version 75\n{Graphics\n\tTextureMaxLoad 6\n}\nInstalledPackagesPath \"" + Packages + "\"\n");
        if (exeXml is not null) File.WriteAllText(Path.Combine(SteamDir, "exe.xml"), exeXml);
    }

    private void Package(string parent, string name, string version, string file = "a.txt")
    {
        string dir = Path.Combine(parent, name);
        Directory.CreateDirectory(Path.Combine(dir, "html_ui"));
        File.WriteAllText(Path.Combine(dir, "manifest.json"), "{ \"title\": \"" + name + "\", \"package_version\": \"" + version + "\" }");
        File.WriteAllText(Path.Combine(dir, "html_ui", file), version);
    }

    private string Community => Path.Combine(Packages, "Community");

    [Fact]
    public void the_packages_folder_is_the_last_InstalledPackagesPath_line()
    {
        Assert.Equal(@"D:\MSFS 2024", MsfsAddons.PackagesPath("Version 75\nInstalledPackagesPath \"C:\\old\"\nInstalledPackagesPath \"D:\\MSFS 2024\"\n"));
        Assert.Null(MsfsAddons.PackagesPath("Version 75\n{Graphics\n}\n"));
    }

    [Fact]
    public void steam_and_store_config_folders_are_where_msfs_2024_keeps_them()
    {
        var folders = MsfsAddons.ConfigFolders("R", "L").ToList();
        Assert.Equal(Path.Combine("R", "Microsoft Flight Simulator 2024"), folders[0].ConfigDir);
        Assert.Equal(Path.Combine("L", "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache"), folders[1].ConfigDir);
    }

    [Fact]
    public void versions_compare_as_numbers()
    {
        Assert.True(MsfsAddons.CompareVersions("0.10.0", "0.9.3") > 0);
        Assert.True(MsfsAddons.CompareVersions("0.2", "0.2.1") < 0);
        Assert.Equal(0, MsfsAddons.CompareVersions("1.0", "1.0.0"));
        Assert.True(MsfsAddons.CompareVersions(null, "0.0.1") < 0);
    }

    [Fact]
    public void the_addons_go_in_community_even_beside_a_community2024_folder()
    {
        Directory.CreateDirectory(Path.Combine(Packages, "Community2024"));
        Assert.Equal(Path.Combine(Packages, "Community"), MsfsAddons.CommunityFolder(Packages));
    }

    [Fact]
    public void setup_puts_the_packages_in_community_and_the_sim_starts_clikstp()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.1");
        Package(Shipped, "clikstp-bridge", "0.6.0");

        var r = MsfsSetup.Install(Ctx, null, startWithSim: true);

        Assert.Equal(MsfsSetup.Ok, r.ExitCode);
        Assert.Equal("0.2.1", MsfsAddons.PackageVersion(Path.Combine(Community, "clikstp-panel")));
        Assert.Equal("0.6.0", MsfsAddons.PackageVersion(Path.Combine(Community, "clikstp-bridge")));
        string xml = File.ReadAllText(Path.Combine(SteamDir, "exe.xml"));
        Assert.Equal(Exe, MsfsAddons.LaunchPath(xml));
        Assert.Contains("<CommandLine>--from-sim</CommandLine>", xml);
        Assert.Empty(Directory.GetDirectories(Community, ".*"));   // no temp folders left
    }

    [Fact]
    public void an_update_replaces_the_whole_package_so_no_old_file_stays()
    {
        SteamSim();
        Package(Community, "clikstp-panel", "0.2.0", file: "old.js");
        Package(Shipped, "clikstp-panel", "0.2.1", file: "new.js");

        MsfsSetup.Install(Ctx, null, startWithSim: null);

        string ui = Path.Combine(Community, "clikstp-panel", "html_ui");
        Assert.True(File.Exists(Path.Combine(ui, "new.js")));
        Assert.False(File.Exists(Path.Combine(ui, "old.js")));
    }

    [Fact]
    public void nothing_changes_while_the_sim_runs()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.1");
        _simRunning = true;

        var r = MsfsSetup.Install(Ctx, null, startWithSim: true);

        Assert.Equal(MsfsSetup.SimIsRunning, r.ExitCode);
        Assert.False(Directory.Exists(Path.Combine(Community, "clikstp-panel")));
        Assert.False(File.Exists(Path.Combine(SteamDir, "exe.xml")));
    }

    [Fact]
    public void no_sim_and_no_folder_says_so()
    {
        Package(Shipped, "clikstp-panel", "0.2.1");
        Assert.Equal(MsfsSetup.NoSim, MsfsSetup.Install(Ctx, null, startWithSim: true).ExitCode);
    }

    [Fact]
    public void a_chosen_folder_is_used_and_remembered_and_the_community_copy_goes()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.1");
        MsfsSetup.Install(Ctx, null, startWithSim: null);
        string mine = Path.Combine(_root, "My Addons");

        MsfsSetup.Install(Ctx, mine, startWithSim: null);
        Assert.True(MsfsAddons.IsPackage(Path.Combine(mine, "clikstp-panel")));
        Assert.False(Directory.Exists(Path.Combine(Community, "clikstp-panel")));

        // Running setup again without --addons keeps the chosen folder; "community" goes back.
        MsfsSetup.Install(Ctx, null, startWithSim: null);
        Assert.Equal(mine, MsfsSetup.ReadRecord(Config)!.AddonsFolder);
        MsfsSetup.Install(Ctx, "Community", startWithSim: null);
        Assert.True(MsfsAddons.IsPackage(Path.Combine(Community, "clikstp-panel")));
        Assert.False(Directory.Exists(Path.Combine(mine, "clikstp-panel")));
    }

    [Fact]
    public void other_addons_in_exe_xml_are_kept_and_the_original_is_backed_up()
    {
        const string theirs =
            "<?xml version=\"1.0\" encoding=\"Windows-1252\"?>\r\n" +
            "<SimBase.Document Type=\"SimConnect\" version=\"1,0\">\r\n" +
            "  <Descr>SimConnect</Descr>\r\n  <Filename>SimConnect.xml</Filename>\r\n  <Disabled>False</Disabled>\r\n" +
            "  <Launch.Addon>\r\n    <Name>Little Navconnect</Name>\r\n    <Disabled>False</Disabled>\r\n" +
            "    <Path>C:\\Programs\\Little Navconnect\\littlenavconnect.exe</Path>\r\n  </Launch.Addon>\r\n" +
            "</SimBase.Document>\r\n";
        SteamSim(theirs);
        string path = Path.Combine(SteamDir, "exe.xml");

        MsfsSetup.Install(Ctx, null, startWithSim: true);
        string added = MsfsAddons.ReadExeXml(path);
        Assert.Contains("Little Navconnect", added);
        Assert.Equal(Exe, MsfsAddons.LaunchPath(added));
        Assert.Equal(theirs, File.ReadAllText(path + ".clikstp-backup"));

        MsfsSetup.Install(Ctx, null, startWithSim: true);   // again: still one entry
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(MsfsAddons.ReadExeXml(path), "<Name>CLIKSTP</Name>"));

        MsfsSetup.Remove(Ctx);
        string removed = MsfsAddons.ReadExeXml(path);
        Assert.Contains("Little Navconnect", removed);
        Assert.Null(MsfsAddons.LaunchPath(removed));
    }

    [Fact]
    public void windows_1252_exe_xml_keeps_its_encoding()
    {
        string theirs = "<?xml version=\"1.0\" encoding=\"Windows-1252\"?>\r\n<SimBase.Document Type=\"SimConnect\" version=\"1,0\">\r\n" +
                        "  <Launch.Addon><Name>Caf\u00e9</Name><Path>C:\\Caf\u00e9\\x.exe</Path></Launch.Addon>\r\n</SimBase.Document>\r\n";
        Directory.CreateDirectory(SteamDir);
        Directory.CreateDirectory(Packages);
        File.WriteAllText(Path.Combine(SteamDir, "UserCfg.opt"), "InstalledPackagesPath \"" + Packages + "\"\n");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cp1252 = Encoding.GetEncoding(1252);
        string path = Path.Combine(SteamDir, "exe.xml");
        File.WriteAllBytes(path, cp1252.GetBytes(theirs));

        MsfsSetup.Install(Ctx, null, startWithSim: true);

        string back = cp1252.GetString(File.ReadAllBytes(path));
        Assert.Contains("Caf\u00e9", back);
        Assert.Contains("<Name>CLIKSTP</Name>", back);
    }

    [Fact]
    public void a_broken_exe_xml_is_left_alone()
    {
        SteamSim("<SimBase.Document><Launch.Addon>");
        var r = MsfsSetup.Install(Ctx, null, startWithSim: true);
        Assert.Equal(MsfsSetup.Failed, r.ExitCode);
        Assert.Equal("<SimBase.Document><Launch.Addon>", File.ReadAllText(Path.Combine(SteamDir, "exe.xml")));
    }

    [Fact]
    public void remove_also_takes_away_a_chosen_folder_once_empty()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.1");
        string mine = Path.Combine(_root, "My Addons", "CLIKSTP");
        MsfsSetup.Install(Ctx, mine, startWithSim: null);

        MsfsSetup.Remove(Ctx);

        Assert.False(Directory.Exists(mine));
        Assert.True(Directory.Exists(Community));
    }

    [Fact]
    public void remove_takes_only_what_setup_installed()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.1");
        Package(Community, "someone-elses-plane", "1.0.0");
        MsfsSetup.Install(Ctx, null, startWithSim: true);

        Assert.Equal(MsfsSetup.Ok, MsfsSetup.Remove(Ctx).ExitCode);

        Assert.False(Directory.Exists(Path.Combine(Community, "clikstp-panel")));
        Assert.True(Directory.Exists(Path.Combine(Community, "someone-elses-plane")));
        Assert.False(File.Exists(MsfsSetup.RecordFile(Config)));
    }

    [Fact]
    public void the_app_updates_older_copies_at_start_but_not_without_a_setup_or_while_the_sim_runs()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.0");
        Assert.Empty(MsfsSetup.Refresh(Ctx).Lines);   // never set up: nothing

        MsfsSetup.Install(Ctx, null, startWithSim: null);
        Directory.Delete(Path.Combine(Shipped, "clikstp-panel"), true);
        Package(Shipped, "clikstp-panel", "0.3.0");

        _simRunning = true;
        Assert.Equal(MsfsSetup.SimIsRunning, MsfsSetup.Refresh(Ctx).ExitCode);
        Assert.Equal("0.2.0", MsfsAddons.PackageVersion(Path.Combine(Community, "clikstp-panel")));

        _simRunning = false;
        Assert.Equal(MsfsSetup.Ok, MsfsSetup.Refresh(Ctx).ExitCode);
        Assert.Equal("0.3.0", MsfsAddons.PackageVersion(Path.Combine(Community, "clikstp-panel")));
    }

    [Fact]
    public void the_app_never_downgrades_a_newer_copy_at_start()
    {
        SteamSim();
        Package(Shipped, "clikstp-panel", "0.2.0");
        MsfsSetup.Install(Ctx, null, startWithSim: null);
        Directory.Delete(Path.Combine(Community, "clikstp-panel"), true);
        Package(Community, "clikstp-panel", "0.9.0");

        MsfsSetup.Refresh(Ctx);

        Assert.Equal("0.9.0", MsfsAddons.PackageVersion(Path.Combine(Community, "clikstp-panel")));
    }
}
