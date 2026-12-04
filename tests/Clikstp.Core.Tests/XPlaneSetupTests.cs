using Clikstp.Config;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>The installer's X-Plane work, on a made-up profile: finding X-Plane 12, the plugin folder, updates, removal.</summary>
public sealed class XPlaneSetupTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "clikstp-xp-" + Guid.NewGuid().ToString("N"));
    private string Local => Path.Combine(_root, "Local");
    private string Config => Path.Combine(_root, "Roaming", "CLIKSTP");
    private string Shipped => Path.Combine(_root, "app", "xplane");
    private string XPlane => Path.Combine(_root, "X-Plane 12");
    private string Plugin => Path.Combine(XPlane, "Resources", "plugins", "CLIKSTP");
    private bool _running;

    private XPlaneSetupContext Ctx => new(Local, Config, Shipped, () => _running);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    private void Ship(string version)
    {
        string dir = Path.Combine(Shipped, "CLIKSTP", "64");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "win.xpl"), version);
        File.WriteAllText(Path.Combine(Shipped, "CLIKSTP", "panel.ini.example"), "port=8780");
    }

    private void Install(params string[] folders)
    {
        Directory.CreateDirectory(Local);
        foreach (var f in folders) Directory.CreateDirectory(Path.Combine(f, "Resources", "plugins"));
        File.WriteAllText(Path.Combine(Local, XPlaneSetup.InstallsFile), string.Join("\n", folders.Select(f => f + "/")) + "\n");
    }

    [Fact]
    public void installs_listed_by_x_plane_are_found_if_they_still_exist()
    {
        Install(XPlane);
        File.AppendAllText(Path.Combine(Local, XPlaneSetup.InstallsFile), Path.Combine(_root, "gone") + "\n");
        Assert.Equal(new[] { XPlane }, XPlaneSetup.FindInstalls(Local));
    }

    [Fact]
    public void setup_puts_the_plugin_in_and_an_update_keeps_panel_ini_only()
    {
        Install(XPlane);
        Ship("0.2.0");
        Assert.Equal(XPlaneSetup.Ok, XPlaneSetup.Install(Ctx).ExitCode);
        Assert.Equal("0.2.0", File.ReadAllText(Path.Combine(Plugin, "64", "win.xpl")));

        File.WriteAllText(Path.Combine(Plugin, "panel.ini"), "port=9000");
        File.WriteAllText(Path.Combine(Plugin, "stale.txt"), "old");
        Ship("0.3.0");
        XPlaneSetup.Install(Ctx);

        Assert.Equal("0.3.0", File.ReadAllText(Path.Combine(Plugin, "64", "win.xpl")));
        Assert.Equal("port=9000", File.ReadAllText(Path.Combine(Plugin, "panel.ini")));
        Assert.False(File.Exists(Path.Combine(Plugin, "stale.txt")));
    }

    [Fact]
    public void nothing_changes_while_x_plane_runs_or_without_it()
    {
        Ship("0.2.0");
        Assert.Equal(XPlaneSetup.NoSim, XPlaneSetup.Install(Ctx).ExitCode);
        Install(XPlane);
        _running = true;
        Assert.Equal(XPlaneSetup.SimIsRunning, XPlaneSetup.Install(Ctx).ExitCode);
        Assert.False(Directory.Exists(Plugin));
    }

    [Fact]
    public void remove_takes_only_our_plugin()
    {
        Install(XPlane);
        Ship("0.2.0");
        Directory.CreateDirectory(Path.Combine(XPlane, "Resources", "plugins", "XPUIPC"));
        XPlaneSetup.Install(Ctx);

        Assert.Equal(XPlaneSetup.Ok, XPlaneSetup.Remove(Ctx).ExitCode);

        Assert.False(Directory.Exists(Plugin));
        Assert.True(Directory.Exists(Path.Combine(XPlane, "Resources", "plugins", "XPUIPC")));
        Assert.False(File.Exists(XPlaneSetup.RecordFile(Config)));
    }
}
