using Clikstp.Core;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>Swapping the tool set while running (tools.json saved), and the feedback hub the outputs sit behind.</summary>
public class ReloadTests
{
    private static readonly ToolSet NavAndXpdr = ToolConfigLoader.Parse("""
        { "tools": [
          { "id": "nav1", "label": "NAV 1", "left": { "cw": "event:NAV1_RADIO_WHOLE_INC" } },
          { "id": "xpdr", "label": "XPDR",  "left": { "cw": "event:XPNDR_1000_INC" } }
        ] }
        """);

    private static readonly ToolSet Com2OnOtherControls = ToolConfigLoader.Parse("""
        { "controls": { "left": 5, "right": 6, "big": 7 },
          "tools": [ { "id": "com2", "label": "COM 2", "left": { "cw": "event:COM2_RADIO_WHOLE_INC" } } ] }
        """);

    private readonly FakeSim _sim = new();
    private readonly FakeFeedback _feedback = new();
    private readonly ToolController _controller;

    public ReloadTests()
    {
        _controller = new ToolController(SampleTools.Load(), _sim, _feedback);   // com1, xpdr, gns530
        _sim.Connect();
        _controller.Handle(new DeviceInput(2, InputKind.Cw));                       // select XPDR
    }

    [Fact]
    public void reload_keeps_the_selected_tool_when_it_still_exists()
    {
        _controller.Reload(NavAndXpdr);

        Assert.Equal("xpdr", _controller.Current?.Id);
        Assert.Equal(new[] { "nav1", "xpdr" }, _controller.Available.Select(t => t.Id));
        Assert.Contains("Tools: NAV 1, XPDR", _feedback.Messages);
    }

    [Fact]
    public void reload_uses_the_new_bindings()
    {
        _controller.Reload(NavAndXpdr);
        _sim.Executed.Clear();

        _controller.Handle(new DeviceInput(0, InputKind.Cw));

        Assert.Equal("XPNDR_1000_INC", _sim.Executed.Single().Name);
    }

    [Fact]
    public void selected_tool_gone_falls_back_to_the_first_and_new_control_numbers_apply()
    {
        _controller.Reload(Com2OnOtherControls);
        Assert.Equal("com2", _controller.Current?.Id);

        _sim.Executed.Clear();
        _controller.Handle(new DeviceInput(5, InputKind.Cw));
        Assert.Equal("COM2_RADIO_WHOLE_INC", _sim.Executed.Single().Name);

        _controller.Handle(new DeviceInput(0, InputKind.Cw));   // the old left encoder number
        Assert.Single(_sim.Executed);
    }

    [Fact]
    public void hub_a_failing_output_doesnt_stop_the_rest()
    {
        var first = new FakeFeedback();
        var second = new FakeFeedback();
        var hub = new FeedbackHub(first, new ThrowingFeedback(), second);

        hub.Message("a");

        Assert.Single(first.Messages);
        Assert.Single(second.Messages);
    }

    [Fact]
    public void hub_outputs_can_be_swapped()
    {
        var first = new FakeFeedback();
        var second = new FakeFeedback();
        var hub = new FeedbackHub(first, second);

        hub.SetOutputs(second);
        hub.Message("b");

        Assert.Empty(first.Messages);
        Assert.Single(second.Messages);
    }
}
