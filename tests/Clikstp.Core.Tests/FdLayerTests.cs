using Clikstp.Audio;
using Clikstp.Core;
using Clikstp.XPlane;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>The pad's side of the FD layer: its key numbers (33..47) and the layer message.</summary>
public class FdProtocolTests
{
    [Theory]
    [InlineData(33, 2)]     // key n is control 31 + n
    [InlineData(35, 4)]
    [InlineData(37, 6)]     // the first key after the layer key
    [InlineData(47, 16)]
    public void fd_keys_report_as_31_plus_the_key_number(byte control, int key)
    {
        Assert.Equal(key, HidProtocol.FdKeyNumber(control));
    }

    [Theory]
    [InlineData(32)]        // would be key 1: the RGB layer key
    [InlineData(36)]        // would be key 5: the FD layer key itself
    [InlineData(48)]
    [InlineData(17)]        // a normal-layer key
    [InlineData(2)]         // the big encoder
    public void other_controls_arent_fd_keys(byte control)
    {
        Assert.Null(HidProtocol.FdKeyNumber(control));
    }

    [Fact]
    public void fd_keys_arent_normal_keys()
    {
        Assert.Null(HidProtocol.KeyNumber(33));
    }

    [Theory]
    [InlineData(2, PadLayer.FlightDirector)]
    [InlineData(0, PadLayer.Normal)]
    [InlineData(1, PadLayer.Normal)]        // the RGB layer number, should it ever be sent, isn't a layer of the app's
    public void the_layer_message(byte layer, PadLayer expected)
    {
        var packet = new byte[HidProtocol.PacketSize];
        packet[0] = HidProtocol.MsgLayer;
        packet[1] = layer;

        Assert.True(HidProtocol.TryParseLayer(packet, out var parsed));
        Assert.Equal(expected, parsed);
    }

    [Fact]
    public void an_input_packet_isnt_a_layer_message_and_the_other_way_round()
    {
        var input = new byte[] { HidProtocol.MsgInput, 33, 3, 1 };
        var layer = new byte[] { HidProtocol.MsgLayer, 2, 0, 0 };

        Assert.False(HidProtocol.TryParseLayer(input, out _));
        Assert.False(HidProtocol.TryParse(layer, out _));
    }
}

/// <summary>"*N" on an action: a coarse step sent as several fine ones.</summary>
public class ActionRepeatTests
{
    [Theory]
    [InlineData("event:HEADING_BUG_INC*10", ActionKind.ClientEvent, "HEADING_BUG_INC", 10)]
    [InlineData("cmd:sim/autopilot/heading_up*10", ActionKind.Command, "sim/autopilot/heading_up", 10)]
    [InlineData("hvar:GTN750_KnobLargeInc*3", ActionKind.HEvent, "GTN750_KnobLargeInc", 3)]
    [InlineData("event:AP_VS_VAR_INC", ActionKind.ClientEvent, "AP_VS_VAR_INC", 1)]
    [InlineData("event:AP_VS_VAR_INC*1", ActionKind.ClientEvent, "AP_VS_VAR_INC", 1)]
    public void repeats_parse(string text, ActionKind kind, string name, int repeat)
    {
        var a = ActionSpec.Parse(text);

        Assert.Equal(kind, a.Kind);
        Assert.Equal(name, a.Name);
        Assert.Equal(repeat, a.Repeat);
    }

    [Fact]
    public void a_repeated_event_keeps_its_data()
    {
        var a = ActionSpec.Parse("event:SOME_EVENT@5*3");

        Assert.Equal(5u, a.Data);
        Assert.Equal(3, a.Repeat);
    }

    [Theory]
    [InlineData("event:HEADING_BUG_INC*10")]
    [InlineData("cmd:sim/autopilot/altitude_up*10")]
    [InlineData("event:SOME_EVENT@5*3")]
    public void repeats_round_trip(string text)
    {
        Assert.Equal(text, ActionSpec.Parse(text).ToString());
    }

