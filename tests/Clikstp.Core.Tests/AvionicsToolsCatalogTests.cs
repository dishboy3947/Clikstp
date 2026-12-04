using Clikstp.Core;
using Clikstp.Core.Avionics;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The shipped tools.json together with the shipped avionics catalog, wired the way the app wires them: a controller
/// whose unit tools follow a key router. Each test loads an aircraft (the event names it was seen to have) and checks
/// which tools the big encoder offers and what a turn or press sends.
/// </summary>
public class AvionicsToolsCatalogTests
{
    private static readonly ToolSet Shipped = ToolConfigLoader.LoadFile(Repo.File("src", "Clikstp.App", "defaults", "tools.json"));
    private static readonly AvionicsCatalog Catalog = AvionicsCatalog.LoadFile(Repo.File("data", "avionics", "msfs.json"));

    /// <summary>An aircraft loaded in a fake sim, with the app's controller and key router around it.</summary>
    private sealed class Aircraft
    {
        public FakeSim Sim { get; }
        public ToolController Controller { get; }
        public KeyRouter Router { get; }

        public Aircraft(SimFamily family, params string[] names)
        {
            Sim = new FakeSim { Family = family };
            Controller = new ToolController(Shipped, Sim, new FakeFeedback());
            var controller = Controller;
            Router = new KeyRouter(Catalog, Sim, () => controller.Current, _ => { },
                unit => controller.SelectTool(t => KeyRouter.ToolMatches(t, unit)));
            Controller.ActiveUnit = Router.ActiveVariant;
            Router.Changed += Controller.RefreshAvailability;
            // In X-Plane the keys stay with the unit whose tool was selected last (every unit is "present" there).
            if (family == SimFamily.XPlane) Controller.Selected += Router.NoteTool;
            Sim.Connect(names);
            Controller.RefreshAvailability();
        }

        public string[] Offered => Controller.Available.Select(t => t.Id).ToArray();

        /// <summary>Select a tool, turn the left encoder one click clockwise, and return what reached the sim.</summary>
        public string TurnLeft(string toolId)
        {
            Controller.SelectTool(t => t.Id == toolId);
            Sim.Executed.Clear();
            Controller.Handle(new DeviceInput(0, InputKind.Cw));
            return string.Join(" | ", Sim.Executed);
        }

        /// <summary>Select a tool, press and release an encoder (0 = left, 1 = right), and return what reached the sim.</summary>
        public string Press(string toolId, byte control)
        {
            Controller.SelectTool(t => t.Id == toolId);
            Sim.Executed.Clear();
            Controller.Handle(new DeviceInput(control, InputKind.Press));
            Controller.Handle(new DeviceInput(control, InputKind.Release));
            return string.Join(" | ", Sim.Executed);
        }

        /// <summary>Press and release one of the pad's 16 keys; returns what reached the sim.</summary>
        public string[] Key(int key, bool release = false)
        {
            Sim.Executed.Clear();
            Router.Handle(key, true);
            if (release) Router.Handle(key, false);
            return Sim.Executed.Select(e => e.ToString()).ToArray();
        }
    }

    private static Aircraft Msfs(params string[] names) => new(SimFamily.Msfs, names);

    // --- The shipped files themselves ---

    [Fact]
    public void every_shipped_action_parses_and_ids_are_unique()
    {
        Assert.True(Shipped.Tools.Count >= 7);
        Assert.Equal(Shipped.Tools.Count, Shipped.Tools.Select(t => t.Id).Distinct().Count());
    }

    [Fact]
    public void every_unit_tool_fits_every_spelling_of_its_unit()
    {
        Assert.Empty(UnitToolCheck.Problems(Shipped, Catalog));
    }

    [Fact]
    public void an_unfillable_placeholder_is_reported()
    {
        var bad = ToolConfigLoader.Parse("""{ "tools": [ { "id": "x", "unit": "gns430", "left": { "cw": "input:{nope}_X=1" } } ] }""");

        Assert.Contains(UnitToolCheck.Problems(bad, Catalog), p => p.Contains("{nope}"));
    }

