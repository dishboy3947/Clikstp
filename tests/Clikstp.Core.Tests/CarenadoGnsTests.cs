using Clikstp.Core;
using Clikstp.Core.Avionics;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The Carenado F33 Bonanza's GNS 530 and 430: Carenado's own B: events (RADIO_&lt;button&gt;_530 / _430) over WT GNS
/// units 1 and 2. Event names from its capture and watch log, 2026-12-02.
/// </summary>
public class CarenadoGnsTests
{
    private static readonly AvionicsCatalog Catalog = AvionicsCatalog.LoadFile(Repo.File("data", "avionics", "msfs.json"));
    private static readonly ToolSet Shipped = ToolConfigLoader.LoadFile(Repo.File("src", "Clikstp.App", "defaults", "tools.json"));

    private static readonly string[] Buttons =
        { "CDI", "CLR", "COM_SWAP", "CRSR", "CRSR_PUSH", "DTO", "ENTER", "FPL", "GPS", "KHZ", "KHZ_PUSH", "MENU", "MHZ", "MSG",
          "NAV_SWAP", "OBS", "PROC", "SWITCH_RANGE" };

    private static readonly string[] F33 = Buttons.SelectMany(b => new[] { $"RADIO_{b}_530", $"RADIO_{b}_430" })
        .Concat(new[] { "RADIO_VERTICAL_NAV_530", "RADIO_HOME_PMS_GTN750", "RADIO_KHZ_TDS_GTN750", "INSTRUMENT_COM_1" }).ToArray();

    private static IReadOnlyList<ResolvedFamily> Resolve(Func<string, double?> lvar) =>
        KeyResolver.Resolve(Catalog, new HashSet<string>(F33, StringComparer.OrdinalIgnoreCase).Contains, lvar);

    private static readonly Func<string, double?> BothOn = n => n.StartsWith("XMLVAR_GPS_DISABLED_") ? 0 : null;

    [Fact]
    public void both_units_are_found_and_on()
    {
        var found = Resolve(BothOn);
        Assert.Equal("carenado-radio-530", found.Single(f => f.Family.Id == "gns530").Variant.Id);
        Assert.Equal("carenado-radio-430", found.Single(f => f.Family.Id == "gns430").Variant.Id);
        Assert.All(found.Where(f => f.Family.Id.StartsWith("gns")), f => Assert.True(f.Active));
    }

    [Theory]
    [InlineData(3, "input:RADIO_SWITCH_RANGE_530=0")]   // + : range out (the rocker's down: 5 -> 10)
    [InlineData(4, "input:RADIO_SWITCH_RANGE_530=1")]   // - : range in (its up: 10 -> 5)
    [InlineData(7, "input:RADIO_DTO_530=1")]
    [InlineData(8, "input:RADIO_MENU_530=1")]
    [InlineData(9, "input:RADIO_MSG_530=1")]
    [InlineData(11, "input:RADIO_CLR_530=1")]
    [InlineData(12, "input:RADIO_ENTER_530=1")]
    [InlineData(13, "input:RADIO_CDI_530=1")]
    [InlineData(14, "input:RADIO_OBS_530=1")]
    [InlineData(15, "input:RADIO_FPL_530=1")]
    [InlineData(16, "input:RADIO_PROC_530=1")]
    public void the_530s_keys_send_carenados_events(int key, string expected)
    {
        var gns = Resolve(BothOn).Single(f => f.Family.Id == "gns530");
        Assert.Equal(expected, gns.Keys[key].Press.ToString());
        Assert.Null(gns.Keys[key].Release);
    }

    [Fact]
    public void the_430s_keys_send_its_own()
    {
        var gns = Resolve(BothOn).Single(f => f.Family.Id == "gns430");
        Assert.Equal("input:RADIO_ENTER_430=1", gns.Keys[12].Press.ToString());
        Assert.Equal("input:RADIO_SWITCH_RANGE_430=1", gns.Keys[4].Press.ToString());
    }

    [Fact]
    public void the_430_goes_off_with_its_wt_flag()
    {
        var found = Resolve(n => n == "XMLVAR_GPS_DISABLED_AS430_2" ? 1 : n.StartsWith("XMLVAR_GPS_DISABLED_") ? 0 : null);
        Assert.True(found.Single(f => f.Family.Id == "gns530").Active);
        Assert.False(found.Single(f => f.Family.Id == "gns430").Active);
    }

    [Fact]
    public void the_carenado_knob_tools_are_offered_instead_of_the_plain_ones()
    {
        var sim = new FakeSim();
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        var router = new KeyRouter(Catalog, sim, () => controller.Current, _ => { },
            unit => controller.SelectTool(t => KeyRouter.ToolMatches(t, unit)));
        controller.ActiveUnit = router.ActiveVariant;
        router.Changed += controller.RefreshAvailability;
        foreach (var n in new[] { "XMLVAR_GPS_DISABLED_AS530_1", "XMLVAR_GPS_DISABLED_AS430_2" }) sim.SetLVar(n, 0);
        sim.Connect(F33);
        controller.RefreshAvailability();

        var offered = controller.Available.Select(t => t.Id).ToArray();
        Assert.Contains("gns530-carenado", offered);
        Assert.DoesNotContain("gns530", offered);
        Assert.DoesNotContain("gns430", offered);

        // A turn adds to the knob's running count
        // left encoder is the outer ring of the 530 unit
        // right encoder is the inner ring
        controller.SelectTool(t => t.Id == "gns530-carenado");
        sim.Executed.Clear();
        controller.Handle(new DeviceInput(0, InputKind.Cw));
        controller.Handle(new DeviceInput(1, InputKind.Ccw));
        Assert.Equal(new[] { "step:RADIO_GPS_530=1:-100000:100000", "step:RADIO_CRSR_530=-1:-100000:100000"}, sim.Executed.Select(e => e.ToString()));

        // The inner knob's push (CRSR) is a press and a let-go.
        sim.Executed.Clear();
        controller.Handle(new DeviceInput(1, InputKind.Press));
        controller.Handle(new DeviceInput(1, InputKind.Release));
        Assert.Equal(new[] { "bvar:RADIO_CRSR_PUSH_530_Toggle", "bvar:RADIO_CRSR_PUSH_530_Neutral" }, sim.Executed.Select(e => e.ToString()));
    }

    [Fact]
    public void a_wt_gns_aircraft_still_gets_the_plain_tool()
    {
        var sim = new FakeSim();
        var controller = new ToolController(Shipped, sim, new FakeFeedback());
        var router = new KeyRouter(Catalog, sim, () => controller.Current, _ => { },
            unit => controller.SelectTool(t => KeyRouter.ToolMatches(t, unit)));
        controller.ActiveUnit = router.ActiveVariant;
        router.Changed += controller.RefreshAvailability;
        sim.SetLVar("XMLVAR_GPS_DISABLED_AS530_1", 0);
        sim.Connect(new[] { "AS530_1_GPS_INNER", "AS530_1_GPS_OUTER", "AS530_1_ENT" });
        controller.RefreshAvailability();

        var offered = controller.Available.Select(t => t.Id).ToArray();
        Assert.Contains("gns530", offered);
        Assert.DoesNotContain("gns530-carenado", offered);
    }
}