    [Fact]
    public void calc_keeps_its_stars_they_multiply()
    {
        var a = ActionSpec.Parse("calc:(A:INDICATED ALTITUDE, feet) 100 / near 100 * (>K:AP_ALT_VAR_SET_ENGLISH)");

        Assert.Equal(1, a.Repeat);
        Assert.EndsWith("100 * (>K:AP_ALT_VAR_SET_ENGLISH)", a.Name);
    }

    [Theory]
    [InlineData("event:X*0")]
    [InlineData("event:X*101")]
    [InlineData("event:X*ten")]
    public void bad_repeats_are_rejected(string text)
    {
        Assert.Throws<FormatException>(() => ActionSpec.Parse(text));
    }
}

/// <summary>The FD tools' readout text, the same from MSFS and X-Plane.</summary>
public class FdReadoutTests
{
    [Theory]
    [InlineData(270, "270")]
    [InlineData(90.4, "090")]
    [InlineData(359.6, "000")]   // rounds up to 360, shown as 000
    [InlineData(0, "000")]
    [InlineData(-10, "350")]
    public void degrees(double value, string text)
    {
        Assert.Equal(text, FdReadouts.Degrees(value));
    }

    [Fact]
    public void feet()
    {
        Assert.Equal("5500 ft", FdReadouts.Feet(5500.2));
    }

    [Theory]
    [InlineData(500, "+500 fpm")]
    [InlineData(-1200, "-1200 fpm")]
    [InlineData(0, "0 fpm")]
    [InlineData(3.9, "0 fpm")]       // nearest 10 fpm: a hair off 0 is 0
    [InlineData(-104, "-100 fpm")]
    public void fpm(double value, string text)
    {
        Assert.Equal(text, FdReadouts.Fpm(value));
    }

    [Fact]
    public void xplane_gives_the_same_text_from_its_datarefs()
    {
        var values = new Dictionary<string, double>
        {
            ["sim/cockpit2/autopilot/heading_dial_deg_mag_pilot"] = 271,
            ["sim/cockpit2/autopilot/altitude_dial_ft"] = 6500,
            ["sim/cockpit2/autopilot/vvi_dial_fpm"] = -500,
            ["sim/cockpit2/radios/actuators/nav1_obs_deg_mag_pilot"] = 45,
        };
        var readouts = XPlaneReadouts.Compute(n => values.TryGetValue(n, out var v) ? v : null).ToDictionary(p => p.Key, p => p.Text);

        Assert.Equal("271", readouts[FdReadouts.Heading]);
        Assert.Equal("6500 ft", readouts[FdReadouts.Altitude]);
        Assert.Equal("-500 fpm", readouts[FdReadouts.VerticalSpeed]);
        Assert.Equal("045", readouts[FdReadouts.Course1]);
        Assert.False(readouts.ContainsKey(FdReadouts.Course2));   // no value yet: left out
    }

    [Fact]
    public void a_vs_target_is_spoken_with_its_sign()
    {
        Assert.Equal("minus five zero zero", SpeechText.Digits("-500 fpm"));
        Assert.Equal("plus five zero zero", SpeechText.Digits("+500 fpm"));
    }
}

/// <summary>Reading "layer" and "fdKeys" from tools.json, and merging your fdKeys over the shipped ones.</summary>
public class FdToolsJsonTests
{
    private const string Json = """
        { "tools": [
            { "id": "com1", "label": "COM 1", "left": { "cw": "event:A" } },
            { "id": "fd-hdg", "label": "HDG", "layer": "fd", "left": { "cw": "event:HEADING_BUG_INC*10" } } ],
          "fdKeys": [
            { "id": "k-hdg", "key": 6, "label": "HDG", "press": "event:AP_HDG_HOLD", "select": "fd-hdg" },
            { "id": "k-flc", "key": 11, "label": "FLC", "press": "event:FLIGHT_LEVEL_CHANGE", "requires": [ "*FLC*" ] } ] }
        """;

