using System.Globalization;

namespace Clikstp.Core;

/// <summary>
/// The FD tools' readouts (the pad's second line), the same text in MSFS and X-Plane. The tool's name is on the
/// first line, so these are just the value: "270", "5500 ft", "+500 fpm", "090". Readout keys: "ap-hdg", "ap-alt",
/// "ap-vs", "crs1", "crs2".
/// </summary>
public static class FdReadouts
{
    public const string Heading = "ap-hdg";
    public const string Altitude = "ap-alt";
    public const string VerticalSpeed = "ap-vs";
    public const string Course1 = "crs1";
    public const string Course2 = "crs2";

    /// <summary>A heading or course in whole degrees, three digits, 360 shown as 000: "270", "090".</summary>
    public static string Degrees(double degrees)
    {
        int d = (int)Math.Round(degrees, MidpointRounding.AwayFromZero) % 360;
        if (d < 0) d += 360;
        return d.ToString("D3", CultureInfo.InvariantCulture);
    }

    /// <summary>The selected altitude: "5500 ft".</summary>
    public static string Feet(double feet) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(feet, MidpointRounding.AwayFromZero):0} ft");

    /// <summary>The vertical speed target, to the nearest 10 fpm, with its sign: "+500 fpm", "-1200 fpm", "0 fpm".</summary>
    public static string Fpm(double fpm)
    {
        double r = Math.Round(fpm / 10, MidpointRounding.AwayFromZero) * 10;
        return r == 0 ? "0 fpm" : string.Create(CultureInfo.InvariantCulture, $"{r:+0;-0} fpm");
    }
}
