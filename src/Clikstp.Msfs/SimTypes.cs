using System.Runtime.InteropServices;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

// SimConnect ids and data shapes shared by the adapter's parts. Ids for client events are allocated at runtime
// (InputEvents' event map), and watched L-vars use definition/request ids from LVarWatcher.FirstId up.

internal enum Ev { }
internal enum Grp { Pad }
internal enum Def { Radios, BridgeMarker }
internal enum Req { Radios, BridgeMarker }
internal enum InReq { Enumerate = 1 }
internal enum Sys { AircraftLoaded = 1 }
internal enum StateReq { Aircraft = 1 }

// WASM bridge client data areas. Ids are ours; the names must match the module (ClikstpBridge.cpp).
internal enum Cd { Command = 0x4D47, Response = 0x4D48 }
internal enum CdDef { Command = 0x4D47, Response = 0x4D48 }
internal enum CdReq { Response = 0x4D48 }

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
internal struct BridgeCommandData
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 1024)] public string Text;
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi, Pack = 1)]
internal struct BridgeText
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 8192)] public string Text;
}

/// <summary>One double: watched L-vars and the bridge's version marker.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct MarkerData
{
    public double Value;
}

/// <summary>
/// What the adapter's parts share: the SimConnect object (worker thread only), the connection generation, logging,
/// and a way to run work on the worker thread. The adapter implements it.
/// </summary>
internal interface ISimSession
{
    /// <summary>The live SimConnect object, or null. Use only on the worker thread.</summary>
    SimConnect? Sc { get; }
    bool Connected { get; }
    /// <summary>Bumps on every connect and disconnect, so results of an older connection can be dropped.</summary>
    int Generation { get; }
    CancellationToken Stopping { get; }
    void Log(string text);
    /// <summary>Remember what the last packet sent was, so a SimConnect exception's sendID can be explained.</summary>
    void Note(SimConnect sc, string what);
    /// <summary>Run on the worker thread, and only if <paramref name="generation"/> is still current.</summary>
    void Post(int generation, Action job);
    /// <summary>Wake the worker thread (something was queued).</summary>
    void Wake();
}