    [Fact]
    public void layer_and_fd_keys_load()
    {
        var set = ToolConfigLoader.Parse(Json);

        Assert.Equal(PadLayer.Normal, set.Tools.Single(t => t.Id == "com1").Layer);
        Assert.Equal(PadLayer.FlightDirector, set.Tools.Single(t => t.Id == "fd-hdg").Layer);
        var hdg = set.FdKeyList.Single(k => k.Id == "k-hdg");
        Assert.Equal(6, hdg.Key);
        Assert.Equal("event:AP_HDG_HOLD", hdg.Press!.ToString());
        Assert.Equal("fd-hdg", hdg.Select);
        Assert.Equal(new[] { "*FLC*" }, set.FdKeyList.Single(k => k.Id == "k-flc").Requires);
    }

    [Fact]
    public void no_fd_keys_is_an_empty_list()
    {
        Assert.Empty(ToolConfigLoader.Parse("""{ "tools": [] }""").FdKeyList);
    }

    [Theory]
    [InlineData("""{ "tools": [ { "id": "a", "layer": "rgb", "left": { "cw": "event:A" } } ] }""")]       // not a layer of the app's
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 5, "press": "event:A" } ] }""")]                       // key 5 is the layer key
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 1, "press": "event:A" } ] }""")]                       // key 1 is RGB
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 17, "press": "event:A" } ] }""")]
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 6 } ] }""")]                                           // no action
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 6, "press": "page:next" } ] }""")]                     // page:next is for encoders
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 6, "press": "nope" } ] }""")]                          // a bad action
    [InlineData("""{ "fdKeys": [ { "id": "k", "key": 6, "press": "event:A" }, { "id": "K", "key": 7, "press": "event:B" } ] }""")]   // same id
    public void bad_fd_entries_are_rejected(string json)
    {
        Assert.Throws<FormatException>(() => ToolConfigLoader.Parse(json));
    }

    [Fact]
    public void your_fd_keys_replace_the_shipped_ones_by_id_and_new_ones_come_first()
    {
        var merged = ToolLibrary.Merge(Json, """
            { "extends": "shipped",
              "fdKeys": [ { "id": "k-hdg", "key": 6, "label": "HDG", "press": "event:MY_HDG" },
                          { "id": "k-flc-mine", "key": 11, "label": "FLC", "press": "event:MY_FLC" } ] }
            """, out var warnings);

        Assert.Empty(warnings);
        Assert.Equal(new[] { "k-hdg", "k-flc-mine", "k-flc" }, merged.FdKeyList.Select(k => k.Id));
        Assert.Equal("event:MY_HDG", merged.FdKeyList[0].Press!.ToString());
    }
}

/// <summary>
/// The controller in the FD layer: its own tools, its own place in the list, coarse and fine turns, and the keys.
/// </summary>
public class FdLayerControllerTests
{
    private const byte Left = 0, Right = 1, Big = 2;

    private static readonly ToolSet Set = ToolConfigLoader.Parse("""
        { "tools": [
            { "id": "com1", "label": "COM 1", "left": { "cw": "event:COM_RADIO_WHOLE_INC" } },
            { "id": "xpdr", "label": "XPDR",  "left": { "cw": "event:XPNDR_1000_INC" } },
            { "id": "fd-hdg", "label": "HDG", "layer": "fd", "readout": "ap-hdg",
              "left":  { "cw": "event:HEADING_BUG_INC*10", "ccw": "event:HEADING_BUG_DEC*10" },
              "right": { "cw": "event:HEADING_BUG_INC", "press": "calc:(A:PLANE HEADING DEGREES MAGNETIC, degrees) near (>K:HEADING_BUG_SET)" } },
            { "id": "fd-alt", "label": "ALT", "layer": "fd", "left": { "cw": "event:AP_ALT_VAR_INC*10" } },
            { "id": "fd-vs", "label": "VS", "layer": "fd", "left": { "cw": "event:AP_VS_VAR_INC*5" } },
            { "id": "xp-fd-hdg", "label": "HDG", "layer": "fd", "left": { "cw": "cmd:sim/autopilot/heading_up*10" } } ],
          "fdKeys": [
            { "id": "k-ap",  "key": 2,  "label": "AP",  "press": "event:AP_MASTER" },
            { "id": "k-hdg", "key": 6,  "label": "HDG", "press": "event:AP_HDG_HOLD", "select": "fd-hdg" },
            { "id": "k-alt", "key": 9,  "label": "ALT", "press": "event:AP_ALT_HOLD", "select": "fd-alt" },
            { "id": "k-flc", "key": 11, "label": "FLC", "press": "event:FLIGHT_LEVEL_CHANGE", "requires": [ "*FLC*" ] },
            { "id": "k-up",  "key": 14, "label": "NoUp", "press": "event:AP_VS_VAR_INC", "select": "fd-vs" },
            { "id": "k-hold", "key": 16, "label": "CWS", "press": "event:CWS_ON", "release": "event:CWS_OFF" },
            { "id": "xp-k-ap", "key": 2, "label": "AP", "press": "cmd:sim/autopilot/servos_toggle" } ] }
        """);

