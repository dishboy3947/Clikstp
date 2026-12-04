using System.Globalization;
using Clikstp.Core;
using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

/// <summary>
/// The sim values tools show on the pad's second line (radios, transponder, altimeters), read every frame they
/// change and published by key ("com1", "altimeter2"...) only when the text changes. Tools name the key in
/// "readout". Worker thread only.
/// </summary>
internal sealed class Readouts
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    internal struct Data
    {
        public double Com1Active, Com1Standby;
        public double Com2Active, Com2Standby;
        public double Nav1Active, Nav1Standby;
        public double Nav2Active, Nav2Standby;
        public int Xpdr;   // BCO16: the digits arrive as hex nibbles, so 1200 is 0x1200
        public double Alt1InHg, Alt1Mbar;
        public double Alt2InHg, Alt2Mbar;
        public double ApHeading, ApAltitude, ApVerticalSpeed;   // the FD tools' bug, preselect and VS target
        public double Nav1Obs, Nav2Obs;
    }

    // The simvars, in the same order as Data. (Name, unit, type.) In a class of their own: their SimConnect type
    // would otherwise be loaded as soon as anything asks for Names, even with no SimConnect on this computer.
    private static class SimVars
    {
        public static readonly (string Var, string Unit, SIMCONNECT_DATATYPE Type)[] Vars =
        {
            ("COM ACTIVE FREQUENCY:1", "MHz", SIMCONNECT_DATATYPE.FLOAT64), ("COM STANDBY FREQUENCY:1", "MHz", SIMCONNECT_DATATYPE.FLOAT64),
            ("COM ACTIVE FREQUENCY:2", "MHz", SIMCONNECT_DATATYPE.FLOAT64), ("COM STANDBY FREQUENCY:2", "MHz", SIMCONNECT_DATATYPE.FLOAT64),
            ("NAV ACTIVE FREQUENCY:1", "MHz", SIMCONNECT_DATATYPE.FLOAT64), ("NAV STANDBY FREQUENCY:1", "MHz", SIMCONNECT_DATATYPE.FLOAT64),
            ("NAV ACTIVE FREQUENCY:2", "MHz", SIMCONNECT_DATATYPE.FLOAT64), ("NAV STANDBY FREQUENCY:2", "MHz", SIMCONNECT_DATATYPE.FLOAT64),
            ("TRANSPONDER CODE:1", "Bco16", SIMCONNECT_DATATYPE.INT32),
            ("KOHLSMAN SETTING HG:1", "inHg", SIMCONNECT_DATATYPE.FLOAT64), ("KOHLSMAN SETTING MB:1", "millibars", SIMCONNECT_DATATYPE.FLOAT64),
            ("KOHLSMAN SETTING HG:2", "inHg", SIMCONNECT_DATATYPE.FLOAT64), ("KOHLSMAN SETTING MB:2", "millibars", SIMCONNECT_DATATYPE.FLOAT64),
            ("AUTOPILOT HEADING LOCK DIR", "degrees", SIMCONNECT_DATATYPE.FLOAT64), ("AUTOPILOT ALTITUDE LOCK VAR", "feet", SIMCONNECT_DATATYPE.FLOAT64),
            ("AUTOPILOT VERTICAL HOLD VAR", "feet/minute", SIMCONNECT_DATATYPE.FLOAT64),
            ("NAV OBS:1", "degrees", SIMCONNECT_DATATYPE.FLOAT64), ("NAV OBS:2", "degrees", SIMCONNECT_DATATYPE.FLOAT64),
        };
    }

    // Each readout key and how its text is made.
    private static readonly (string Key, Func<Data, string> Text)[] Keys =
    {
        ("com1", d => Pair(d.Com1Active, d.Com1Standby)),
        ("com2", d => Pair(d.Com2Active, d.Com2Standby)),
        ("nav1", d => Pair(d.Nav1Active, d.Nav1Standby)),
        ("nav2", d => Pair(d.Nav2Active, d.Nav2Standby)),
        ("xpdr", d => d.Xpdr.ToString("X4", CultureInfo.InvariantCulture)),
        ("altimeter1", d => Altimeter(d.Alt1InHg, d.Alt1Mbar)),
        ("altimeter2", d => Altimeter(d.Alt2InHg, d.Alt2Mbar)),
        (FdReadouts.Heading, d => FdReadouts.Degrees(d.ApHeading)),
        (FdReadouts.Altitude, d => FdReadouts.Feet(d.ApAltitude)),
        (FdReadouts.VerticalSpeed, d => FdReadouts.Fpm(d.ApVerticalSpeed)),
        (FdReadouts.Course1, d => FdReadouts.Degrees(d.Nav1Obs)),
        (FdReadouts.Course2, d => FdReadouts.Degrees(d.Nav2Obs)),
    };

    private readonly Dictionary<string, string> _last = new();

    /// <summary>The readout names a tool can show ("com1", "altimeter2"...), in the order they're defined.</summary>
    public static IReadOnlyList<string> Names => Keys.Select(k => k.Key).ToList();

    public event Action<string, string>? Changed;

    /// <summary>A new connection: ask for the values again, and publish everything afresh.</summary>
    public void Define(SimConnect sc)
    {
        _last.Clear();
        foreach (var (v, unit, type) in SimVars.Vars)
            sc.AddToDataDefinition(Def.Radios, v, unit, type, 0, SimConnect.SIMCONNECT_UNUSED);
        sc.RegisterDataDefineStruct<Data>(Def.Radios);
        sc.RequestDataOnSimObject(Req.Radios, Def.Radios, SimConnect.SIMCONNECT_OBJECT_ID_USER,
            SIMCONNECT_PERIOD.SIM_FRAME, SIMCONNECT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0);
    }

    /// <summary>Handles the readouts' data; false when the data is someone else's.</summary>
    public bool OnData(SIMCONNECT_RECV_SIMOBJECT_DATA data)
    {
        if ((Req)data.dwRequestID != Req.Radios || data.dwData is not { Length: > 0 } || data.dwData[0] is not Data d) return false;
        foreach (var (key, text) in Keys) Publish(key, text(d));
        return true;
    }

    // "29.92 inHg 1013 mbar": 20 characters, fits the pad's 21-column line.
    internal static string Altimeter(double inHg, double mbar) =>
        string.Create(CultureInfo.InvariantCulture, $"{inHg:F2} inHg {mbar:F0} mbar");

    internal static string Pair(double active, double standby) =>
        string.Create(CultureInfo.InvariantCulture, $"{active:F3} / {standby:F3}");

    private void Publish(string key, string text)
    {
        if (_last.TryGetValue(key, out var old) && old == text) return;
        _last[key] = text;
        Changed?.Invoke(key, text);
    }
}
