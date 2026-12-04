using Clikstp.Core;
using Clikstp.Core.Avionics;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The default avionics catalog (data/avionics/msfs.json): which GPS units an aircraft has, which spelling of their
/// events it uses, and what each of the pad's 16 keys sends. Each test hands the resolver the event names an aircraft
/// was seen to have (from Recon captures) and, where it matters, L-var values.
/// Keys by number: 3 = +, 4 = -, 7 = D->, 8 = MENU, 9 = MSG, 11 = CLR, 13 = CDI, 15 = FPL.
/// </summary>
public class AvionicsKeysTests
{
    private static readonly AvionicsCatalog Catalog = AvionicsCatalog.LoadFile(Repo.File("data", "avionics", "msfs.json"));

    private static IReadOnlyList<ResolvedFamily> Resolve(IEnumerable<string> names, Func<string, double?>? lvar = null)
    {
        var set = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        return KeyResolver.Resolve(Catalog, set.Contains, lvar ?? (_ => null));
    }

    private static Func<string, double?> LVars(Dictionary<string, double> values) => n => values.TryGetValue(n, out var v) ? v : null;

    private static string On(IEnumerable<ResolvedFamily> families) => string.Join(",", families.Where(f => f.Active).Select(f => f.Family.Id));

    private static string Press(ResolvedFamily f, int key) => f.Keys[key].Press.ToString();

    [Fact]
    public void shipped_catalog_has_11_keys_and_its_families_in_order()
    {
        Assert.Equal(11, Catalog.Keys.Count);
        Assert.Equal(new[] { "gns530", "gns430", "g1000", "gtn750", "gtn650", "g3x1", "g3x2", "g5-1", "g5-2", "xp-gns1", "xp-gns2", "xp-g1000", "xp-gcu478" },
            Catalog.Families.Select(f => f.Id));
    }

    [Fact]
    public void disabled_lvars_are_listed_for_watching()
    {
        Assert.Contains("XMLVAR_GPS_DISABLED_AS530_1", KeyResolver.DisabledVariables(Catalog));
    }

    // --- X-Plane ---

    private static readonly string[] XpGnsNames = new[] { "cdi", "clr", "direct", "ent", "fpl", "menu", "msg", "obs", "proc", "zoom_in", "zoom_out" }
        .SelectMany(k => new[] { "sim/GPS/g430n1_" + k, "sim/GPS/g430n2_" + k }).ToArray();

    [Fact]
    public void xplane_gns_1_comes_first_with_all_11_keys()
    {
        var found = Resolve(XpGnsNames);
        var gns1 = found.First(f => f.Active);

        Assert.Equal(2, found.Count);
        Assert.Equal("xp-gns1", gns1.Family.Id);
        Assert.Equal(11, gns1.Keys.Count);
    }

    [Fact]
    public void xplane_gns_keys_cdi_zoom_and_a_held_clr()
    {
        var gns1 = Resolve(XpGnsNames).Single(f => f.Family.Id == "xp-gns1");

        Assert.Equal("cmd:sim/GPS/g430n1_cdi", Press(gns1, 13));
        Assert.Equal("cmd:sim/GPS/g430n1_zoom_out", Press(gns1, 3));          // + zooms out
        Assert.Equal("cmd-begin:sim/GPS/g430n1_clr", Press(gns1, 11));        // CLR is held while the key is
        Assert.Equal("cmd-end:sim/GPS/g430n1_clr", gns1.Keys[11].Release!.ToString());
    }

    [Fact]
    public void xplane_gns_2_keys_use_n2()
    {
        Assert.Equal("cmd:sim/GPS/g430n2_direct", Press(Resolve(XpGnsNames).Single(f => f.Family.Id == "xp-gns2"), 7));
    }

