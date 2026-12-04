using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>X-Plane's actions: commands (run once, or held), and datarefs (set, step, toggle; one element of an array).</summary>
public class XplaneActionsTests
{
    [Fact]
    public void cmd_parses_as_an_xplane_command()
    {
        var a = ActionSpec.Parse("cmd:sim/radios/com1_standy_flip");   // X-Plane's own spelling of "standby"

        Assert.Equal(ActionKind.Command, a.Kind);
        Assert.Equal("sim/radios/com1_standy_flip", a.Name);
        Assert.Equal(SimFamily.XPlane, a.Family);
    }

    [Fact]
    public void cmd_begin_and_cmd_end_hold_and_let_go()
    {
        Assert.Equal(ActionKind.CommandBegin, ActionSpec.Parse("cmd-begin:sim/a").Kind);
        Assert.Equal(ActionKind.CommandEnd, ActionSpec.Parse("cmd-end:sim/a").Kind);
    }

    [Fact]
    public void dref_with_an_element()
    {
        var a = ActionSpec.Parse("dref:sim/cockpit2/switches/panel_brightness_ratio[2]=0.5");

        Assert.Equal(ActionKind.DrefSet, a.Kind);
        Assert.Equal("sim/cockpit2/switches/panel_brightness_ratio", a.Name);
        Assert.Equal(2, a.Index);
        Assert.Equal(0.5, a.Value);
    }

    [Fact]
    public void dref_without_an_element_has_index_minus_1()
    {
        Assert.Equal(-1, ActionSpec.Parse("dref:sim/a=1").Index);
    }

    [Fact]
    public void dref_step_defaults_to_the_0_to_1_range()
    {
        var a = ActionSpec.Parse("dref-step:sim/b[0]=0.1");

        Assert.Equal(ActionKind.DrefStep, a.Kind);
        Assert.Equal("sim/b", a.Name);
        Assert.Equal(0, a.Index);
        Assert.Equal(0.1, a.Value);
        Assert.Equal(0, a.Min);
        Assert.Equal(1, a.Max);
    }

    [Fact]
    public void dref_step_with_a_range()
    {
        Assert.Equal(100, ActionSpec.Parse("dref-step:sim/b=5:0:100").Max);
    }

    [Fact]
    public void dref_toggle_with_an_element()
    {
        var a = ActionSpec.Parse("dref-toggle:sim/c[1]");

        Assert.Equal(ActionKind.DrefToggle, a.Kind);
        Assert.Equal(1, a.Index);
    }

    [Theory]
    [InlineData("cmd:sim/a")]
    [InlineData("cmd-begin:sim/a")]
    [InlineData("cmd-end:sim/a")]
    [InlineData("dref:sim/b[2]=0.5")]
    [InlineData("dref-step:sim/b=0.1:0:1")]
    [InlineData("dref-toggle:sim/c")]
    public void round_trips_through_ToString(string action)
    {
        Assert.Equal(action, ActionSpec.Parse(action).ToString());
    }

    [Theory]
    [InlineData("dref:sim/b[x]=1")]   // the element isn't a number
    [InlineData("cmd:")]              // no name
    public void bad_xplane_actions_are_rejected(string action)
    {
        Assert.Throws<FormatException>(() => ActionSpec.Parse(action));
    }

    [Fact]
    public void msfs_and_either_sim_actions()
    {
        Assert.Equal(SimFamily.Msfs, ActionSpec.Parse("event:COM_STBY_RADIO_SWAP").Family);
        Assert.Equal(SimFamily.Any, ActionSpec.PageNextAction.Family);
    }
}
