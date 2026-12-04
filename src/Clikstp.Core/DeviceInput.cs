namespace Clikstp.Core;

/// <summary>Event kinds. The numbers match the firmware's EVT_* constants.</summary>
public enum InputKind { Cw = 1, Ccw = 2, Press = 3, Release = 4 }
public enum Kb16EncoderControlAssignments { LeftEncoder = 0, RightEncoder = 1, BigEncoder = 2}

/// <summary>
/// The pad's layer, as far as the app is concerned (the RGB layer isn't reported: the pad sends nothing in it). The
/// numbers match the firmware's layer numbers.
/// </summary>
public enum PadLayer : byte { Normal = 0, FlightDirector = 2 }

/// <summary>One normalized event from the pad.</summary>
/// <param name="Control">Encoder number as the firmware reports it (0 = left, 1 = right, 2 = big by default).</param>
/// <param name="Count">Detents in this packet (the firmware currently sends 1 per packet).</param>
public readonly record struct DeviceInput(byte Control, InputKind Kind, int Count = 1);

/// <summary>Raw HID packet layout. Must match keymap.c: [0]=type [1]=control [2]=event [3]=count.</summary>
public static class HidProtocol
{
    public const byte MsgInput = 0x01;
    public const byte MsgFeedback = 0x02;
    public const byte MsgHeartbeat = 0x03;
    public const byte MsgDisplay = 0x04;
    public const byte MsgLayer = 0x05;

    /// <summary>Report size without Windows' leading report-ID byte.</summary>
    public const int PacketSize = 32;

    /// <summary>Key n (1..16) reports as control KeyControlBase - 1 + n, i.e. 16..31. Encoders are 0..2.</summary>
    public const byte KeyControlBase = 16;

    /// <summary>Characters per OLED line (128 px / 6 px).</summary>
    public const int DisplayColumns = 21;

    /// <summary>The key number (1..16) for a key control, or null for an encoder.</summary>
    public static int? KeyNumber(byte control) =>
        control >= KeyControlBase && control < KeyControlBase + 16 ? control - KeyControlBase + 1 : null;

    /// <summary>
    /// In the FD (flight director) layer, key n (2..16) reports as control FdKeyControlBase - 1 + n, i.e. 33..47.
    /// Keys 1 and 5 have no FD number: they're the RGB and FD layer keys.
    /// </summary>
    public const byte FdKeyControlBase = 32;

    /// <summary>The key number (2..16) for an FD-layer key control, or null.</summary>
    public static int? FdKeyNumber(byte control) =>
        control > FdKeyControlBase && control < FdKeyControlBase + 16 && control != FdKeyControlBase + 4
            ? control - FdKeyControlBase + 1 : null;

    /// <summary>
    /// Parses a layer report, [0x05, layer]: sent when the pad changes layer, and again whenever the app (re)connects.
    /// An unknown layer number counts as the normal layer. 0x05 is bi-directional, as I've
    /// added functionality to surface encoder usage on the web app interface.
    /// </summary>
    public static bool TryParseLayer(ReadOnlySpan<byte> report, out PadLayer layer)
    {
        layer = PadLayer.Normal;
        if (report.Length < 2 || report[0] != MsgLayer) return false;
        layer = report[1] == (byte)PadLayer.FlightDirector ? PadLayer.FlightDirector : PadLayer.Normal;
        return true;
    }

    /// <summary>A heartbeat: tells the pad the app is alive, so it keeps showing the app's text.</summary>
    public static byte[] BuildHeartbeat()
    {
        var p = new byte[PacketSize];
        p[0] = MsgHeartbeat;
        return p;
    }

    /// <summary>
    /// Text for one OLED line: 0 = the tool, 1 = its readout. Printable ASCII only (the OLED font), at most
    /// <see cref="DisplayColumns"/> characters, NUL-terminated.
    /// </summary>
    public static byte[] BuildDisplay(int line, string? text)
    {
        if (line is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(line));
        var p = new byte[PacketSize];
        p[0] = MsgDisplay;
        p[1] = (byte)line;
        int n = 0;
        foreach (char c in text ?? "")
        {
            if (n >= DisplayColumns) break;
            p[2 + n++] = c is >= ' ' and < (char)127 ? (byte)c : (byte)'?';
        }
        return p;   // the rest is already 0, which ends the text
    }

    /// <summary>
    /// Asks the pad to change layer, [0x05, layer], as key 5 taps would.
    /// It answers with its own layer report
    /// </summary>
    public static byte[] BuildLayer(PadLayer layer)
    {
        var p = new byte[PacketSize];
        p[0] = MsgLayer;
        p[1] = (byte)layer;
        return p;
    }
    

    /// <summary>
    /// Parses one report whose first byte is the message type. On Windows the leading
    /// report-ID byte must already have been removed.
    /// </summary>
    public static bool TryParse(ReadOnlySpan<byte> report, out DeviceInput input)
    {
        input = default;
        if (report.Length < 4 || report[0] != MsgInput) return false;

        byte kind = report[2];
        if (kind is < 1 or > 4) return false;

        input = new DeviceInput(report[1], (InputKind)kind, Math.Max(1, (int)report[3]));
        return true;
    }
}