    [Fact]
    public void the_older_keys_field_still_works_as_unit()
    {
        var legacy = ToolConfigLoader.Parse("""{ "tools": [ { "id": "x", "keys": "gns430", "left": { "cw": "input:{unit}_GPS_OUTER=1" } } ] }""");

        Assert.Equal("gns430", legacy.Tools[0].Unit);
    }

    // --- X-Plane: the GNS tools follow X-Plane's GPS devices; the keys go to the unit selected last ---

    private static Aircraft XPlaneWithEveryUnit()
    {
        var names = new[] { "cdi", "clr", "direct", "ent", "fpl", "menu", "msg", "obs", "proc", "zoom_in", "zoom_out",
                "chapter_up", "chapter_dn", "page_up", "page_dn", "cursor", "nav_com_tog" }
            .SelectMany(k => new[] { "sim/GPS/g430n1_" + k, "sim/GPS/g430n2_" + k })
            .Concat(new[] { "fms_inner_up", "fms_inner_down", "fms_outer_up", "fms_outer_down", "cursor", "range_up", "range_down",
                "direct", "menu", "clr", "ent", "fpl", "proc" }.Select(k => "sim/GPS/g1000n3_" + k))
            .Concat(new[] { "softkey5", "softkey6", "softkey12" }.Select(k => "sim/GPS/g1000n1_" + k))
            .Concat(new[] { "fms", "outer_up", "outer_down", "inner_up", "inner_down", "cursor", "direct", "clr" }.Select(k => "sim/GPS/gcu478/" + k))
            .Concat(new[] { "stby_com1_coarse_up", "stby_com1_coarse_down", "stby_com1_fine_up_833", "stby_com1_fine_down_833", "com1_standy_flip" }
                .Select(k => "sim/radios/" + k))   // com1_standy_flip: X-Plane's own spelling
            .ToArray();
        return new Aircraft(SimFamily.XPlane, names);
    }

    [Fact]
    public void xplane_offers_gns_1_and_2_and_no_msfs_tools()
    {
        var offered = XPlaneWithEveryUnit().Offered;

        Assert.Contains("xp-gns1", offered);
        Assert.Contains("xp-gns2", offered);
        Assert.DoesNotContain("gns530", offered);
        Assert.DoesNotContain("com1", offered);
    }

    [Fact]
    public void xplane_gns_2_outer_knob_and_its_keys()
    {
        var xp = XPlaneWithEveryUnit();

        Assert.Equal("cmd:sim/GPS/g430n2_chapter_up", xp.TurnLeft("xp-gns2"));
        Assert.Equal(new[] { "cmd:sim/GPS/g430n2_cdi" }, xp.Key(13));   // the keys follow the selected GNS
    }

    [Fact]
    public void xplane_clr_on_gns_1_is_held_while_the_key_is()
    {
        var xp = XPlaneWithEveryUnit();
        xp.Controller.SelectTool(t => t.Id == "xp-gns1");

        Assert.Equal(new[] { "cmd-begin:sim/GPS/g430n1_clr", "cmd-end:sim/GPS/g430n1_clr" }, xp.Key(11, release: true));
    }

    [Fact]
    public void xplane_gcu_478_outer_ring_and_direct_to()
    {
        var xp = XPlaneWithEveryUnit();

        Assert.Equal("cmd:sim/GPS/gcu478/outer_up", xp.TurnLeft("xp-gcu478"));
        Assert.Equal(new[] { "cmd:sim/GPS/gcu478/direct" }, xp.Key(7));
    }

    [Fact]
    public void xplane_on_com_1_the_keys_stay_with_the_unit_used_last_and_bring_its_tool_back()
    {
        var xp = XPlaneWithEveryUnit();
        Assert.Equal("cmd:sim/GPS/g1000n3_fms_outer_up", xp.TurnLeft("xp-g1000"));   // the G1000's outer FMS knob (MFD)

        xp.Controller.SelectTool(t => t.Id == "xp-com1");

        Assert.Equal(new[] { "cmd:sim/GPS/g1000n1_softkey6" }, xp.Key(13));
        Assert.Equal("xp-g1000", xp.Controller.Current?.Id);
    }

    // --- MSFS GNS spellings ---

