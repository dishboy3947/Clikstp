using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Intrinsics.Arm;
using System.Text;
using System.Threading.Tasks;

using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

public class TrayAppTests
{
    private App.Tray.TrayState _app = new(true, true, true, true, "COM 1", 8780, false);
    
    [Fact]
    public void tray_state_tests()
    {
        Assert.Equal("CLIKSTP: sim connected, pad connected, COM 1", App.Tray.TrayModel.Tooltip(_app));

        var noBridge = _app with { BridgeAnswering = false };
        Assert.Contains("no bridge", App.Tray.TrayModel.Tooltip(noBridge));

        var noSim = _app with { SimConnected = false };
        Assert.Equal("CLIKSTP: waiting for the sim, pad connected", App.Tray.TrayModel.Tooltip(noSim));

        var notRunning = _app with {  Running = false };
        Assert.Equal("CLIKSTP: stopped", App.Tray.TrayModel.Tooltip(notRunning));
    }

    [Fact]
    public void tooltip_fits_windows_test()
    {
        var longTooltip = Clikstp.App.Tray.TrayModel.Tooltip(_app with { Tool = new string('x', 300) });
        Assert.Equal(App.Tray.TrayModel.MaxTooltip, longTooltip.Length);
    }

    [Fact]
    public void menu_layout_test()
    {
        var menu = App.Tray.TrayModel.Menu(_app);
        
        // Unique menu IDs assertion
        int menuItemCount = menu.Count(i => i.Command is not null);

        Assert.Equal(App.Tray.TrayCommand.Open, menu[0].Command);
        Assert.True(menu[0].Bold);
        Assert.True(menu[0].Enabled);
        Assert.Equal(App.Tray.TrayCommand.Quit, menu.Last().Command);
        Assert.StartsWith("Stop", menu.Single(i => i.Command == App.Tray.TrayCommand.StartStop).Text);
        Assert.True(App.Tray.TrayModel.Menu(_app with { Running = false }).Single(i => i.Command == App.Tray.TrayCommand.StartStop).Text == "Start");
        Assert.True(
            App.Tray.TrayModel.Menu(_app with { StartsWithWindows = true })
            .Single(i => i.Command == App.Tray.TrayCommand.StartWithWindows).Checked
        );

        Assert.Equal(menuItemCount, menu.Where(i => i.Command is not null)
            .Select(i => (int)i.Command!).Distinct().Count());
    }

    [Fact]
    public void tray_app_disconnected_tests()
    {
        var noWeb = App.Tray.TrayModel.Menu(_app with { WebPort = null });

        // Open items greyed out when the web server is unreachable
        Assert.False(noWeb[0].Enabled);
        Assert.False(noWeb[1].Enabled);
    }

    [Fact]
    public void tray_app_web_connectivity_tests()
    {
        string exploreUrl = "http://127.0.0.1:8780/explore";
        Assert.Equal(exploreUrl, App.Tray.TrayModel.PageUrl(_app, "explore"));

        Assert.Null(App.Tray.TrayModel.PageUrl(_app with { WebPort = null }));
    }

    [Fact]
    public async Task Second_mutex_copy_sees_the_first_one_running()
    {
        string dir = Path.Combine(Path.GetTempPath(), "clikstp-single-" + Guid.NewGuid().ToString("n"));

        using var first = App.Tray.SingleInstance.Claim(dir, () => { });
        Assert.True(first.IsFirst);

        // The second claim must come from another thread: a mutex is owned by a thread, and the thread that already
        // owns it would just get it again.
        bool secondIsFirst = await Task.Run(() =>
        {
            using var second = App.Tray.SingleInstance.Claim(dir, () => { });
            return second.IsFirst;
        });

        Assert.False(secondIsFirst);
    }

    [Fact]
    public void later_mutex_assumes_isfirst_role()
    {
        string dir = Path.Combine(Path.GetTempPath(), "clikstp-single-" + Guid.NewGuid().ToString("n"));
        var first = App.Tray.SingleInstance.Claim(dir, () => { });
        Assert.True(first.IsFirst);

        first.Dispose();

        using var later = App.Tray.SingleInstance.Claim(dir, () => { });
        Assert.True(later.IsFirst);
    }

    [Fact]
    public void Id_ignores_a_trailing_slash()
    {
        Assert.Equal(App.Tray.SingleInstance.Id("/tmp/a"), App.Tray.SingleInstance.Id("/tmp/a/"));
    }

    [Fact]
    public void Different_folders_get_different_ids()
    {
        Assert.NotEqual(App.Tray.SingleInstance.Id("/tmp/a"), App.Tray.SingleInstance.Id("/tmp/b"));
    }
}