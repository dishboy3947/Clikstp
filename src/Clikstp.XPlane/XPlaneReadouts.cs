using System.Globalization;
using Clikstp.Core;

namespace Clikstp.XPlane;

/// <summary>
/// The pad's second line in X-Plane: the same readout keys and text as MSFS ("com1" → "121.500 / 118.000"), from
/// X-Plane's standard datarefs.
/// </summary>
public static class XPlaneReadouts
{
    private const string Radios = "sim/cockpit2/radios/actuators/";
    private const string Gauges = "sim/cockpit2/gauges/actuators/";
    private const string Autopilot = "sim/cockpit2/autopilot/";

    /// <summary>The datarefs the readouts need.</summary>
    public static IReadOnlyList<string> Datarefs { get; } = new[]
    {
        Radios + "com1_frequency_hz_833", Radios + "com1_standby_frequency_hz_833",
        Radios + "com2_frequency_hz_833", Radios + "com2_standby_frequency_hz_833",
        Radios + "nav1_frequency_hz", Radios + "nav1_standby_frequency_hz",
        Radios + "nav2_frequency_hz", Radios + "nav2_standby_frequency_hz",
        Radios + "transponder_code",
        Gauges + "barometer_setting_in_hg_pilot", Gauges + "barometer_setting_in_hg_copilot",
        Autopilot + "heading_dial_deg_mag_pilot", Autopilot + "altitude_dial_ft", Autopilot + "vvi_dial_fpm",
        Radios + "nav1_obs_deg_mag_pilot", Radios + "nav2_obs_deg_mag_pilot",
    };

    /// <summary>Every readout's text from the values known so far (a readout missing any value is left out).</summary>
    public static IEnumerable<(string Key, string Text)> Compute(Func<string, double?> value)
    {
        foreach (var n in new[] { 1, 2 })
        {
            if (Pair(value(Radios + $"com{n}_frequency_hz_833"), value(Radios + $"com{n}_standby_frequency_hz_833")) is { } com)
                yield return ($"com{n}", com);
        }
        foreach (var n in new[] { 1, 2 })
        {
            if (Pair(value(Radios + $"nav{n}_frequency_hz"), value(Radios + $"nav{n}_standby_frequency_hz")) is { } nav)
                yield return ($"nav{n}", nav);
        }
        if (value(Radios + "transponder_code") is { } code)
            yield return ("xpdr", ((int)Math.Round(code)).ToString("D4", CultureInfo.InvariantCulture));
        if (value(Gauges + "barometer_setting_in_hg_pilot") is { } a1) yield return ("altimeter1", Altimeter(a1));
        if (value(Gauges + "barometer_setting_in_hg_copilot") is { } a2) yield return ("altimeter2", Altimeter(a2));
        // The FD tools': the same text as in MSFS.
        if (value(Autopilot + "heading_dial_deg_mag_pilot") is { } hdg) yield return (FdReadouts.Heading, FdReadouts.Degrees(hdg));
        if (value(Autopilot + "altitude_dial_ft") is { } alt) yield return (FdReadouts.Altitude, FdReadouts.Feet(alt));
        if (value(Autopilot + "vvi_dial_fpm") is { } vs) yield return (FdReadouts.VerticalSpeed, FdReadouts.Fpm(vs));
        if (value(Radios + "nav1_obs_deg_mag_pilot") is { } crs1) yield return (FdReadouts.Course1, FdReadouts.Degrees(crs1));
        if (value(Radios + "nav2_obs_deg_mag_pilot") is { } crs2) yield return (FdReadouts.Course2, FdReadouts.Degrees(crs2));
    }

    /// <summary>
    /// A frequency dataref in MHz. X-Plane's COM *_833 datarefs are in kHz (121500) and the NAV ones in 10 kHz
    /// (11030 = 110.30); Hz is accepted too, to be safe.
    /// </summary>
    public static double Mhz(double raw) => raw >= 1e7 ? raw / 1e6 : raw >= 1e5 ? raw / 1e3 : raw / 100;

    private static string? Pair(double? active, double? standby) =>
        active is { } a && standby is { } s
            ? string.Create(CultureInfo.InvariantCulture, $"{Mhz(a):F3} / {Mhz(s):F3}")
            : null;

    // "29.92 inHg 1013 mbar", as in MSFS.
    public static string Altimeter(double inHg) =>
        string.Create(CultureInfo.InvariantCulture, $"{inHg:F2} inHg {inHg * 33.8639:F0} mbar");
}
