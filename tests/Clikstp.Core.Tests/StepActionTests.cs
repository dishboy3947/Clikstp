using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The "step:NAME=amount" action: nudge an MSFS input event's level (a light dimmer, say) up or down within a range.
/// (In LegacyChecks this section was headed "X-Plane Level Stepper", but step: is the MSFS action; X-Plane's is
/// dref-step:, in XplaneActionsTests.)
/// </summary>
public class StepActionTests
{
    [Fact]
    public void step_defaults_to_the_0_to_1_range()
    {
        var step = ActionSpec.Parse("step:LIGHTING_CABIN_LIGHT_INTENSITY=-0.05");

        Assert.Equal(ActionKind.InputStep, step.Kind);
        Assert.Equal("LIGHTING_CABIN_LIGHT_INTENSITY", step.Name);
        Assert.Equal(-0.05, step.Value);
        Assert.Equal(0, step.Min);
        Assert.Equal(1, step.Max);
    }

    [Fact]
    public void step_with_its_own_range()
    {
        var step = ActionSpec.Parse("step:SOME_LEVEL=5:0:100");

        Assert.Equal(ActionKind.InputStep, step.Kind);
        Assert.Equal(5, step.Value);
        Assert.Equal(0, step.Min);
        Assert.Equal(100, step.Max);
    }

    [Fact]
    public void step_round_trips_through_ToString()
    {
        var step = ActionSpec.Parse("step:SOME_LEVEL=5:0:100");

        Assert.Equal(step, ActionSpec.Parse(step.ToString()));
    }

    [Theory]
    [InlineData("step:X=0")]       // a step of 0 does nothing
    [InlineData("step:X=1:5:5")]   // an empty range
    [InlineData("step:X=1:2")]     // a range needs both min and max
    [InlineData("step:=1")]        // no name
    public void bad_steps_are_rejected(string action)
    {
        Assert.Throws<FormatException>(() => ActionSpec.Parse(action));
    }
}
