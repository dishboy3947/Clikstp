using System.Collections.Concurrent;
using Clikstp.Core;
using Clikstp.Core.Bridge;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

/// <summary>
/// MSFS 2024 through SimConnect: the app's <see cref="ISimAdapter"/>. One worker thread owns the SimConnect object:
/// it connects (and reconnects when the sim restarts), pumps messages, and runs queued work; everything else just
/// enqueues. The work itself is split into parts that share this session:
/// <list type="bullet">
/// <item><see cref="InputEvents"/>: the aircraft's input events, input-event writes and steps, client events.</item>
/// <item><see cref="Readouts"/>: radios, transponder and altimeters for the pad's screen.</item>
/// <item><see cref="LVarWatcher"/>: L-vars that tools and the avionics catalog depend on.</item>
/// <item><see cref="BridgeTransport"/>: the WASM bridge (L-vars, H- and B: events, calculator code).</item>
/// </list>
/// This class keeps the connection, the aircraft, and the routing between them.
/// </summary>
public sealed class MsfsAdapter : ISimAdapter, ISimSession, IDisposable
{
    private readonly EventWaitHandle _signal = new AutoResetEvent(false);   // SimConnect has a message
    private readonly EventWaitHandle _wake = new AutoResetEvent(false);     // something was queued
    private readonly ConcurrentQueue<ActionSpec> _actions = new();
    private readonly ConcurrentQueue<Action> _work = new();                // jobs for the worker thread
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<uint, string> _sent = new();                // worker thread only: sendID -> what it was

    private readonly InputEvents _inputs;
    private readonly Readouts _readouts = new();
    private readonly BridgeTransport _bridge;
    private readonly LVarWatcher _lvars;
    private readonly HashSet<string> _lvarNames = new(StringComparer.OrdinalIgnoreCase);   // guarded by itself

    private Thread? _thread;
    private SimConnect? _sc;                    // worker thread only
    private volatile bool _connected;
    private int _generation;
    private DateTime? _reenumerateAt;           // worker thread only

    public MsfsAdapter()
    {
        _inputs = new InputEvents(this);
        _bridge = new BridgeTransport(this);
        _lvars = new LVarWatcher(this, _bridge);

        _inputs.Changed += () => InputEventsChanged?.Invoke();
        _inputs.ValueChanged += (n, v) => InputValueChanged?.Invoke(n, v);
        _inputs.Settled += OnInputsSettled;
        _readouts.Changed += (k, t) => ReadoutChanged?.Invoke(k, t);
        _lvars.Changed += (n, v) => LVarChanged?.Invoke(n, v);
        _bridge.Changed += () => BridgeChanged?.Invoke();
    }

    // --- ISimAdapter ---------------------------------------------------------------------------------

    public bool IsConnected => _connected;

    public event Action? ConnectionChanged;
    public event Action? InputEventsChanged;
    public event Action<string, string>? ReadoutChanged;
    public event Action<string, double>? LVarChanged;

    /// <summary>
    /// True when the aircraft has this input event. "L:NAME" asks about an L-var instead (needs the bridge, which
    /// lists them a couple of seconds after the aircraft loads).
    /// </summary>
    public bool HasInputEvent(string name)
    {
        if (name.Length > 2 && (name[0] is 'L' or 'l') && name[1] == ':')
            lock (_lvarNames) return _lvarNames.Contains(name[2..]);
        return _inputs.Has(name);
    }

    public bool HasInputEventMatching(string pattern) => _inputs.HasMatching(pattern);

    public void Execute(ActionSpec action)
    {
        if (action.Kind is ActionKind.PageNext) return;
        _actions.Enqueue(action);
        _wake.Set();
    }

    public void WatchLVar(string name) => _lvars.Watch(name);

    public double? LVarValue(string name) => _lvars.Value(name);

    // --- More for the app and Recon ------------------------------------------------------------------

    /// <summary>
    /// The loaded aircraft's file path as the sim reports it (its aircraft.cfg), e.g.
    /// ...\SimObjects\Airplanes\Asobo_C172SP_AS1000\aircraft.cfg. Profiles will be chosen by this.
    /// </summary>
    public string? AircraftPath { get; private set; }

    /// <summary>Raised with the new path when a different aircraft is loaded (or found at connect).</summary>
    public event Action<string>? AircraftChanged;

    /// <summary>Where inputevents.txt (the loaded aircraft's input events) is written.</summary>
    public string DumpDirectory { get; set; } = AppContext.BaseDirectory;

    /// <summary>Whether to look for MSFS, asked before each attempt (settings.json's msfs.enabled). Unset: always.
    /// Turning it off while connected keeps the connection until the sim closes.</summary>
    public Func<bool>? Enabled { get; init; }

    public event Action<string>? LogMessage;

    /// <summary>Raised with (name, value) when an input event's value changes. Raised on the SimConnect thread.</summary>
    public event Action<string, double>? InputValueChanged;