    [Fact]
    public void xplane_g1000_mfd_keys_with_cdi_obs_msg_on_the_pfd_softkeys()
    {
        var names = new[] { "fms_inner_up", "range_up", "range_down", "direct", "menu", "clr", "ent", "fpl", "proc" }.Select(k => "sim/GPS/g1000n3_" + k)
            .Concat(new[] { "softkey5", "softkey6", "softkey12" }.Select(k => "sim/GPS/g1000n1_" + k));
        var g1000 = Resolve(names).Single(f => f.Family.Id == "xp-g1000");

        Assert.True(g1000.Active);
        Assert.Equal(11, g1000.Keys.Count);
        Assert.Equal("cmd:sim/GPS/g1000n3_range_up", Press(g1000, 3));
        Assert.Equal("cmd:sim/GPS/g1000n1_softkey6", Press(g1000, 13));      // CDI
        Assert.Equal("cmd:sim/GPS/g1000n1_softkey12", Press(g1000, 9));      // MSG
        Assert.Equal("cmd-end:sim/GPS/g1000n3_clr", g1000.Keys[11].Release!.ToString());
    }

    [Fact]
    public void xplane_gcu_478_has_eight_keys_slash_separated_and_no_cdi()
    {
        var names = new[] { "fms", "range_up", "range_down", "direct", "menu", "clr", "ent", "fpl", "proc" }.Select(k => "sim/GPS/gcu478/" + k);
        var gcu = Resolve(names).Single(f => f.Family.Id == "xp-gcu478");

        Assert.True(gcu.Active);
        Assert.Equal(8, gcu.Keys.Count);
        Assert.Equal("cmd:sim/GPS/gcu478/direct", Press(gcu, 7));
        Assert.Equal("cmd-begin:sim/GPS/gcu478/clr", Press(gcu, 11));
        Assert.False(gcu.Keys.ContainsKey(13));
    }

    [Fact]
    public void msfs_aircraft_never_get_the_xplane_units()
    {
        var found = KeyResolver.Resolve(Catalog, n => n.StartsWith("AS530"), _ => null);

        Assert.DoesNotContain(found, f => f.Family.Id.StartsWith("xp-"));
    }

    // --- Asobo 172: AS530 + AS430_GNS430, zoom through INSTRUMENT_RANGE_ZOOM_*_GNS530/430 ---

    private static readonly string[] C172 =
    {
        "AS530_GPS_INNER", "AS530_DIRECTTO", "AS530_MENU", "AS530_MSG", "AS530_CLR", "AS530_ENT", "AS530_CDI", "AS530_OBS",
        "AS530_FPL", "AS530_PROC", "INSTRUMENT_RANGE_ZOOM_OUT_GNS530", "INSTRUMENT_RANGE_ZOOM_IN_GNS530",
        "AS430_GNS430_GPS_INNER", "AS430_GNS430_CDI", "AS430_GNS430_CLR", "INSTRUMENT_RANGE_ZOOM_OUT_GNS430",
    };

    [Fact]
    public void c172_530_found_with_all_11_keys()
    {
        var found = Resolve(C172);
        var gns530 = found.Single(f => f.Family.Id == "gns530");

        Assert.Equal(2, found.Count);
        Assert.True(gns530.Active);
        Assert.Equal(11, gns530.Keys.Count);
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_OUT_GNS530=1", Press(gns530, 3));   // + uses the GNS530 zoom spelling
    }

    [Fact]
    public void c172_clr_is_a_push_and_release_pair()
    {
        var gns530 = Resolve(C172).Single(f => f.Family.Id == "gns530");

        Assert.Equal("bvar:AS530_CLR_Push", Press(gns530, 11));
        Assert.Equal("bvar:AS530_CLR_Release", gns530.Keys[11].Release!.ToString());
    }

    [Fact]
    public void c172_430_uses_the_AS430_GNS430_spelling()
    {
        var gns430 = Resolve(C172).Single(f => f.Family.Id == "gns430");

        Assert.Equal("asobo-gns430", gns430.Variant.Id);
        Assert.Equal("input:AS430_GNS430_CDI=1", Press(gns430, 13));
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_OUT_GNS430=1", Press(gns430, 3));
        Assert.False(gns430.Keys.ContainsKey(8));   // its MENU event isn't in this set: the key stays unmapped
    }

    // --- A2A Comanche: L:AvionicsConfiguration is a bitmask, 2 = 430, 4 = 530, 8 = GTN 750, 16 = GTN 650 ---