    [Fact]
    public void dv20_the_430_tool_on_the_uid_spelling_and_the_altimeter()
    {
        var dv20 = Msfs("AS430_[UID]_GPS_INNER", "AS430_[UID]_GPS_OUTER", "INSTRUMENT_ALTIMETER_CALIBRATION_0");

        Assert.Contains("gns430", dv20.Offered);
        Assert.Contains("altimeter", dv20.Offered);
        Assert.DoesNotContain("gns530", dv20.Offered);
        Assert.Equal("input:AS430_[UID]_GPS_OUTER=1", dv20.TurnLeft("gns430"));
    }

    [Fact]
    public void c172_one_530_tool_and_one_430_tool_on_the_AS430_GNS430_spelling()
    {
        var c172 = Msfs("AS530_GPS_INNER", "AS430_GNS430_GPS_INNER");

        Assert.Equal(2, c172.Offered.Count(id => id.StartsWith("gns")));
        Assert.Equal("input:AS430_GNS430_GPS_OUTER=1", c172.TurnLeft("gns430"));
    }

    [Fact]
    public void carenado_182q_the_same_tools_on_AS430_AS430_and_AS530()
    {
        var q = Msfs("AS530_GPS_INNER", "AS430_AS430_GPS_INNER");

        Assert.Equal("input:AS430_AS430_GPS_OUTER=1", q.TurnLeft("gns430"));
        Assert.Equal("input:AS530_GPS_OUTER=1", q.TurnLeft("gns530"));
    }

    // --- TBM 850: AS530_1 and AS530_2, unit 1 switched off; a PMS50 GTN 750 found by its L-vars ---

    private static Aircraft Tbm850()
    {
        var tbm = Msfs("AS530_1_GPS_INNER", "AS530_2_GPS_INNER", "L:PMS50_GTN750_INSTALLED", "L:PMS50_GTN750_RUNNING", "INSTRUMENT_ALTIMETER_2");
        tbm.Sim.SetLVar("XMLVAR_GPS_DISABLED_AS530_1", 1);
        return tbm;
    }

    [Fact]
    public void tbm850_the_gtn_stays_hidden_until_pms50_running_has_been_read()
    {
        var tbm = Tbm850();
        Assert.DoesNotContain("gtn750", tbm.Offered);

        tbm.Sim.SetLVar("PMS50_GTN750_RUNNING", 1);

        Assert.Single(tbm.Offered, id => id == "gns530");
        Assert.Contains("gtn750", tbm.Offered);
        Assert.Contains("altimeter-2", tbm.Offered);
    }

    [Fact]
    public void tbm850_the_530_tool_drives_unit_2_and_the_gtn_press_swaps_com_or_nav()
    {
        var tbm = Tbm850();
        tbm.Sim.SetLVar("PMS50_GTN750_RUNNING", 1);

        Assert.Equal("input:AS530_2_GPS_OUTER=1", tbm.TurnLeft("gns530"));
        Assert.Equal("calc:(L:PMS50_GTN_UNIT_1_KNOBCOMNAV) 0 == if{ (>H:GTN750_GTN_COM_Switch) } els{ (>H:GTN750_GTN_NAV_Switch) }",
            tbm.Press("gtn750", 0));
    }

    // --- A2A Comanche: the tablet's bitmask decides GNS or GTN; the G5s follow L:G5 ---

    private static Aircraft Comanche() =>
        Msfs("AS530_GPS_INNER", "AS430_GPS_INNER", "GTN750_HOMEPUSH_TOGGLE", "GTN650_HOMEPUSH_TOGGLE", "AS5_A2AMOD_1_KNOB", "AS5_A2AMOD_2_KNOB");

    [Fact]
    public void comanche_before_any_reading_no_g5_gns_or_gtn_tools()
    {
        Assert.DoesNotContain(Comanche().Offered, id => id.StartsWith("g5") || id.StartsWith("gns") || id.StartsWith("gtn"));
    }

    [Fact]
    public void comanche_with_gtns_and_g5s()
    {
        var co = Comanche();
        co.Sim.SetLVar("AvionicsConfiguration", 24);
        co.Sim.SetLVar("G5", 1);

        Assert.Contains("gtn750", co.Offered);
        Assert.Contains("gtn650", co.Offered);
        Assert.DoesNotContain("gns530", co.Offered);
        Assert.Contains("g5-1", co.Offered);
        Assert.Contains("g5-2", co.Offered);

        Assert.Equal("hvar:GTN650_2_KnobPush", co.Press("gtn650", 1));          // the 650 uses its numbered H-events
        Assert.Equal("hvar:GTN650_2_KnobLargeInc", co.TurnLeft("gtn650"));
        Assert.Equal("bvar:AS5_a2amod_1_Knob_Button_Push | bvar:AS5_a2amod_1_Knob_Button_Release", co.Press("g5-1", 0));
    }