    /// <summary>Raised when the WASM bridge is found or lost.</summary>
    public event Action? BridgeChanged;

    /// <summary>The bridge module's ping reply ("clikstp-bridge 6"), or null when it isn't installed or not connected.</summary>
    public string? BridgeVersion => _bridge.Version;

    /// <summary>The bridge client, for tools that ask it questions (Recon). Null until the bridge answered a ping.</summary>
    public BridgeClient? Bridge => _bridge.Version is null ? null : _bridge.Client;

    /// <summary>The loaded aircraft's input events with their type and last reported value.</summary>
    public IReadOnlyList<InputEventInfo> SnapshotInputEvents() => _inputs.Snapshot();

    /// <summary>The readouts a tool can name in "readout" ("com1", "xpdr", "altimeter1"...).</summary>
    public static IReadOnlyList<string> ReadoutNames => Readouts.Names;

    /// <summary>The loaded aircraft's L-var names, as the bridge last listed them (empty without the bridge).</summary>
    public IReadOnlyCollection<string> LVarNames
    {
        get { lock (_lvarNames) return _lvarNames.ToList(); }
    }

    public void Start()
    {
        if (_thread is not null) return;
        _thread = new Thread(Loop) { IsBackground = true, Name = "ClikstpSimConnect" };
        _thread.Start();
    }

    public void Dispose()
    {
        _bridge.Reset("Shutting down");
        _cts.Cancel();
        _wake.Set();
        _thread?.Join(2000);
    }

    // --- ISimSession (for the parts) --------------------------------------------------------------

    SimConnect? ISimSession.Sc => _sc;
    bool ISimSession.Connected => _connected;
    int ISimSession.Generation => Volatile.Read(ref _generation);
    CancellationToken ISimSession.Stopping => _cts.Token;
    void ISimSession.Log(string text) => Log(text);
    void ISimSession.Note(SimConnect sc, string what) => Note(sc, what);
    void ISimSession.Post(int generation, Action job) => Post(generation, job);
    void ISimSession.Wake() => _wake.Set();

    // --- Worker thread ------------------------------------------------------------------------------

    private void Loop()
    {
        var handles = new WaitHandle[] { _signal, _wake };

        while (!_cts.IsCancellationRequested)
        {
            if (_sc is null && (Enabled?.Invoke() == false || !TryConnect()))
            {
                _cts.Token.WaitHandle.WaitOne(1000);
                continue;
            }

            try
            {
                // Check back sooner while bridge commands wait for their turn.
                int which = WaitHandle.WaitAny(handles, _bridge.HasPending ? 5 : 25);
                if (which == 0) _sc?.ReceiveMessage();
                RunQueued();
                _inputs.Tick();
                CheckReenumerate();
            }
            catch (Exception ex)
            {
                Log($"SimConnect error: {ex.Message}");
                Disconnect();
            }
        }

        Disconnect();
    }

    private bool TryConnect()
    {
        try
        {
            var sc = new SimConnect("CLIKSTP", IntPtr.Zero, 0, _signal, 0);
            _sc = sc;
            int generation = Interlocked.Increment(ref _generation);
            _inputs.OnConnecting();
            _bridge.OnConnecting();

            sc.OnRecvOpen += (sender, d) =>
            {
                _connected = true;
                Log($"Connected to {d.szApplicationName}");
                ConnectionChanged?.Invoke();
                _inputs.RequestList();
                sc.RequestSystemState(StateReq.Aircraft, "AircraftLoaded");   // the aircraft already loaded, if any
                _bridge.SetUp(sc);
                _ = FindBridgeAsync(generation);
                _lvars.RequestAll(sc);
            };
            sc.OnRecvQuit += (_, _) => { Log("Sim closed."); Disconnect(); };
            sc.OnRecvException += (_, e) =>
            {
                _sent.TryGetValue(e.dwSendID, out var what);
                Log($"SimConnect exception: {(SIMCONNECT_EXCEPTION)e.dwException} (sendID {e.dwSendID}) while doing: {what ?? "setup call"}");
            };
            _inputs.Attach(sc);
            sc.OnRecvSimobjectData += OnSimObjectData;
            sc.OnRecvEventFilename += (_, data) => OnAircraftLoaded(data.szFileName);
            sc.OnRecvSystemState += (_, data) => { if (data.dwRequestID == (uint)StateReq.Aircraft) SetAircraft(data.szString); };

            sc.SubscribeToSystemEvent(Sys.AircraftLoaded, "AircraftLoaded");
            _readouts.Define(sc);
            return true;
        }
        catch (Exception)
        {
            _sc = null;   // sim not running yet; the loop retries
            return false;
        }
    }

    private void Disconnect()
    {
        bool wasConnected = _connected;
        _connected = false;

        try { _sc?.Dispose(); } catch { }
        _sc = null;

        Interlocked.Increment(ref _generation);
        _inputs.Clear();
        lock (_lvarNames) _lvarNames.Clear();
        _lvars.Clear();
        _bridge.Reset("Disconnected from the sim");
        AircraftPath = null;

        if (wasConnected)
        {
            ConnectionChanged?.Invoke();
            InputEventsChanged?.Invoke();
        }
    }

