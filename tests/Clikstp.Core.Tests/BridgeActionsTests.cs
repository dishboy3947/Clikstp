using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>The actions that go through the WASM bridge: L-vars, H: and B: events, calculator code.</summary>
public class BridgeActionsTests
{
    [Fact]
    public void lvar_parses()
    {
        var a = ActionSpec.Parse("lvar:A2A_G5_1_BRIGHTNESS=0.5");

        Assert.Equal(ActionKind.LVarSet, a.Kind);
        Assert.Equal("A2A_G5_1_BRIGHTNESS", a.Name);
        Assert.Equal(0.5, a.Value);
    }

    [Theory]
    [InlineData("lvar:L:FOO=1", "FOO")]
    [InlineData("hvar:H:AS530_CLR_Push", "AS530_CLR_Push")]
    [InlineData("bvar:B:AS5_a2amod_1_Knob_Button_Push", "AS5_a2amod_1_Knob_Button_Push")]
    public void the_L_H_and_B_prefixes_are_dropped(string action, string name)
    {
        Assert.Equal(name, ActionSpec.Parse(action).Name);
    }

    [Fact]
    public void hvar_and_bvar_kinds()
    {
        Assert.Equal(ActionKind.HEvent, ActionSpec.Parse("hvar:X").Kind);
        Assert.Equal(ActionKind.BEvent, ActionSpec.Parse("bvar:X").Kind);
    }

    [Fact]
    public void lvar_step_defaults_to_the_0_to_1_range()
    {
        var a = ActionSpec.Parse("lvar-step:FOO=0.1");

        Assert.Equal(ActionKind.LVarStep, a.Kind);
        Assert.Equal("FOO", a.Name);
        Assert.Equal(0.1, a.Value);
        Assert.Equal(0, a.Min);
        Assert.Equal(1, a.Max);
    }

    [Fact]
    public void lvar_step_with_its_own_range_and_an_L_prefix()
    {
        var a = ActionSpec.Parse("lvar-step:L:FOO=-5:0:100");

        Assert.Equal(ActionKind.LVarStep, a.Kind);
        Assert.Equal("FOO", a.Name);
        Assert.Equal(-5, a.Value);
        Assert.Equal(100, a.Max);
    }

    [Fact]
    public void calc_keeps_the_code_trimmed()
    {
        var a = ActionSpec.Parse("calc: 1 (>L:X) ");

        Assert.Equal(ActionKind.Calc, a.Kind);
        Assert.Equal("1 (>L:X)", a.Name);
    }

    [Fact]
    public void step_is_still_an_input_step()
    {
        Assert.Equal(ActionKind.InputStep, ActionSpec.Parse("step:LIGHTING_PANEL_LIGHT_INTENSITY=0.1").Kind);
    }

    [Theory]
    [InlineData("hvar:X", true)]
    [InlineData("bvar:X", true)]
    [InlineData("input:X=1", false)]
    public void which_actions_need_the_bridge(string action, bool needsBridge)
    {
        Assert.Equal(needsBridge, ActionSpec.Parse(action).NeedsBridge);
    }

    [Theory]
    [InlineData("lvar:FOO=0.5")]
    [InlineData("lvar-step:FOO=0.1:0:1")]
    [InlineData("hvar:FOO")]
    [InlineData("bvar:FOO")]
    [InlineData("calc:1 (>L:X)")]
    public void round_trips_through_ToString(string action)
    {
        Assert.Equal(action, ActionSpec.Parse(action).ToString());
    }

    [Theory]
    [InlineData("lvar:FOO")]          // no value
    [InlineData("lvar:FOO BAR=1")]    // a space in the name
    [InlineData("hvar:")]             // no name
    [InlineData("calc:  ")]           // no code
    [InlineData("lvar-step:FOO=0")]   // a step of 0
    public void bad_bridge_actions_are_rejected(string action)
    {
        Assert.Throws<FormatException>(() => ActionSpec.Parse(action));
    }
}