    private static readonly string[] Pa24 =
        { "AS530_GPS_INNER", "AS530_MENU", "AS430_GPS_INNER", "AS430_MENU", "GTN750_HOMEPUSH_TOGGLE", "GTN650_HOMEPUSH_TOGGLE" };

    // Stale or misleading disabled L-vars mustn't matter in the Comanche: the 430's lives on _2, and _1 stays 1.
    private static IReadOnlyList<ResolvedFamily> Comanche(double config) =>
        Resolve(Pa24, n => n == "AvionicsConfiguration" ? config : n.StartsWith("XMLVAR_GPS_DISABLED") ? 1 : null);

    [Fact]
    public void comanche_a2a_variants_win_over_wt()
    {
        var found = Comanche(24);

        Assert.Equal("a2a-as530", found.Single(f => f.Family.Id == "gns530").Variant.Id);
        Assert.Equal("a2a-as430", found.Single(f => f.Family.Id == "gns430").Variant.Id);
    }

    [Theory]
    [InlineData(24, "gtn750,gtn650")]   // GTN 750 + 650
    [InlineData(8, "gtn750")]           // GTN 750 only
    [InlineData(6, "gns530,gns430")]    // GNS 530 + 430: the 430 is on although its _1 L-var reads 1
    [InlineData(0, "")]                 // no GPS
    public void comanche_the_tablet_decides_which_units_are_on(double config, string on)
    {
        Assert.Equal(on, On(Comanche(config)));
    }

    [Fact]
    public void comanche_before_the_tablet_is_read_nothing_is_on()
    {
        // No plain-WT spelling stands in for A2A's.
        Assert.Equal("", On(Resolve(Pa24)));
    }

    [Fact]
    public void comanche_gtn_750_is_primary_with_home_on_menu_and_direct_to_on_d()
    {
        var gtn = Comanche(24).First(f => f.Active);

        Assert.Equal("gtn750", gtn.Family.Id);
        Assert.Equal(11, gtn.Keys.Count);
        Assert.Equal("hvar:GTN750_HomePush", Press(gtn, 8));
        Assert.Equal("hvar:GTN750_DirectToPush", Press(gtn, 7));
    }

    [Fact]
    public void comanche_gtn_touch_screen_buttons_from_pms50s_events_list()
    {
        var gtn = Comanche(24).First(f => f.Active);

        Assert.Equal("hvar:GTN750_BACK", Press(gtn, 11));                             // CLR = BACK
        Assert.Equal("hvar:GTN750_GoToPage-HOME-PageFlighPlan", Press(gtn, 15));      // FPL = the Flight Plan page
    }

    [Fact]
    public void comanche_gtn_650_keys_use_its_numbered_h_events()
    {
        var gtn650 = Comanche(24).Single(f => f.Family.Id == "gtn650");

        Assert.Equal("hvar:GTN650_2_HomePush", Press(gtn650, 8));
        Assert.Equal("hvar:GTN650_2_DirectToPush", Press(gtn650, 7));
    }

    [Fact]
    public void comanche_the_tablet_decides_even_when_pms50_says_its_running()
    {
        var names = Pa24.Concat(new[] { "L:PMS50_GTN750_INSTALLED", "L:PMS50_GTN750_RUNNING", "L:PMS50_GTN650_INSTALLED", "L:PMS50_GTN650_RUNNING" });
        var gtn750 = Resolve(names, n => n == "AvionicsConfiguration" ? 6 : n.StartsWith("PMS50_") ? 1 : null).Single(f => f.Family.Id == "gtn750");

        Assert.Equal("a2a-gtn750", gtn750.Variant.Id);
        Assert.False(gtn750.Active);
    }

    // --- Parallel 42 Kitfox: two G3X Touch displays, no GNS ---

    private static readonly string[] Kitfox =
        { "AS3X_TOUCH_1_DIRECTTO", "AS3X_TOUCH_1_MENU", "AS3X_TOUCH_1_BACK", "AS3X_TOUCH_2_DIRECTTO", "AS3X_TOUCH_2_MENU", "AS3X_TOUCH_2_BACK" };

