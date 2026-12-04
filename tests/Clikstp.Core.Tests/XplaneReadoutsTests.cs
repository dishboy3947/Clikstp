using Clikstp.XPlane;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>The pad's second line in X-Plane, from its datarefs: the same text as in MSFS.</summary>
public class XplaneReadoutsTests
{
    private static readonly Dictionary<string, double> Values = new()
    {
        ["sim/cockpit2/radios/actuators/com1_frequency_hz_833"] = 121500,
        ["sim/cockpit2/radios/actuators/com1_standby_frequency_hz_833"] = 118005,
        ["sim/cockpit2/radios/actuators/nav1_frequency_hz"] = 11030,
        ["sim/cockpit2/radios/actuators/nav1_standby_frequency_hz"] = 11650,
        ["sim/cockpit2/radios/actuators/transponder_code"] = 1200,
        ["sim/cockpit2/gauges/actuators/barometer_setting_in_hg_pilot"] = 29.92,
    };

    private readonly Dictionary<string, string> _readouts =
        XPlaneReadouts.Compute(n => Values.TryGetValue(n, out var v) ? v : null).ToDictionary(p => p.Key, p => p.Text);

    [Fact]
    public void com_in_khz()
    {
        Assert.Equal("121.500 / 118.005", _readouts["com1"]);
    }

    [Fact]
    public void nav_in_10_khz()
    {
        Assert.Equal("110.300 / 116.500", _readouts["nav1"]);
    }

    [Fact]
    public void transponder_and_altimeter_as_in_msfs()
    {
        Assert.Equal("1200", _readouts["xpdr"]);
        Assert.Equal("29.92 inHg 1013 mbar", _readouts["altimeter1"]);
    }

    [Fact]
    public void readouts_without_values_are_left_out()
    {
        Assert.False(_readouts.ContainsKey("com2"));
        Assert.False(_readouts.ContainsKey("altimeter2"));
    }

    [Fact]
    public void hz_are_accepted_too()
    {
        Assert.Equal(121.5, XPlaneReadouts.Mhz(121_500_000));
    }
}
