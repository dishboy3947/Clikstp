using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

public class AircraftMatchTests
{
    private const string G1000 = "Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP_G1000.acf";
    private const string SixPack = "Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf";

    [Fact]
    public void No_list_means_every_aircraft()
    {
        Assert.True(AircraftMatch.Matches(null, null));
        Assert.True(AircraftMatch.Matches(Array.Empty<string>(), SixPack));
    }

    [Fact]
    public void A_list_waits_until_the_aircraft_is_known()
    {
        Assert.False(AircraftMatch.Matches(new[] { "Cessna" }, null));
    }

    // One row per case: (patterns, which aircraft, expectation)
    // The test runner lists each row as its own result, so a failure
    // names the exact case. Patterns are one string split on the pipe
    // character because attribute args musts me constants.

    [Theory]
    [InlineData("Cessna_172SP_G1000.acf", G1000, true)]
    [InlineData("Cessna_172SP_G1000.acf", SixPack, false)]
    [InlineData("cessna_172sp_g1000", G1000, true)]
    [InlineData("*172*G1000*", G1000, true)]
    [InlineData("*Baron*", G1000, false)]
    [InlineData("!G1000", G1000, false)]
    [InlineData("!G1000", SixPack, true)]
    [InlineData("172|!G1000", SixPack, true)]
    [InlineData("172|!G1000", G1000, false)]
    public void Patterns_match_the_aircraft_path(string patterns, string aircraft, bool expected)
    {
        bool actual = AircraftMatch.Matches(patterns.Split('|'), aircraft);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Backslashes_match_like_slashes()
    {
        // MSFS paths use Windows convention of "\".
        // Patterns typically use "/".
        Assert.True(AircraftMatch.Matches(new[] { "Laminar Research/Cessna 172 SP" }, G1000.Replace('/', '\\')));
    }
}

// The same rule seen from the pad: which tools the controller
// offers in each 172.  Arrange/act/assert tests to flex
// the tools for some aircraft
public class ToolsForSomeAircraftTests
{
    private const string G1000 = "Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP_G1000.acf";
    private const string SixPack = "Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf";

    // per-test/pre-test setup: each test gets its own sim and controller.
    private readonly FakeSim _sim = new() { Family = SimFamily.XPlane };
    private readonly ToolSet _tools;
    private readonly ToolController _controller;

    public ToolsForSomeAircraftTests()
    {
        _tools = ToolConfigLoader.Parse("""
            { "tools": [
                {
                    "id": "xp-com1", "label": "COM 1", "left": { "press": "cmd:sim/radios/com1_standy_flip"}
                },
                {
                    "id": "xp-standby-lights", "label": "Standby", "aircraft": [ "Cessna_172SP_G1000.acf" ],
                    "left": { "cw": "dref-step:sim/cockpit2/switches/instrument_brightness_ratio[3]=0.1:0:1" }
                }
            ]}
            """);
        _controller = new ToolController(_tools, _sim, new FakeFeedback());
    }

    private string[] Offered() => _controller.Available.Select(t => t.Id).ToArray();

    //Load aircraft in the fake X-Plane
    private void Load(string aircraft)
    {
        _sim.Aircraft = aircraft;
        if (_sim.IsConnected) _sim.SetInputs("sim/radios/com1_standy_flip", "sim/cockpit2/switches/instrument_brightness_ratio");
        else _sim.Connect("sim/radios/com1_standy_flip", "sim/cockpit2/switches/instrument_brightness_ratio");
    }

    [Fact]
    public void The_aircraft_list_is_read_from_tools_json()
    {
        var standby = _tools.Tools.Single(t => t.Id == "xp-standby-lights");
        Assert.Equal(new[] { "Cessna_172SP_G1000.acf" }, standby.Aircraft);
        Assert.Null(_tools.Tools.Single(t => t.Id == "xp-com1").Aircraft);
    }

    [Fact]
    public void Six_pack_172_has_no_standby_lights()
    {
        Load(SixPack);

        Assert.Equal(new[] { "xp-com1" }, Offered());
    }

    [Fact]
    public void G1000_172_offers_the_standby_lights()
    {
        Load(G1000);
        Assert.Equal(new[] { "xp-com1", "xp-standby-lights" }, Offered());
    }

    [Fact]
    public void Switching_aircraft_updates_the_list()
    {
        Load(SixPack);
        Load(G1000);

        Assert.Contains("xp-standby-lights", Offered());

        Load(SixPack);

        Assert.DoesNotContain("xp-standby-lights", Offered());
    }
}