    private readonly FakeSim _sim = new();
    private readonly FakeFeedback _feedback = new();
    private readonly ToolController _controller;

    public FdLayerControllerTests()
    {
        _controller = new ToolController(Set, _sim, _feedback);
    }

    private string[] Offered() => _controller.Available.Select(t => t.Id).ToArray();
    private void Turn(byte control, InputKind kind) => _controller.Handle(new DeviceInput(control, kind));
    private string[] Sent() => _sim.Executed.Select(a => a.Name).ToArray();

    // --- The layer's tools ---

    [Fact]
    public void the_normal_layer_offers_only_the_normal_tools()
    {
        _sim.Connect();

        Assert.Equal(new[] { "com1", "xpdr" }, Offered());
        Assert.Equal(PadLayer.Normal, _controller.Layer);
    }

    [Fact]
    public void the_fd_layer_offers_only_its_tools_and_announces_the_first()
    {
        _sim.Connect();

        _controller.SetLayer(PadLayer.FlightDirector);

        Assert.Equal(new[] { "fd-hdg", "fd-alt", "fd-vs" }, Offered());   // xp-fd-hdg is X-Plane's
        Assert.Equal("fd-hdg", _controller.Current?.Id);
        Assert.StartsWith("HDG", _feedback.Selected.Last());
        Assert.Contains("Pad: flight director layer.", _feedback.Messages);
    }

    [Fact]
    public void each_layer_remembers_its_own_place()
    {
        _sim.Connect();
        Turn(Big, InputKind.Cw);                                    // normal: XPDR
        _controller.SetLayer(PadLayer.FlightDirector);
        Turn(Big, InputKind.Cw);                                    // FD: ALT

        _controller.SetLayer(PadLayer.Normal);
        Assert.Equal("xpdr", _controller.Current?.Id);

        _controller.SetLayer(PadLayer.FlightDirector);
        Assert.Equal("fd-alt", _controller.Current?.Id);
    }

    [Fact]
    public void setting_the_same_layer_again_changes_nothing()
    {
        _sim.Connect();
        int selected = _feedback.Selected.Count;

        _controller.SetLayer(PadLayer.Normal);

        Assert.Equal(selected, _feedback.Selected.Count);
        Assert.DoesNotContain(_feedback.Messages, m => m.StartsWith("Pad:"));
    }