    [Fact]
    public void kitfox_g3x_1_is_primary_with_d_menu_and_back_on_clr()
    {
        var found = Resolve(Kitfox);
        var g3x = found.First(f => f.Active);

        Assert.Equal(2, found.Count);
        Assert.Equal("g3x1", g3x.Family.Id);
        Assert.Equal(3, g3x.Keys.Count);
        Assert.Equal("input:AS3X_TOUCH_1_DIRECTTO=1", Press(g3x, 7));
        Assert.Equal("input:AS3X_TOUCH_1_BACK=1", Press(g3x, 11));
    }

    [Fact]
    public void kitfox_a_pms50_lvar_left_over_from_another_aircraft_doesnt_conjure_a_gtn()
    {
        Assert.DoesNotContain(Resolve(Kitfox.Append("L:PMS50_GTN750_INSTALLED")), f => f.Family.Id == "gtn750");
    }

    // --- Black Square TBM 850: AS530_1_ and AS530_2_, only unit 2 fitted; a PMS50 GTN 750 found by its L-vars ---

    private static IReadOnlyList<ResolvedFamily> Tbm850() => Resolve(
        new[] { "AS530_1_GPS_INNER", "AS530_1_CDI", "AS530_2_GPS_INNER", "AS530_2_CDI", "AS530_2_RANGE_ZOOM",
                "L:PMS50_GTN750_INSTALLED", "L:PMS50_GTN750_RUNNING", "L:PMS50_GTN650_INSTALLED", "L:PMS50_GTN650_RUNNING" },
        LVars(new()
        {
            ["XMLVAR_GPS_DISABLED_AS530_1"] = 1,
            ["XMLVAR_GPS_DISABLED_AS530_2"] = 0,
            ["PMS50_GTN750_RUNNING"] = 1,
            ["PMS50_GTN650_RUNNING"] = 0,
        }));

    [Fact]
    public void tbm850_the_fitted_530_unit_2_wins_over_unit_1()
    {
        var gns530 = Tbm850().Single(f => f.Family.Id == "gns530");

        Assert.Equal("wt-as530-2", gns530.Variant.Id);
        Assert.True(gns530.Active);
        Assert.Equal("input:AS530_2_CDI=1", Press(gns530, 13));
        Assert.Equal("input:AS530_2_RANGE_ZOOM=0", Press(gns530, 3));
    }

    [Fact]
    public void tbm850_pms50_gtn_750_found_by_lvars_and_on_while_running()
    {
        var gtn750 = Tbm850().Single(f => f.Family.Id == "gtn750");

        Assert.Equal("pms50-gtn750", gtn750.Variant.Id);
        Assert.True(gtn750.Active);
        Assert.Equal("hvar:GTN750_HomePush", Press(gtn750, 8));
    }

    [Fact]
    public void tbm850_gtn_650_installed_but_not_running_is_off()
    {
        Assert.False(Tbm850().Single(f => f.Family.Id == "gtn650").Active);
    }

    // --- Other aircraft ---

    [Fact]
    public void milviz_310r_gtns_on_and_the_gns_events_present_but_switched_off()
    {
        var found = Resolve(
            new[] { "AS530_GPS_INNER", "AS430_GPS_INNER", "L:PMS50_GTN750_INSTALLED", "L:PMS50_GTN750_RUNNING", "L:PMS50_GTN650_INSTALLED", "L:PMS50_GTN650_RUNNING" },
            LVars(new()
            {
                ["XMLVAR_GPS_DISABLED_AS530_1"] = 1,
                ["XMLVAR_GPS_DISABLED_AS430_1"] = 1,
                ["PMS50_GTN750_RUNNING"] = 1,
                ["PMS50_GTN650_RUNNING"] = 1,
            }));

        Assert.Equal("gtn750,gtn650", On(found));
    }