    [Fact]
    public void comanche_switched_to_gns_530_and_430()
    {
        var co = Comanche();
        co.Sim.SetLVar("AvionicsConfiguration", 6);

        Assert.Contains("gns530", co.Offered);
        Assert.Contains("gns430", co.Offered);
        Assert.DoesNotContain("gtn750", co.Offered);
        Assert.Equal("input:AS430_GPS_OUTER=1", co.TurnLeft("gns430"));
    }

    [Fact]
    public void no_g1000_tool_without_a_g1000()
    {
        Assert.DoesNotContain("g1000", Comanche().Offered);
    }

    // --- Comanche lights: offered only in the Comanche ---

    private static readonly string[] ComancheLightNames =
    {
        "SWITCH_LIGHT_RED_TOGGLE", "PORTABLELAMP_DIMMER_DRAG",
        "L:CabinRedLightSwitch", "L:CabinFlood1LightSwitch", "L:PortableLamp_Dimmer", "L:PortableLamp_ColourSwitch", "L:PortableLamp_Mode",
    };

    [Fact]
    public void comanche_lights_and_spotlight_are_offered_only_where_their_lvars_exist()
    {
        Assert.Contains("pa24-lights", Msfs(ComancheLightNames).Offered);
        Assert.Contains("pa24-spotlight", Msfs(ComancheLightNames).Offered);
        Assert.DoesNotContain("pa24-lights", Comanche().Offered);
        Assert.DoesNotContain("pa24-spotlight", Comanche().Offered);
    }

    [Fact]
    public void a_later_aircraft_that_inherits_the_comanches_lvar_names_doesnt_get_its_tools()
    {
        // The sim keeps an aircraft's L-vars listed after it's gone; its input events go with it.
        var after = Msfs("LIGHTING_CABIN_1", "L:CabinRedLightSwitch", "L:PortableLamp_Dimmer");

        Assert.DoesNotContain("pa24-lights", after.Offered);
        Assert.DoesNotContain("pa24-spotlight", after.Offered);
    }

    [Fact]
    public void the_comanche_lights_need_the_bridge()
    {
        // Without the bridge no L-vars are listed, and the actions need it anyway.
        Assert.DoesNotContain("pa24-lights", Msfs("SWITCH_LIGHT_RED_TOGGLE", "PORTABLELAMP_DIMMER_DRAG").Offered);
    }

    [Fact]
    public void comanche_lights_presses_toggle_the_red_and_flood_lights()
    {
        var co = Msfs(ComancheLightNames);

        Assert.Equal("calc:(L:CabinRedLightSwitch) ! (>L:CabinRedLightSwitch)", co.Press("pa24-lights", 0));
        Assert.Equal("calc:(L:CabinFlood1LightSwitch) ! (>L:CabinFlood1LightSwitch)", co.Press("pa24-lights", 1));
    }

    [Fact]
    public void comanche_spotlight_dims_in_5_percent_clicks_and_switches_colour_and_beam()
    {
        var co = Msfs(ComancheLightNames);

        Assert.Equal("lvar-step:PortableLamp_Dimmer=5:0:100", co.TurnLeft("pa24-spotlight"));
        Assert.Equal("calc:(L:PortableLamp_ColourSwitch) ! (>L:PortableLamp_ColourSwitch)", co.Press("pa24-spotlight", 0));   // red / white
        Assert.Equal("calc:(L:PortableLamp_Mode) ! (>L:PortableLamp_Mode)", co.Press("pa24-spotlight", 1));                   // narrow / wide
    }

    // --- G1000 knobs: two spellings ---

