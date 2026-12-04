using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The controller between the pad and the sim: which tools the big encoder visits, what each turn and press sends,
/// pages, requirements, and readouts. Controls in the sample set: 0 = left encoder, 1 = right, 2 = big.
/// </summary>
public class ToolControllerTests
{
    private const byte Left = 0, Right = 1, Big = 2;

    private readonly FakeSim _sim = new();
    private readonly FakeFeedback _feedback = new();
    private readonly ToolController _controller;

    public ToolControllerTests()
    {
        _controller = new ToolController(SampleTools.Load(), _sim, _feedback);
    }

    private void Turn(byte control, InputKind kind, int count = 1) => _controller.Handle(new DeviceInput(control, kind, count));
    private void Press(byte control) => _controller.Handle(new DeviceInput(control, InputKind.Press));
    private void Release(byte control) => _controller.Handle(new DeviceInput(control, InputKind.Release));
    private string[] Offered() => _controller.Available.Select(t => t.Id).ToArray();

    // --- No sim, then a sim ---

    [Fact]
    public void no_sim_no_tools_and_idle_text_once()
    {
        Assert.Empty(_controller.Available);
        Assert.Null(_controller.Current);
        Assert.Equal(new[] { ToolController.IdleText }, _feedback.Idles);
        Assert.Empty(_feedback.Selected);
    }

    [Fact]
    public void no_sim_the_encoders_do_nothing()
    {
        Turn(Left, InputKind.Cw);
        Turn(Big, InputKind.Cw);

        Assert.Empty(_sim.Executed);
        Assert.Empty(_feedback.Selected);
    }

    [Fact]
    public void connected_offers_the_tools_without_requirements_and_announces_the_first()
    {
        _sim.Connect();

        Assert.Equal(new[] { "com1", "xpdr" }, Offered());
        Assert.Equal("com1", _controller.Current?.Id);
        Assert.Single(_feedback.Selected);
    }

    [Fact]
    public void sim_closing_goes_back_to_idle_without_naming_a_tool()
    {
        _sim.Connect();
        _sim.Disconnect();

        Assert.Null(_controller.Current);
        Assert.Equal(2, _feedback.Idles.Count);
        Assert.Single(_feedback.Selected);

        _sim.Connect();

        Assert.Equal("com1", _controller.Current?.Id);
        Assert.Equal(2, _feedback.Selected.Count);
    }

    // --- The big encoder ---

    [Fact]
    public void big_encoder_cycles_and_wraps_both_ways()
    {
        _sim.Connect();

        Turn(Big, InputKind.Cw);
        Assert.Equal("xpdr", _controller.Current?.Id);
        Turn(Big, InputKind.Cw);
        Assert.Equal("com1", _controller.Current?.Id);     // wraps forward
        Turn(Big, InputKind.Ccw);
        Assert.Equal("xpdr", _controller.Current?.Id);     // and backward

        Assert.True(_feedback.Selected.Count >= 3);        // each change announced
    }

    // --- Turns and presses ---

    [Fact]
    public void left_clockwise_sends_its_event()
    {
        _sim.Connect();
        Turn(Left, InputKind.Cw);

        Assert.Equal("COM_RADIO_WHOLE_INC", _sim.Executed.Single().Name);
    }

    [Fact]
    public void a_turn_of_three_clicks_sends_three_events()
    {
        _sim.Connect();
        Turn(Right, InputKind.Ccw, 3);

        Assert.Equal(3, _sim.Executed.Count);
        Assert.All(_sim.Executed, a => Assert.Equal("COM_RADIO_FRACT_DEC", a.Name));
    }

    [Fact]
    public void a_huge_burst_is_clamped_to_50()
    {
        _sim.Connect();
        Turn(Right, InputKind.Ccw, 200);

        Assert.Equal(50, _sim.Executed.Count);
    }

    [Fact]
    public void left_press_swaps_and_an_unbound_press_does_nothing()
    {
        _sim.Connect();

        Press(Left);
        Assert.Equal("COM_STBY_RADIO_SWAP", _sim.Executed.Single().Name);

        _sim.Executed.Clear();
        Press(Right);
        Assert.Empty(_sim.Executed);
    }

    [Fact]
    public void an_unknown_control_is_ignored()
    {
        _sim.Connect();
        Turn(7, InputKind.Cw);

        Assert.Empty(_sim.Executed);
    }

    // --- Pages ---

