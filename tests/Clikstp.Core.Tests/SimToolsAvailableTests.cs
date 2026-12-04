using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// MSFS and X-Plane at once: whichever sim connects first keeps the pad until it closes; the other's tools are hidden
/// and its actions and readouts dropped.
/// </summary>
public class SimToolsAvailableTests
{
    private readonly ToolSet _set = ToolConfigLoader.Parse("""
        { "tools": [
          { "id": "com1", "label": "COM 1", "left": { "cw": "event:COM_RADIO_WHOLE_INC", "press": "page:next" } },
          { "id": "xp-com1", "label": "COM 1", "left": { "cw": "cmd:sim/radios/stby_com1_coarse_up" } },
          { "id": "xp-light", "label": "Light", "left": { "cw": "dref-step:sim/light[0]=0.1" } }
        ] }
        """);

    private readonly FakeFeedback _feedback = new();
    private readonly FakeSim _msfs = new();
    private readonly FakeSim _xp = new() { Family = SimFamily.XPlane };
    private readonly SimSwitch _sims;
    private readonly ToolController _controller;

    public SimToolsAvailableTests()
    {
        _sims = new SimSwitch(_msfs, _xp);
        _controller = new ToolController(_set, _sims, _feedback);
    }

    private string Offered => string.Join(",", _controller.Available.Select(t => t.Id));

    [Fact]
    public void nothing_connected_no_tools()
    {
        Assert.Empty(_controller.Available);
    }

    [Fact]
    public void xplane_offers_its_tools_only_and_only_those_whose_names_it_has()
    {
        _xp.Connect("sim/radios/stby_com1_coarse_up");

        Assert.Same(_xp, _sims.Active);
        Assert.Equal("xp-com1", Offered);
    }

    [Fact]
    public void a_dataref_element_counts_by_its_datarefs_name()
    {
        _xp.Connect("sim/radios/stby_com1_coarse_up", "sim/light");

        Assert.Equal("xp-com1,xp-light", Offered);
    }

    [Fact]
    public void actions_go_to_xplane_and_an_msfs_action_is_dropped()
    {
        _xp.Connect("sim/radios/stby_com1_coarse_up");

        _controller.Handle(new DeviceInput(_set.Controls.Left, InputKind.Cw));
        Assert.Single(_xp.Executed);
        Assert.Empty(_msfs.Executed);

        _sims.Execute(ActionSpec.Parse("event:COM_RADIO_WHOLE_INC"));
        Assert.Single(_xp.Executed);
        Assert.Empty(_msfs.Executed);
    }

    [Fact]
    public void the_first_sim_keeps_the_pad_until_it_closes()
    {
        _xp.Connect("sim/radios/stby_com1_coarse_up", "sim/light");

        _msfs.Connect();                       // MSFS starting too changes nothing
        Assert.Same(_xp, _sims.Active);
        Assert.Same(_msfs, _sims.Ignored);
        Assert.Equal("xp-com1,xp-light", Offered);

        _xp.Disconnect();                      // X-Plane closes: MSFS takes over
        Assert.Same(_msfs, _sims.Active);
        Assert.Null(_sims.Ignored);
        Assert.Equal("com1", Offered);

        _xp.Connect("sim/radios/stby_com1_coarse_up");
        Assert.Same(_msfs, _sims.Active);      // now X-Plane is the one ignored
        Assert.Same(_xp, _sims.Ignored);

        _msfs.Disconnect();
        Assert.Same(_xp, _sims.Active);        // back to X-Plane when MSFS goes
    }

    [Fact]
    public void readouts_from_the_sim_that_isnt_active_are_dropped()
    {
        _xp.Connect("sim/radios/stby_com1_coarse_up");
        _msfs.Connect();

        _xp.Raise("com1", "121.500 / 118.000");
        _msfs.Raise("com1", "999.000 / 999.000");

        Assert.DoesNotContain(_feedback.Readouts, r => r.Contains("999"));
    }
}