    [Fact]
    public void pc6_g950_wt_spelling()
    {
        var pc6 = Msfs("AS1000_MFD_1_DIRECTTO", "AS1000_MFD_1_FMS_OUTER", "AS1000_MFD_1_FMS_INNER", "AS1000_MFD_1_FMS_INNER_BUTTON");

        Assert.Contains("g1000", pc6.Offered);
        Assert.Equal("step:AS1000_MFD_1_FMS_OUTER=1:-1000000:1000000", pc6.TurnLeft("g1000"));   // left turns the outer FMS knob
        Assert.Equal("input:AS1000_MFD_1_FMS_INNER_BUTTON=1", pc6.Press("g1000", 1));   // right press pushes the inner one
    }

    [Fact]
    public void asobo_da40_the_same_g1000_tool_on_the_older_spelling()
    {
        var da40 = Msfs("AS1000_DIRECTTO_MFD", "AS1000_FMS_LOWER_MFD", "AS1000_FMS_UPPER_MFD", "AS1000_FMS_UPPER_PUSH_MFD");

        Assert.Equal("step:AS1000_FMS_LOWER_MFD=1:-1000000:1000000", da40.TurnLeft("g1000"));
        Assert.Equal("input:AS1000_FMS_UPPER_PUSH_MFD=1", da40.Press("g1000", 1));
    }

    [Fact]
    public void g1000_turns_add_to_the_knobs_click_count_instead_of_setting_it()
    {
        // The 172's G1000: setting "=1" twice was no change, so only reversals worked. Every turn must be a step,
        // with a range no spin can reach (the count can start anywhere, and go below 0).
        var g1000 = Shipped.Tools.Single(t => t.Id == "g1000").Pages[0];
        var turns = new[] { g1000.Left.Cw, g1000.Left.Ccw, g1000.Right.Cw, g1000.Right.Ccw };

        Assert.All(turns, a =>
        {
            Assert.Equal(ActionKind.InputStep, a!.Kind);
            Assert.True(a.Min <= -100000 && a.Max >= 100000, $"{a} has a range a spin could reach");
        });
        Assert.Equal(1, g1000.Left.Cw!.Value);
        Assert.Equal(-1, g1000.Left.Ccw!.Value);
    }

    // --- G5s and G3X ---

    [Fact]
    public void milviz_310r_g5s_behind_its_tablet_option()
    {
        var mv = Msfs("AS5_1_KNOB", "AS5_2_KNOB");
        Assert.DoesNotContain(mv.Offered, id => id.StartsWith("g5"));

        mv.Sim.SetLVar("C310_TAB_G5", 1);

        Assert.Equal(2, mv.Offered.Count(id => id.StartsWith("g5")));
        Assert.Equal("input:AS5_2_KNOB=1", mv.TurnLeft("g5-2"));
        Assert.Equal("bvar:AS5_1_Knob_Button_Push | bvar:AS5_1_Knob_Button_Release", mv.Press("g5-1", 1));
    }

    [Fact]
    public void kitfox_all_four_g3x_knob_tools_reach_the_right_display_and_knob()
    {
        var kf = Msfs("AS3X_TOUCH_1_DIRECTTO", "AS3X_TOUCH_2_DIRECTTO");

        Assert.All(new[] { "g3x1-l", "g3x1-r", "g3x2-l", "g3x2-r" }, id => Assert.Contains(id, kf.Offered));
        Assert.Equal("input:AS3X_TOUCH_1_KNOB_OUTER_L=1", kf.TurnLeft("g3x1-l"));
        Assert.Equal("bvar:AS3X_Touch_2_Knob_Inner_Button_R_Push | bvar:AS3X_Touch_2_Knob_Inner_Button_R_Release", kf.Press("g3x2-r", 1));
    }

    [Fact]
    public void on_a_g5_tool_the_gps_keys_still_go_to_the_gps()
    {
        // A G5 only has knobs. This uses a router without the select-the-unit callback.
        var ac = Msfs("AS530_GPS_INNER", "AS530_CDI", "AS5_1_KNOB");
        ac.Sim.SetLVar("C310_TAB_G5", 1);
        var router = new KeyRouter(Catalog, ac.Sim, () => ac.Controller.Current, _ => { });
        ac.Controller.SelectTool(t => t.Id == "g5-1");
        ac.Sim.Executed.Clear();

        router.Handle(13, true);

        Assert.Equal(new[] { "input:AS530_CDI=1" }, ac.Sim.Executed.Select(a => a.ToString()));
    }
}