    [Fact]
    public void the_left_encoder_steps_ten_times_the_right_one()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);              // HDG

        Turn(Left, InputKind.Cw);
        Assert.Equal(10, _sim.Executed.Count);
        Assert.All(_sim.Executed, a => Assert.Equal("HEADING_BUG_INC", a.Name));

        _sim.Executed.Clear();
        Turn(Right, InputKind.Cw);
        Assert.Equal(new[] { "HEADING_BUG_INC" }, Sent());
    }

    [Fact]
    public void the_readout_follows_the_fd_tool()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);

        _sim.Raise(FdReadouts.Heading, "270");

        Assert.Equal("HDG: 270", _feedback.Readouts.Last());
    }

    [Fact]
    public void an_aircraft_without_fd_tools_shows_that_instead_of_the_last_normal_tool()
    {
        var set = ToolConfigLoader.Parse("""{ "tools": [ { "id": "com1", "label": "COM 1", "left": { "cw": "event:A" } } ] }""");
        var feedback = new FakeFeedback();
        var controller = new ToolController(set, _sim, feedback);
        _sim.Connect();

        controller.SetLayer(PadLayer.FlightDirector);

        Assert.Null(controller.Current);
        Assert.Equal(ToolController.NoFdToolsText, feedback.Idles.Last());
    }

    [Fact]
    public void leaving_the_fd_layer_brings_the_normal_tool_back()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);

        _controller.SetLayer(PadLayer.Normal);

        Assert.Equal("com1", _controller.Current?.Id);
        Assert.StartsWith("COM 1", _feedback.Selected.Last());
    }

    // --- The keys ---

    [Fact]
    public void a_mode_key_runs_its_action_and_brings_up_its_tool()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);              // on HDG

        _controller.HandleFdKey(9, pressed: true);                  // ALT

        Assert.Equal(new[] { "AP_ALT_HOLD" }, Sent());
        Assert.Equal("fd-alt", _controller.Current?.Id);
    }

    [Fact]
    public void a_key_without_a_tool_just_runs_and_a_release_with_nothing_bound_sends_nothing()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);

        _controller.HandleFdKey(2, pressed: true);
        _controller.HandleFdKey(2, pressed: false);

        Assert.Equal(new[] { "AP_MASTER" }, Sent());
        Assert.Equal("fd-hdg", _controller.Current?.Id);
    }

    [Fact]
    public void a_key_with_a_release_sends_both()
    {
        _sim.Connect();

        _controller.HandleFdKey(16, pressed: true);
        _controller.HandleFdKey(16, pressed: false);

        Assert.Equal(new[] { "CWS_ON", "CWS_OFF" }, Sent());
    }

    [Fact]
    public void noup_steps_the_vs_target_and_shows_the_vs_tool()
    {
        _sim.Connect();
        _controller.SetLayer(PadLayer.FlightDirector);

        _controller.HandleFdKey(14, pressed: true);

        Assert.Equal(new[] { "AP_VS_VAR_INC" }, Sent());
        Assert.Equal("fd-vs", _controller.Current?.Id);
    }

    [Fact]
    public void flc_needs_an_flc_button_in_the_cockpit()
    {
        _sim.Connect("AUTOPILOT_KAP140_1_HDG");                    // a KAP 140: no FLC

        Assert.Null(_controller.FdKeyFor(11));
        _controller.HandleFdKey(11, pressed: true);
        _controller.HandleFdKey(11, pressed: true);
        Assert.Empty(_sim.Executed);
        Assert.Single(_feedback.Messages, m => m.StartsWith("FD key 11: nothing mapped"));   // said once

        _sim.SetInputs("AS1000_MFD_1_FLC_BUTTON");                 // a G950 / G1000 with its FLC button
        _controller.HandleFdKey(11, pressed: true);
        Assert.Equal(new[] { "FLIGHT_LEVEL_CHANGE" }, Sent());
    }

    [Fact]
    public void xplane_uses_the_xplane_entry_of_the_same_key()
    {
        var sim = new FakeSim { Family = SimFamily.XPlane };
        var controller = new ToolController(Set, sim, new FakeFeedback());
        sim.Connect("sim/autopilot/servos_toggle");

        controller.HandleFdKey(2, pressed: true);

        Assert.Equal("cmd:sim/autopilot/servos_toggle", sim.Executed.Single().ToString());
    }

    [Fact]
    public void offered_keys_are_one_per_key_in_key_order()
    {
        _sim.Connect();

        Assert.Equal(new[] { 2, 6, 9, 14, 16 }, _controller.OfferedFdKeys.Select(k => k.Key));   // no FLC, no X-Plane
    }

    [Fact]
    public void no_sim_no_keys()
    {
        _controller.HandleFdKey(2, pressed: true);

        Assert.Empty(_sim.Executed);
        Assert.Empty(_controller.OfferedFdKeys);
    }

    [Fact]
    public void a_pattern_requirement_works_for_tools_too()
    {
        var set = ToolConfigLoader.Parse("""
            { "tools": [ { "id": "flc", "label": "FLC speed", "layer": "fd", "requires": [ "*FLC*" ], "left": { "cw": "event:AP_SPD_VAR_INC" } },
                         { "id": "pitch", "label": "Pitch", "layer": "fd", "requires": [ "!*FLC*" ], "left": { "cw": "event:AP_PITCH_REF_INC_UP" } } ] }
            """);
        var sim = new FakeSim();
        var controller = new ToolController(set, sim, new FakeFeedback());
        controller.SetLayer(PadLayer.FlightDirector);

        sim.Connect("AUTOPILOT_KAP140_1_HDG");
        Assert.Equal(new[] { "pitch" }, controller.Available.Select(t => t.Id));

        sim.SetInputs("AS1000_PFD_1_FLC_BUTTON");
        Assert.Equal(new[] { "flc" }, controller.Available.Select(t => t.Id));
    }
}