    [Fact]
    public void page_next_flips_the_transponder_page_and_wraps()
    {
        _sim.Connect();
        Turn(Big, InputKind.Cw);                              // XPDR

        Turn(Left, InputKind.Cw);
        Assert.Equal("XPNDR_1000_INC", _sim.Executed.Last().Name);

        Press(Left);                                          // page:next
        Assert.Single(_sim.Executed);                         // ...isn't sent to the sim
        Assert.Contains(_feedback.Messages, m => m.Contains("page 2 of 2"));

        Turn(Left, InputKind.Cw);
        Assert.Equal("XPNDR_10_INC", _sim.Executed.Last().Name);

        Press(Left);
        Turn(Left, InputKind.Cw);
        Assert.Equal("XPNDR_1000_INC", _sim.Executed.Last().Name);   // back on page 1
    }

    // --- Requirements and input events ---

    [Fact]
    public void the_gns_tool_appears_when_the_aircraft_has_its_events()
    {
        _sim.Connect("AS530_GPS_INNER", "AS530_CRSR");

        Assert.Equal(new[] { "com1", "xpdr", "gns530" }, Offered());
        Assert.Contains(_feedback.Messages, m => m.StartsWith("Tools:") && m.Contains("GNS 530"));
    }

    [Fact]
    public void input_events_send_values_and_press_release_send_1_then_0()
    {
        _sim.Connect("AS530_GPS_INNER", "AS530_CRSR");
        Turn(Big, InputKind.Ccw);                             // wraps back to the last tool: the GNS
        Assert.Equal("gns530", _controller.Current?.Id);

        _sim.Executed.Clear();
        Turn(Right, InputKind.Ccw);
        var write = _sim.Executed.Single();
        Assert.Equal(ActionKind.InputEvent, write.Kind);
        Assert.Equal("AS530_GPS_INNER", write.Name);
        Assert.Equal(-1, write.Value);

        _sim.Executed.Clear();
        Press(Right);
        Release(Right);
        Assert.Equal(new[] { 1.0, 0.0 }, _sim.Executed.Select(a => a.Value));
    }

    [Fact]
    public void your_choice_comes_back_when_the_aircraft_gets_its_events_back()
    {
        _sim.Connect("AS530_GPS_INNER", "AS530_CRSR");
        Turn(Big, InputKind.Ccw);                             // the GNS

        _sim.SetInputs();                                     // the aircraft changes: the GNS events are gone
        Assert.Equal("com1", _controller.Current?.Id);

        _sim.SetInputs("AS530_GPS_INNER");
        Assert.Equal("gns530", _controller.Current?.Id);

        _sim.Disconnect();
        Assert.DoesNotContain("gns530", Offered());
    }

    [Fact]
    public void a_not_requirement_hides_the_fallback_when_the_better_event_exists()
    {
        var set = ToolConfigLoader.Parse("""
            { "tools": [
              { "id": "baro-knob", "requires": ["ALTIMETER"], "left": { "cw": "input:ALTIMETER=1" } },
              { "id": "baro-evt",  "requires": ["!ALTIMETER", "!AS1000_PFD_BARO_1"], "left": { "cw": "event:KOHLSMAN_INC" } }
            ] }
            """);
        var sim = new FakeSim();
        var controller = new ToolController(set, sim, new FakeFeedback());

        sim.Connect();
        Assert.Equal(new[] { "baro-evt" }, controller.Available.Select(t => t.Id));

        sim.SetInputs("ALTIMETER");
        Assert.Equal(new[] { "baro-knob" }, controller.Available.Select(t => t.Id));
    }

    // --- Readouts ---

    [Fact]
    public void readouts_follow_the_selected_tool_only()
    {
        _sim.Connect();

        _sim.Raise("com1", "121.500 / 118.000");
        Assert.Equal("COM 1: 121.500 / 118.000", _feedback.Readouts.Last());

        _sim.Raise("nav1", "110.000 / 109.000");
        Assert.Single(_feedback.Readouts);
    }

    [Fact]
    public void selecting_a_tool_shows_its_latest_value()
    {
        _sim.Connect();
        _sim.Raise("com1", "121.500 / 118.000");

        Turn(Big, InputKind.Cw);
        Turn(Big, InputKind.Ccw);                             // back on COM 1

        Assert.Contains("121.500 / 118.000", _feedback.Selected.Last());
    }
}
