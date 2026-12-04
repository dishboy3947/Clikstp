using System.Collections.Concurrent;
using Clikstp.Core;
using Clikstp.Core.Bridge;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

/// <summary>
/// The app's side of the WASM bridge: the two client data areas, sending commands (batched, and paced so two never
/// leave in the same frame), receiving replies, finding out whether the module is there, and running the bridge
/// actions (lvar:, lvar-step:, hvar:, bvar:, calc:). The protocol itself is <see cref="BridgeClient"/>.
/// </summary>
internal sealed class BridgeTransport
{
    private const string CommandArea = "Clikstp.Bridge.Command";
    private const string ResponseArea = "Clikstp.Bridge.Response";

    // The command area holds one message, so two writes in the same sim frame can lose the first. Leave at least
    // this long between writes; with batching, a burst of encoder clicks is usually one write anyway.
    private static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(20);

    private readonly ISimSession _session;
    private readonly ConcurrentQueue<string> _out = new();
    private volatile string? _version;
    private bool _missingLogged;            // worker thread only
    private DateTime _lastWrite;            // worker thread only

    public BridgeTransport(ISimSession session)
    {
        _session = session;
        Client = new BridgeClient(line =>
        {
            _out.Enqueue(line);
            _session.Wake();
        });
    }

    /// <summary>The protocol client. Usable only while <see cref="Version"/> isn't null.</summary>
    public BridgeClient Client { get; }

    /// <summary>The module's ping reply ("clikstp-bridge 6"), or null when it isn't installed or not answering.</summary>
    public string? Version => _version;

    /// <summary>The module's version number, or 0.</summary>
    public int VersionNumber => BridgeClient.VersionNumber(_version);

    /// <summary>True while commands are waiting for their turn (the worker should check back soon).</summary>
    public bool HasPending => !_out.IsEmpty;

    public event Action? Changed;

    // --- Connection lifecycle (worker thread) -------------------------------------------------------

    public void OnConnecting() => _missingLogged = false;

    /// <summary>
    /// Map and subscribe to the areas. If the module isn't installed they don't exist, and the request draws one
    /// SimConnect exception; that's expected, and the ping that follows decides whether the bridge is used.
    /// </summary>
    public void SetUp(SimConnect sc)
    {
        sc.OnRecvClientData += OnData;
        sc.MapClientDataNameToID(CommandArea, Cd.Command);
        sc.MapClientDataNameToID(ResponseArea, Cd.Response);
        sc.AddToClientDataDefinition(CdDef.Command, 0, 1024, 0, 0);
        sc.AddToClientDataDefinition(CdDef.Response, 0, 8192, 0, 0);
        sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, BridgeCommandData>(CdDef.Command);
        sc.RegisterStruct<SIMCONNECT_RECV_CLIENT_DATA, BridgeText>(CdDef.Response);
        sc.RequestClientData(Cd.Response, CdReq.Response, CdDef.Response,
            SIMCONNECT_CLIENT_DATA_PERIOD.ON_SET, SIMCONNECT_CLIENT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
        _session.Note(sc, "subscribe to the WASM bridge's replies (an exception here just means the bridge isn't installed)");
    }

    /// <summary>Disconnected or shutting down: fail everything in flight and drop what wasn't sent.</summary>
    public void Reset(string reason)
    {
        bool had = _version is not null;
        _version = null;
        Client.Reset(reason);
        while (_out.TryDequeue(out _)) { }
        if (had) Changed?.Invoke();
    }

    /// <summary>Send the next waiting command, if its turn has come. Worker thread.</summary>
    public void Pump(SimConnect sc)
    {
        if (!_session.Connected || DateTime.UtcNow - _lastWrite < MinGap || !_out.TryDequeue(out var line)) return;
        try
        {
            sc.SetClientData(Cd.Command, CdDef.Command, SIMCONNECT_CLIENT_DATA_SET_FLAG.DEFAULT, 0, new BridgeCommandData { Text = line });
            _lastWrite = DateTime.UtcNow;
            _session.Note(sc, $"bridge: {line}");
        }
        catch (Exception ex) { _session.Log($"Bridge send failed: {ex.Message}"); }
    }

    private void OnData(SimConnect sender, SIMCONNECT_RECV_CLIENT_DATA data)
    {
        if (data.dwRequestID != (uint)CdReq.Response || data.dwData is not { Length: > 0 }) return;
        if (data.dwData[0] is BridgeText text) Client.OnMessage(text.Text ?? "");
    }

    // --- Finding the module -------------------------------------------------------------------------

    /// <summary>Ping; returns true when the module answered. Logs either way and raises <see cref="Changed"/>.</summary>
    public async Task<bool> DetectAsync(int generation)
    {
        var version = await Client.PingAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
        _session.Post(generation, () =>
        {
            _version = version;
            if (version is null)
            {
                _session.Log("WASM bridge not answering: lvar:, lvar-step:, hvar:, bvar: and calc: actions are off. Checking whether the module is running...");
                RequestMarker();
            }
            else _session.Log($"WASM bridge found ({version}).");
            Changed?.Invoke();
        });
        return version is not null;
    }

    // The module sets L:CLIKSTP_BRIDGE_VERSION when it starts. Plain SimConnect can read L-vars, so this works even
    // when the bridge's own channel doesn't.
    private void RequestMarker()
    {
        if (_session.Sc is not { } sc) return;
        try
        {
            sc.AddToDataDefinition(Def.BridgeMarker, "L:CLIKSTP_BRIDGE_VERSION", "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<MarkerData>(Def.BridgeMarker);
            sc.RequestDataOnSimObject(Req.BridgeMarker, Def.BridgeMarker, SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.ONCE, SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT, 0, 0, 0);
            _session.Note(sc, "read L:CLIKSTP_BRIDGE_VERSION");
        }
        catch (Exception ex) { _session.Log($"Could not check the bridge marker: {ex.Message}"); }
    }

    /// <summary>Handles the marker reading; false when the data is someone else's.</summary>
    public bool OnMarkerData(SIMCONNECT_RECV_SIMOBJECT_DATA data)
    {
        if ((Req)data.dwRequestID != Req.BridgeMarker) return false;
        if (data.dwData is not { Length: > 0 } || data.dwData[0] is not MarkerData m) return true;

        string verdict = m.Value switch
        {
            >= 1 => $"the module IS running (version {m.Value:0}) but isn't answering on its message channel. Send this log and the dev console.",
            -1 => "the module started but couldn't open SimConnect. Check the dev console for its error.",
            _ => "the module isn't running. Check Community\\clikstp-bridge has modules\\ClikstpBridge.wasm and layout.json lists it, " +
                 "and look in the dev console (all channels) for WASM or ClikstpBridge errors. An older megalodon-bridge package " +
                 "in Community is no longer used (the bridge was renamed in version 5): delete it.",
        };
        _session.Log($"WASM bridge check: {verdict}");
        return true;
    }

    // --- Actions --------------------------------------------------------------------------------------

    /// <summary>
    /// Run a burst of bridge actions as few commands as possible (<see cref="BridgeBatcher"/>). Fire-and-forget:
    /// errors go to the sim's dev console. Worker thread.
    /// </summary>
    public void Run(IReadOnlyList<ActionSpec> actions)
    {
        if (actions.Count == 0) return;
        if (_version is null)
        {
            if (!_missingLogged) _session.Log($"{actions[0]} needs the WASM bridge, which isn't installed or isn't answering.");
            _missingLogged = true;
            return;
        }
        foreach (var command in BridgeBatcher.Batch(actions)) Client.Fire(command.Verb, command.Args);
    }
}