/// <summary>The shipped tools.json's FD layer, in an MSFS and an X-Plane cockpit.</summary>
public class ShippedFdLayerTests
{
    private static readonly ToolSet Shipped = ToolConfigLoader.LoadFile(Repo.File("src", "Clikstp.App", "defaults", "tools.json"));

    private static readonly string[] FdReadoutKeys =
        { FdReadouts.Heading, FdReadouts.Altitude, FdReadouts.VerticalSpeed, FdReadouts.Course1, FdReadouts.Course2 };

    private static SimFamily SimOf(IEnumerable<ActionSpec?> actions) =>
        actions.OfType<ActionSpec>().Select(a => a.Family).First(f => f != SimFamily.Any);

    // Every name the shipped X-Plane FD tools and keys use, as if X-Plane listed them all.
    private static string[] XPlaneNames() =>
        Shipped.Tools.Where(t => t.Layer == PadLayer.FlightDirector).SelectMany(ToolController.ToolActions)
            .Concat(Shipped.FdKeyList.SelectMany(k => new[] { k.Press, k.Release }).OfType<ActionSpec>())
            .Where(a => a.Family == SimFamily.XPlane).Select(a => a.Name).Distinct().ToArray();

    [Fact]
    public void five_fd_tools_for_each_sim_each_with_its_readout()
    {
        var fd = Shipped.Tools.Where(t => t.Layer == PadLayer.FlightDirector).ToList();

        Assert.Equal(new[] { "HDG", "ALT", "VS", "NAV1 CRS", "NAV2 CRS" },
            fd.Where(t => SimOf(ToolController.ToolActions(t)) == SimFamily.Msfs).Select(t => t.Label));
        Assert.Equal(new[] { "HDG", "ALT", "VS", "NAV1 CRS", "NAV2 CRS" },
            fd.Where(t => SimOf(ToolController.ToolActions(t)) == SimFamily.XPlane).Select(t => t.Label));
        Assert.All(fd, t => Assert.Contains(t.Readout, FdReadoutKeys));
    }

    [Fact]
    public void every_key_but_16_has_an_msfs_and_an_xplane_entry()
    {
        int[] keys = { 2, 3, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15 };
        foreach (var family in new[] { SimFamily.Msfs, SimFamily.XPlane })
            Assert.Equal(keys, Shipped.FdKeyList.Where(k => SimOf(new[] { k.Press, k.Release }) == family).Select(k => k.Key).Distinct());
    }

    [Fact]
    public void every_select_names_an_fd_tool_of_the_same_sim()
    {
        foreach (var k in Shipped.FdKeyList.Where(k => k.Select is not null))
        {
            var tool = Shipped.Tools.SingleOrDefault(t => t.Id == k.Select);
            Assert.True(tool is { Layer: PadLayer.FlightDirector }, $"{k.Id} selects \"{k.Select}\", which isn't an FD tool");
            Assert.Equal(SimOf(new[] { k.Press }), SimOf(ToolController.ToolActions(tool!)));
        }
    }