    [Fact]
    public void carenado_182q_AS430_AS430_and_zoom_through_the_AS530_AS430_spellings()
    {
        var found = Resolve(new[] { "AS530_GPS_INNER", "AS530_CDI", "AS430_AS430_GPS_INNER", "AS430_AS430_CDI",
            "INSTRUMENT_RANGE_ZOOM_IN_AS430", "INSTRUMENT_RANGE_ZOOM_OUT_AS430", "INSTRUMENT_RANGE_ZOOM_IN_AS530", "INSTRUMENT_RANGE_ZOOM_OUT_AS530" });
        var gns430 = found.Single(f => f.Family.Id == "gns430");
        var gns530 = found.Single(f => f.Family.Id == "gns530");

        Assert.Equal("carenado-as430", gns430.Variant.Id);
        Assert.Equal("input:AS430_AS430_CDI=1", Press(gns430, 13));
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_OUT_AS430=1", Press(gns430, 3));
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_IN_AS530=1", Press(gns530, 4));
    }

    [Fact]
    public void dv20_the_uid_spelling_and_its_zoom()
    {
        var gns430 = Resolve(new[] { "AS430_[UID]_GPS_INNER", "AS430_[UID]_MSG", "INSTRUMENT_RANGE_ZOOM_IN_[UID]" }).Single();

        Assert.Equal("uid-as430", gns430.Variant.Id);
        Assert.Equal("input:AS430_[UID]_MSG=1", Press(gns430, 9));
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_IN_[UID]=1", Press(gns430, 4));
    }

    [Fact]
    public void pa28_plain_AS430_zooms_with_RANGE_ZOOM_and_is_off_when_its_lvar_is_1()
    {
        var gns430 = Resolve(new[] { "AS430_GPS_INNER", "AS430_RANGE_ZOOM", "AS430_CDI" },
            n => n == "XMLVAR_GPS_DISABLED_AS430_1" ? 1 : null).Single();

        Assert.Equal("wt-as430", gns430.Variant.Id);
        Assert.False(gns430.Active);
        Assert.Equal("input:AS430_RANGE_ZOOM=0", Press(gns430, 3));
    }

    [Fact]
    public void cows_da40_wt_style_g1000()
    {
        var g1000 = Resolve(new[] { "AS1000_MFD_1_DIRECTTO", "AS1000_MFD_1_CLEAR", "AS1000_PFD_1_SOFTKEY_6" }).Single();

        Assert.Equal("wt", g1000.Variant.Style);
        Assert.Equal("bvar:AS1000_MFD_1_CLEAR_PUSH", Press(g1000, 11));
        Assert.Equal("input:AS1000_PFD_1_SOFTKEY_6=1", Press(g1000, 13));
        Assert.False(g1000.Keys.ContainsKey(9));
    }

    [Fact]
    public void asobo_da40_asobo_style_g1000_with_clr_a_plain_input_event()
    {
        var g1000 = Resolve(new[] { "AS1000_DIRECTTO_MFD", "AS1000_CLR_MFD" }).Single();

        Assert.Equal("asobo", g1000.Variant.Style);
        Assert.Equal("input:AS1000_CLR_MFD=1", Press(g1000, 11));
        Assert.Null(g1000.Keys[11].Release);
    }
}

/// <summary>
/// The key router: where a key press goes. To the selected tool's unit, else to the aircraft's primary unit (selecting
/// its tool first). Uses the Asobo 172's set (a 530 and a 430).  This is probably one of the features I'm
/// happiest about since it will shortcut to the primary GPS if you hit the D-> button, for example.
/// </summary>
public class KeyRouterTests
{
    private static readonly AvionicsCatalog Catalog = AvionicsCatalog.LoadFile(Repo.File("data", "avionics", "msfs.json"));

    private static readonly string[] C172 =
    {
        "AS530_GPS_INNER", "AS530_DIRECTTO", "AS530_MENU", "AS530_MSG", "AS530_CLR", "AS530_ENT", "AS530_CDI", "AS530_OBS",
        "AS530_FPL", "AS530_PROC", "INSTRUMENT_RANGE_ZOOM_OUT_GNS530", "INSTRUMENT_RANGE_ZOOM_IN_GNS530",
        "AS430_GNS430_GPS_INNER", "AS430_GNS430_CDI", "AS430_GNS430_CLR", "INSTRUMENT_RANGE_ZOOM_OUT_GNS430",
    };

    private readonly FakeSim _sim = new();
    private readonly List<string> _log = new();
    private readonly List<string> _selected = new();
    private readonly KeyRouter _router;
    private Tool? _current;