    // One data callback for all requests on the user aircraft: each part takes its own.
    private void OnSimObjectData(SimConnect sender, SIMCONNECT_RECV_SIMOBJECT_DATA data)
    {
        if (_lvars.OnData(data)) return;
        if (_bridge.OnMarkerData(data)) return;
        _readouts.OnData(data);
    }

    // Jobs first (they may set up what actions need), then bridge commands, then actions. Adjacent bridge actions
    // go to the bridge together, so a burst of encoder clicks becomes as few bridge commands as possible.
    private void RunQueued()
    {
        while (_work.TryDequeue(out var job))
        {
            try { job(); }
            catch (Exception ex) { Log($"Internal error: {ex.Message}"); }
        }

        var bridgeRun = new List<ActionSpec>();
        while (_actions.TryDequeue(out var action))
        {
            if (_sc is not { } sc || !_connected) continue;   // drop actions while disconnected
            if (action.NeedsBridge) { bridgeRun.Add(action); continue; }

            FlushBridge(bridgeRun);
            try
            {
                switch (action.Kind)
                {
                    case ActionKind.ClientEvent: _inputs.FireClientEvent(sc, action); break;
                    case ActionKind.InputEvent: _inputs.Write(sc, action); break;
                    case ActionKind.InputStep: _inputs.Step(sc, action); break;
                }
            }
            catch (Exception ex) { Log($"{action} failed: {ex.Message}"); }
        }
        FlushBridge(bridgeRun);

        if (_sc is { } bsc) _bridge.Pump(bsc);
    }

    private void FlushBridge(List<ActionSpec> run)
    {
        if (run.Count == 0) return;
        try { _bridge.Run(run); }
        catch (Exception ex) { Log($"Bridge actions failed: {ex.Message}"); }
        run.Clear();
    }

    // --- Bridge and L-var list -------------------------------------------------------------------

    private async Task FindBridgeAsync(int generation)
    {
        if (!await _bridge.DetectAsync(generation).ConfigureAwait(false)) return;
        await RefreshLVarNamesAsync(generation).ConfigureAwait(false);
        _ = _lvars.PollAsync(generation);
    }

    private async Task RefreshLVarNamesAsync(int generation)
    {
        try
        {
            var list = await _bridge.Client.ListLVarsAsync().ConfigureAwait(false);
            Post(generation, () =>
            {
                lock (_lvarNames)
                {
                    _lvarNames.Clear();
                    foreach (var v in list) _lvarNames.Add(v.Name);
                }
                Log($"WASM bridge: {list.Count} L-vars.");
                InputEventsChanged?.Invoke();   // tools that require L-vars may appear now
            });
        }
        catch (Exception ex)
        {
            Post(generation, () => Log($"Could not list L-vars: {ex.Message}"));
        }
    }

    // --- Aircraft ------------------------------------------------------------------------------------

    // Avionics events appear a little after the aircraft finishes loading, so look again shortly.
    private void OnAircraftLoaded(string path)
    {
        SetAircraft(path);
        _reenumerateAt = DateTime.UtcNow.AddSeconds(4);
    }

    private void SetAircraft(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path == AircraftPath) return;
        AircraftPath = path;
        Log($"Aircraft loaded: {path}");
        AircraftChanged?.Invoke(path);
        InputEventsChanged?.Invoke();   // tools limited to some aircraft ("aircraft") re-check
    }

    private void CheckReenumerate()
    {
        if (_reenumerateAt is { } at && DateTime.UtcNow >= at)
        {
            _reenumerateAt = null;
            _inputs.RequestList();
        }
    }

    // The input events have settled: write inputevents.txt, and list the L-vars again (they settle with the aircraft).
    private void OnInputsSettled()
    {
        _inputs.Dump(DumpDirectory, AircraftPath);
        if (_bridge.Version is not null) _ = RefreshLVarNamesAsync(Volatile.Read(ref _generation));
    }

    // --- Plumbing -----------------------------------------------------------------------------------

    // Run on the worker thread, and only if the connection that asked is still the current one.
    private void Post(int generation, Action job)
    {
        _work.Enqueue(() => { if (generation == Volatile.Read(ref _generation)) job(); });
        _wake.Set();
    }

    // Remember what the most recent packet was, so an exception's sendID can be traced back to it.
    private void Note(SimConnect sc, string what)
    {
        var id = sc.GetLastSentPacketID();
        _sent[id] = what;
        if (_sent.Count > 500) _sent.Clear();
    }

    private void Log(string text) => LogMessage?.Invoke(text);
}

/// <summary>One input event of the loaded aircraft, as SimConnect describes it.</summary>
public sealed record InputEventInfo(string Name, string Type, double? Value);
