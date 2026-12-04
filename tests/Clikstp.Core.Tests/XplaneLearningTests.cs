using Clikstp.Core;
using Clikstp.Core.Learn;
using Clikstp.XPlane;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// Learn mode in X-Plane: turning what you did in the cockpit (commands that ran, datarefs that moved) into actions
/// for tools.json.
/// </summary>
public class XplaneLearningTests
{
    private static readonly HashSet<string> Exists = new()
    {
        "sim/radios/obs1_up", "sim/radios/obs1_down", "sim/autopilot/heading_dn", "sim/autopilot/heading_up",
    };

    private static IReadOnlyList<LearnSuggestion> Command(string name, params double[] values) =>
        LearnSuggestions.For(LearnSource.Command, name, values, Exists.Contains);

    private static IReadOnlyList<LearnSuggestion> Dataref(string name, params double[] values) =>
        LearnSuggestions.For(LearnSource.Dataref, name, values);

    private static string Slot(IEnumerable<LearnSuggestion> suggestions, string slot) => suggestions.Single(x => x.Slot == slot).Action;

    [Fact]
    public void a_command_with_a_direction_cw_is_up_and_ccw_is_down()
    {
        var obs = Command("sim/radios/obs1_down", 0, 1);

        Assert.Equal("cmd:sim/radios/obs1_up", Slot(obs, "cw"));
        Assert.Equal("cmd:sim/radios/obs1_down", Slot(obs, "ccw"));
    }

    [Fact]
    public void dn_is_found_when_down_doesnt_exist()
    {
        Assert.Equal("cmd:sim/autopilot/heading_dn", Slot(Command("sim/autopilot/heading_up", 1), "ccw"));
    }

    [Fact]
    public void a_button_runs_once_or_holds_and_lets_go()
    {
        var flip = Command("sim/radios/com1_standy_flip", 1);

        Assert.Contains(flip, x => x.Slot == "press" && x.Action == "cmd:sim/radios/com1_standy_flip");
        Assert.Contains(flip, x => x.Slot == "release" && x.Action == "cmd-end:sim/radios/com1_standy_flip");
    }

    [Fact]
    public void directions_are_matched_by_whole_word()
    {
        Assert.Equal("sim/flight_controls/flaps_up", LearnSuggestions.Opposites("sim/flight_controls/flaps_down").First());
        Assert.Empty(LearnSuggestions.Opposites("sim/radios/com1_standy_flip"));
        Assert.DoesNotContain("sim/lights/nav_lights_toggle", LearnSuggestions.Opposites("sim/lights/nav_lights_toggle"));
    }

    [Fact]
    public void ccw_isnt_read_as_cw()
    {
        var opposites = LearnSuggestions.Opposites("knob_ccw").ToList();

        Assert.DoesNotContain("knob_cccw", opposites);
        Assert.Contains("knob_cw", opposites);
    }

    [Fact]
    public void a_dataref_switch_press_toggles()
    {
        Assert.Equal("dref-toggle:sim/cockpit2/switches/landing_lights_on", Slot(Dataref("sim/cockpit2/switches/landing_lights_on", 0, 1, 0), "press"));
    }

    [Fact]
    public void a_dataref_level_steps_within_0_to_1()
    {
        Assert.Equal("dref-step:sim/cockpit2/switches/panel_brightness_ratio[0]=0.1:0:1",
            Slot(Dataref("sim/cockpit2/switches/panel_brightness_ratio[0]", 0.2, 0.3, 0.4), "cw"));
    }

    [Fact]
    public void every_suggestion_parses_as_an_action()
    {
        var all = Command("sim/radios/obs1_down", 0, 1)
            .Concat(Command("sim/autopilot/heading_up", 1))
            .Concat(Command("sim/radios/com1_standy_flip", 1))
            .Concat(Dataref("sim/cockpit2/switches/landing_lights_on", 0, 1, 0))
            .Concat(Dataref("sim/cockpit2/switches/panel_brightness_ratio[0]", 0.2, 0.3, 0.4));

        Assert.All(all, x => ActionSpec.Parse(x.Action));   // throws (and fails) if one doesn't parse
    }

    [Fact]
    public void a_session_counts_runs_and_pairs_the_other_direction()
    {
        var t0 = DateTimeOffset.Now;
        var session = new LearnSession(t0, TimeSpan.FromSeconds(1)) { CommandExists = Exists.Contains };

        session.Observe(LearnSource.Command, "sim/radios/obs1_up", 0, 1, t0.AddSeconds(2));
        session.Observe(LearnSource.Command, "sim/radios/obs1_up", 1, 0, t0.AddSeconds(2.1));
        session.Observe(LearnSource.Command, "sim/radios/obs1_up", 0, 1, t0.AddSeconds(2.2));
        var candidate = Assert.Single(session.Candidates);

        Assert.Equal(LearnSource.Command, candidate.Source);
        Assert.Equal(2, candidate.Values.Count(v => v == 1));                                   // ran twice
        Assert.Contains(candidate.Suggestions, x => x.Action == "cmd:sim/radios/obs1_down");     // the other direction offered
    }

    [Theory]
    [InlineData("sim/cockpit2/switches/taxi_light_on", "int", true)]       // a cockpit switch
    [InlineData("sim/flightmodel/position/latitude", "double", false)]     // the flight model
    [InlineData("laminar/c172/knob", "float", true)]                       // an add-on's own dataref
    [InlineData("laminar/c172/name", "data", false)]                       // text
    public void learn_watches_cockpit_and_addon_datarefs_not_the_flight_model_or_text(string name, string type, bool watched)
    {
        Assert.Equal(watched, XPlaneLearn.Watch(new XpItem(1, name, type)));
    }
}