    public KeyRouterTests()
    {
        _router = new KeyRouter(Catalog, _sim, () => _current, _log.Add, unit => { _selected.Add(unit.Family.Id); return true; });
        _sim.Connect(C172);
    }

    private static Tool GpsTool(string id, string label, string? unit = null, params string[] requires) =>
        new(id, label, null, requires, Array.Empty<ToolPage>(), Unit: unit);

    private string LastSent => _sim.Executed.Last().ToString();

    [Fact]
    public void the_router_watches_the_disabled_lvars_and_logs_what_it_found()
    {
        Assert.Contains("XMLVAR_GPS_DISABLED_AS530_1", _sim.Watched);
        Assert.Contains(_log, l => l.StartsWith("Keys: GNS 530 (11 keys"));
    }

    [Fact]
    public void from_a_radio_tool_a_key_selects_the_primary_gps_then_presses()
    {
        _current = GpsTool("com1", "COM 1");

        _router.Handle(13, true);

        Assert.Equal(new[] { "gns530" }, _selected);
        Assert.Equal("input:AS530_CDI=1", LastSent);
    }

    [Fact]
    public void on_the_430_tool_keys_go_to_the_430_and_the_selection_stays()
    {
        _current = GpsTool("gns430", "GNS 430", unit: "gns430");

        _router.Handle(13, true);

        Assert.Empty(_selected);
        Assert.Equal("input:AS430_GNS430_CDI=1", LastSent);
    }

    [Fact]
    public void an_older_430_tool_without_a_unit_is_still_the_430()
    {
        // An older tools.json: no "unit" (or "keys"), only the unit's requirements.
        _current = GpsTool("gns430", "GNS 430", unit: null, "AS430_GNS430_GPS_INNER");

        _router.Handle(3, true);

        Assert.Empty(_selected);
        Assert.Equal("input:INSTRUMENT_RANGE_ZOOM_OUT_GNS430=1", LastSent);
    }

    [Fact]
    public void a_plain_button_sends_nothing_on_release_but_clr_sends_push_then_release()
    {
        _current = GpsTool("gns430", "GNS 430", unit: "gns430");
        _router.Handle(13, true);
        int before = _sim.Executed.Count;

        _router.Handle(13, false);
        Assert.Equal(before, _sim.Executed.Count);

        _router.Handle(11, true);
        _router.Handle(11, false);
        Assert.Equal("bvar:AS430_GNS430_CLR_Push", _sim.Executed[^2].ToString());
        Assert.Equal("bvar:AS430_GNS430_CLR_Release", _sim.Executed[^1].ToString());
    }

    [Fact]
    public void the_430_switched_off_keys_fall_back_to_the_530()
    {
        // Making an assumption that the 430 can actually be shut off...I don't think it
        // can based on my recollection.
        _current = GpsTool("gns430", "GNS 430", unit: "gns430");

        _sim.SetLVar("XMLVAR_GPS_DISABLED_AS430_1", 1);
        _router.Handle(13, true);

        Assert.Equal("input:AS530_CDI=1", LastSent);
        Assert.Null(_router.ActiveVariant("gns430"));                 // switched off: no active spelling
        Assert.Equal("AS530", _router.ActiveVariant("gns530")?.Unit);
        Assert.Null(_router.ActiveVariant("nope"));
    }

    [Fact]
    public void switching_the_430_back_on_raises_changed()
    {
        _sim.SetLVar("XMLVAR_GPS_DISABLED_AS430_1", 1);
        int changes = 0;
        _router.Changed += () => changes++;

        _sim.SetLVar("XMLVAR_GPS_DISABLED_AS430_1", 0);

        Assert.Equal(1, changes);
        Assert.Equal("AS430_GNS430", _router.ActiveVariant("gns430")?.Unit);
    }

    [Fact]
    public void an_unmapped_key_is_logged_once()
    {
        _current = GpsTool("com1", "COM 1");
        _sim.SetInputs("AS530_GPS_INNER", "AS530_CDI");   // a 530 with only CDI mapped

        _router.Handle(8, true);
        _router.Handle(8, true);

        Assert.Single(_log, l => l.Contains("Key 8: nothing mapped for the GNS 530"));
    }
}