    [Fact]
    public void the_mode_keys_bring_up_their_tool()
    {
        // VNV has two MSFS entries (G1000, G3X); the others one each.
        var msfs = Shipped.FdKeyList.Where(k => SimOf(new[] { k.Press }) == SimFamily.Msfs)
            .GroupBy(k => k.Label).ToDictionary(g => g.Key, g => g.First().Select);

        Assert.Equal("fd-hdg", msfs["HDG"]);
        Assert.Equal("fd-crs1", msfs["NAV"]);
        Assert.Equal("fd-alt", msfs["ALT"]);
        Assert.Equal("fd-vs", msfs["VS"]);
        Assert.Equal("fd-vs", msfs["NoUp"]);
        Assert.Equal("fd-vs", msfs["NoDn"]);
    }

    [Fact]
    public void msfs_a_kap140_cockpit_has_no_flc_or_vnv_key()
    {
        var sim = new FakeSim();
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        sim.Connect("AUTOPILOT_KAP140_1_HDG", "AUTOPILOT_KAP140_1_ALT");

        Assert.Equal(new[] { 2, 3, 4, 6, 7, 8, 9, 10, 12, 14, 15 }, controller.OfferedFdKeys.Select(k => k.Key));
    }

    [Fact]
    public void msfs_the_pc6_g950_has_flc_and_vnv()
    {
        var sim = new FakeSim();
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        sim.Connect("AS1000_MFD_1_FLC_BUTTON", "AS1000_PFD_1_VNAV_MODE", "AS1000_MFD_1_VNAV_MODE");

        var keys = controller.OfferedFdKeys.ToDictionary(k => k.Key);
        Assert.Equal("event:FLIGHT_LEVEL_CHANGE", keys[11].Press!.ToString());
        Assert.Equal("input:AS1000_PFD_1_VNAV_MODE=1", keys[13].Press!.ToString());
    }

    [Fact]
    public void msfs_the_fd_layer_visits_the_five_tools_and_hdg_steps_10_and_1()
    {
        var sim = new FakeSim();
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        sim.Connect();
        controller.SetLayer(PadLayer.FlightDirector);

        Assert.Equal(new[] { "fd-hdg", "fd-alt", "fd-vs", "fd-crs1", "fd-crs2" }, controller.Available.Select(t => t.Id));
        controller.Handle(new DeviceInput(0, InputKind.Cw));
        controller.Handle(new DeviceInput(1, InputKind.Ccw));
        Assert.Equal(10, sim.Executed.Count(a => a.Name == "HEADING_BUG_INC"));
        Assert.Equal(1, sim.Executed.Count(a => a.Name == "HEADING_BUG_DEC"));
    }

    [Fact]
    public void msfs_vs_press_sets_the_target_to_0()
    {
        var vs = Shipped.Tools.Single(t => t.Id == "fd-vs").Pages[0];

        Assert.Equal(ActionSpec.Parse("event:AP_VS_VAR_SET_ENGLISH@0"), vs.Left.Press);
        Assert.Equal(vs.Left.Press, vs.Right.Press);
    }

    [Fact]
    public void xplane_offers_its_fd_tools_and_all_13_keys_when_it_has_the_commands()
    {
        var sim = new FakeSim { Family = SimFamily.XPlane };
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        sim.Connect(XPlaneNames());
        controller.SetLayer(PadLayer.FlightDirector);

        Assert.Equal(new[] { "xp-fd-hdg", "xp-fd-alt", "xp-fd-vs", "xp-fd-crs1", "xp-fd-crs2" }, controller.Available.Select(t => t.Id));
        Assert.Equal(13, controller.OfferedFdKeys.Count);
        Assert.All(controller.OfferedFdKeys, k => Assert.Equal(SimFamily.XPlane, k.Press!.Family));
    }

    [Fact]
    public void xplane_a_missing_command_hides_just_that_key()
    {
        var sim = new FakeSim { Family = SimFamily.XPlane };
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        sim.Connect(XPlaneNames().Where(n => n != "sim/autopilot/level_change").ToArray());

        Assert.DoesNotContain(11, controller.OfferedFdKeys.Select(k => k.Key));
        Assert.Equal(12, controller.OfferedFdKeys.Count);
    }
}
