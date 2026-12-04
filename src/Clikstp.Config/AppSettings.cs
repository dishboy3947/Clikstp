using System.Globalization;
using System.Text.Json;

namespace Clikstp.Config;

/// <summary>settings.json: how the app behaves, as opposed to tools.json, which says what the pad controls.</summary>
public sealed class AppSettings
{
    public int Schema { get; set; } = 1;
    public DeviceSettings Device { get; set; } = new();
    public AudioSettings Audio { get; set; } = new();
    public WebSettings Web { get; set; } = new();
    public MsfsSettings Msfs { get; set; } = new();
    public XPlaneSettings XPlane { get; set; } = new();
}

/// <summary>
/// MSFS 2024, through SimConnect. Off: CLIKSTP stops looking for MSFS and the page hides the MSFS tools (for someone
/// who only flies X-Plane). A build without MSFS support never looks for it either way.
/// </summary>
public sealed class MsfsSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// An MSFS 2024 SDK whose SimConnect to use instead of the copy shipped next to the app: the SDK folder, its
    /// "SimConnect SDK" folder or that one's "lib". Empty: the app's own copy, else an SDK in the usual places.
    /// </summary>
    public string? SimConnect { get; set; }
}

/// <summary>
/// X-Plane 12 (12.1.4 or later), reached through X-Plane's own local web API. While enabled, CLIKSTP looks for X-Plane
/// as well as MSFS and uses whichever is running.
/// </summary>
public sealed class XPlaneSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>X-Plane's web API port: 8086 unless X-Plane was started with --web_server_port.</summary>
    public int Port { get; set; } = DefaultPort;

    public const int DefaultPort = 8086;
}

/// <summary>
/// The local web API (status, live events, config editing) that the config UI and an in-sim panel use. It only ever
/// listens on 127.0.0.1, so nothing on the network can reach it.
/// </summary>
public sealed class WebSettings
{
    public bool Enabled { get; set; } = true;
    public int Port { get; set; } = DefaultPort;

    /// <summary>
    /// Phones and tablets on this network may open the page and use the pad from it: it listens on the network as
    /// well, and another device can read the page, pick tools and work the encoders, but not change tools or settings.
    /// Those are made on this computer. Off: this computer only.
    /// </summary>
    public bool Lan { get; set; }

    /// <summary>
    /// Extra web origins allowed to call the API from a browser, e.g. "http://localhost:5173" for UI development.
    /// MSFS panels (coui://) and pages served by the API itself are always allowed.
    /// </summary>
    public List<string> AllowedOrigins { get; set; } = new();

    public const int DefaultPort = 8780;
}

public sealed class DeviceSettings
{
    /// <summary>Hex, e.g. "D010". Empty means any device with the Raw HID usage (fine with one QMK board).</summary>
    public string? VendorId { get; set; }

    /// <summary>Hex, e.g. "1601".</summary>
    public string? ProductId { get; set; }

    public int? VendorIdValue => SettingsLoader.ParseHex(VendorId, "device.vendorId");
    public int? ProductIdValue => SettingsLoader.ParseHex(ProductId, "device.productId");
}

public sealed class AudioSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>A note per tool when the big encoder moves; also the connect / disconnect chimes and the page click.</summary>
    public bool Tones { get; set; } = true;

    /// <summary>Speak the selected tool's name ("Speak selected tool" on the page).</summary>
    public bool Speech { get; set; } = true;

    /// <summary>Speak the new active frequency when the radio swaps. Unset: follows the older "speakReadouts".</summary>
    public bool? SpeakActive { get; set; }

    /// <summary>Speak the standby frequency (or squawk, altimeter...) as it's tuned. Unset: follows "speakReadouts".</summary>
    public bool? SpeakStandby { get; set; }

    /// <summary>The older switch for both of the above, from before they were separate. Still read.</summary>
    public bool SpeakReadouts { get; set; } = false;

    public bool SpeaksActive => SpeakActive ?? SpeakReadouts;
    public bool SpeaksStandby => SpeakStandby ?? SpeakReadouts;

    /// <summary>-10 (slowest) to 10 (fastest).</summary>
    public int VoiceRate { get; set; } = 1;

    public int SelectDelayMs { get; set; } = 400;
    public int ReadoutDelayMs { get; set; } = 700;
}

public static class SettingsLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppSettings Parse(string json)
    {
        AppSettings s;
        try { s = JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings(); }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }

        s.Device ??= new DeviceSettings();
        s.Audio ??= new AudioSettings();
        s.Web ??= new WebSettings();
        s.Msfs ??= new MsfsSettings();
        s.XPlane ??= new XPlaneSettings();
        s.Web.AllowedOrigins ??= new List<string>();
        Validate(s);
        return s;
    }

    private static void Validate(AppSettings s)
    {
        if (s.Schema != 1) throw new FormatException($"schema {s.Schema} is not supported (expected 1).");
        _ = s.Device.VendorIdValue;    // throws on a bad hex value
        _ = s.Device.ProductIdValue;

        var a = s.Audio;
        if (a.VoiceRate is < -10 or > 10) throw new FormatException("audio.voiceRate must be between -10 and 10.");
        if (a.SelectDelayMs is < 0 or > 5000) throw new FormatException("audio.selectDelayMs must be between 0 and 5000.");
        if (a.ReadoutDelayMs is < 0 or > 5000) throw new FormatException("audio.readoutDelayMs must be between 0 and 5000.");

        if (s.Web.Port is < 1024 or > 65535) throw new FormatException("web.port must be between 1024 and 65535.");
        if (s.XPlane.Port is < 1 or > 65535) throw new FormatException("xplane.port must be between 1 and 65535.");
        foreach (var o in s.Web.AllowedOrigins)
            if (!Uri.TryCreate(o, UriKind.Absolute, out var u) || u.AbsolutePath != "/" || o.EndsWith('/'))
                throw new FormatException($"web.allowedOrigins: \"{o}\" is not an origin like \"http://localhost:5173\" (scheme, host and port, no path).");
    }

    internal static int? ParseHex(string? text, string field)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        if (int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v) && v is >= 0 and <= 0xFFFF) return v;
        throw new FormatException($"{field} \"{text}\" is not a 4-digit hex id like \"D010\".");
    }
}
