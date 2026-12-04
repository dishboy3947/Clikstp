using Clikstp.Core;
using Clikstp.Core.Avionics;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// Requirements on an L-var's value ("L:NAME!=1"): a GPS tool that hides while its unit is switched off. And unit
/// tools, offered while the avionics catalog says their unit is on.
/// </summary>
public class ValueRequirementsTests
{
    [Fact]
    public void not_equal_parses()
    {
        Assert.True(Requirement.TryParseValue("L:XMLVAR_GPS_DISABLED_AS530_1!=1", out var name, out var equals, out var value));
        Assert.Equal("XMLVAR_GPS_DISABLED_AS530_1", name);
        Assert.False(equals);
        Assert.Equal(1, value);
    }

    [Fact]
    public void equal_parses_with_a_decimal()
    {
        Assert.True(Requirement.TryParseValue("L:FOO==2.5", out var name, out var equals, out var value));
        Assert.Equal("FOO", name);
        Assert.True(equals);
        Assert.Equal(2.5, value);
    }

    [Theory]
    [InlineData("L:FOO")]              // the L-var only has to exist
    [InlineData("AS530_GPS_INNER")]    // an input event has to exist
    public void presence_requirements_arent_value_requirements(string requirement)
    {
        Assert.False(Requirement.TryParseValue(requirement, out _, out _, out _));
    }

    [Fact]
    public void a_gps_tool_hides_while_its_unit_is_switched_off()
    {
        var sim = new FakeSim();
        var controller = new ToolController(ToolConfigLoader.Parse("""
            { "tools": [
              { "id": "com1", "label": "COM 1", "left": { "cw": "event:X" } },
              { "id": "gns530", "label": "GNS 530", "requires": [ "AS530_GPS_INNER", "L:XMLVAR_GPS_DISABLED_AS530_1!=1" ],
                "left": { "cw": "event:X" } } ] }
            """), sim, new FakeFeedback());
        bool Offered() => controller.Available.Any(t => t.Id == "gns530");

        sim.Connect("AS530_GPS_INNER");
        Assert.True(Offered());                                       // value not known yet: offered
        Assert.Contains("XMLVAR_GPS_DISABLED_AS530_1", sim.Watched);  // ...and the L-var is watched

        sim.SetLVar("XMLVAR_GPS_DISABLED_AS530_1", 1);
        Assert.False(Offered());

        sim.SetLVar("XMLVAR_GPS_DISABLED_AS530_1", 0);
        Assert.True(Offered());
    }

    [Fact]
    public void a_unit_tool_is_offered_while_its_unit_is_on()
    {
        var sim = new FakeSim();
        var feedback = new FakeFeedback();
        var controller = new ToolController(ToolConfigLoader.Parse("""
            { "tools": [ { "id": "com1", "label": "COM 1", "left": { "cw": "event:X" } },
                         { "id": "gns530", "label": "GNS 530", "unit": "gns530", "left": { "cw": "input:{unit}_GPS_OUTER=1" } } ] }
            """), sim, feedback);
        sim.Connect("AS530_GPS_INNER");

        Assert.DoesNotContain(controller.Available, t => t.Id == "gns530");   // no unit source yet: never offered

        controller.ActiveUnit = id => id == "gns530" ? new UnitVariant("v", "AS530_GPS_INNER", "AS530", null, null, null) : null;
        controller.RefreshAvailability();

        Assert.True(controller.SelectToolForKeys("gns530"));
        Assert.Equal("gns530", controller.Current?.Id);
        Assert.StartsWith("GNS 530", feedback.Selected.Last());
        Assert.False(controller.SelectToolForKeys("g1000"));                 // no tool for that family
    }
}
