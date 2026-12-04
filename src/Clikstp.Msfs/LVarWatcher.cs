using System.Collections.Concurrent;
using Clikstp.Core;
using Clikstp.Core.Bridge;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

/// <summary>
/// L-vars that tools and the avionics catalog depend on (a unit's on/off flags, aircraft options). Each is read two
/// ways: a plain SimConnect data request (no bridge needed), and, when the bridge is there, a once-a-second poll
/// through it, which proved more reliable on the bench. <see cref="LVarReadings"/> decides which reading counts.
/// </summary>
internal sealed class LVarWatcher
{
    /// <summary>Data definition and request ids for watched L-vars start here: FirstId, FirstId + 1, ...</summary>
    public const int FirstId = 100;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    private readonly ISimSession _session;
    private readonly BridgeTransport _bridge;
    private readonly ConcurrentDictionary<string, int> _ids = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<int, string> _names = new();
    private readonly ConcurrentDictionary<string, double> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly LVarReadings _readings = new();   // worker thread only
    private int _nextId = FirstId - 1;

    public LVarWatcher(ISimSession session, BridgeTransport bridge)
    {
        _session = session;
        _bridge = bridge;
    }

    /// <summary>Raised with (name, value) when a watched L-var's value changes. On the worker thread.</summary>
    public event Action<string, double>? Changed;

    /// <summary>Start reporting an L-var. Safe to call again, from any thread.</summary>
    public void Watch(string name)
    {
        name = Bare(name);
        if (name.Length == 0) return;
        int id = _ids.GetOrAdd(name, _ => Interlocked.Increment(ref _nextId));
        if (!_names.TryAdd(id, name)) return;   // already watched
        _session.Post(_session.Generation, () => { if (_session.Sc is { } sc && _session.Connected) Request(sc, name, id); });
    }

    /// <summary>The latest value, or null before the first reading.</summary>
    public double? Value(string name) => _values.TryGetValue(Bare(name), out var v) ? v : null;

    // --- SimConnect -------------------------------------------------------------------------------

    /// <summary>A new connection starts with no data definitions, so ask again for everything being watched.</summary>
    public void RequestAll(SimConnect sc)
    {
        foreach (var (id, name) in _names) Request(sc, name, id);
    }

    // Each L-var gets its own one-double definition, reported every frame it changes.
    private void Request(SimConnect sc, string name, int id)
    {
        try
        {
            sc.AddToDataDefinition((Def)id, "L:" + name, "number", SIMCONNECT_DATATYPE.FLOAT64, 0, SimConnect.SIMCONNECT_UNUSED);
            sc.RegisterDataDefineStruct<MarkerData>((Def)id);
            sc.RequestDataOnSimObject((Req)id, (Def)id, SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_PERIOD.SIM_FRAME, SIMCONNECT_DATA_REQUEST_FLAG.CHANGED, 0, 0, 0);
            _session.Note(sc, $"watch L:{name}");
        }
        catch (Exception ex) { _session.Log($"Could not watch L:{name}: {ex.Message}"); }
    }

    /// <summary>Handles a watched L-var's data; false when the data is someone else's. Worker thread.</summary>
    public bool OnData(SIMCONNECT_RECV_SIMOBJECT_DATA data)
    {
        if (!_names.TryGetValue((int)data.dwRequestID, out var name)) return false;
        if (data.dwData is { Length: > 0 } && data.dwData[0] is MarkerData m && _readings.FromSimConnect(name, m.Value) is { } v)
            Set(name, v);
        return true;
    }

    public void Clear()
    {
        _values.Clear();
        _readings.Clear();
    }

    // --- Bridge poll ------------------------------------------------------------------------------

    /// <summary>Re-read every watched L-var through the bridge once a second, for as long as this connection lasts.</summary>
    public async Task PollAsync(int generation)
    {
        while (!_session.Stopping.IsCancellationRequested && generation == _session.Generation && _bridge.Version is not null)
        {
            var names = _names.Values.ToList();
            try
            {
                if (_bridge.VersionNumber >= 6)
                {
                    // One round trip per ~900 characters of names.
                    foreach (var group in BridgeClient.ChunkNames(names))
                    {
                        var values = await _bridge.Client.GetManyAsync(group, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                        foreach (var (name, value) in values)
                            if (value is { } v) PostReading(generation, name, v);
                    }
                }
                else
                {
                    foreach (var name in names)
                    {
                        double v;
                        try { v = await _bridge.Client.GetLVarAsync(name, TimeSpan.FromSeconds(1)).ConfigureAwait(false); }
                        catch (BridgeException) { continue; }   // the aircraft has no such L-var (yet)
                        PostReading(generation, name, v);
                    }
                }
            }
            catch (Exception) { /* busy or gone: try again next round */ }

            try { await Task.Delay(PollInterval, _session.Stopping).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private void PostReading(int generation, string name, double value) =>
        _session.Post(generation, () =>
        {
            double v = _readings.FromBridge(name, value, out var note);
            if (note is not null) _session.Log(note);
            Set(name, v);
        });

    private void Set(string name, double value)
    {
        bool changed = !_values.TryGetValue(name, out var old) || old != value;
        _values[name] = value;
        if (changed) Changed?.Invoke(name, value);
    }

    private static string Bare(string name)
    {
        name = (name ?? "").Trim();
        return name.Length > 2 && (name[0] is 'L' or 'l') && name[1] == ':' ? name[2..] : name;
    }
}
