using Clikstp.Audio;
using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using Clikstp.Device;
using Clikstp.Msfs;
using Clikstp.XPlane;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>
/// The heart of the app: owns the pad, the sim connection, the controller and the feedback outputs, and applies
/// configuration changes live: a tools.json edit reloads the tools, a settings.json edit rebuilds the audio and,
/// if the device ids changed, reopens the pad. Nothing here needs a restart.
/// <para>It can be stopped and started again while the app keeps running (the tray's Stop / Start, or the web API):
/// stopping lets go of the pad and the sim; the config, the web page and the tray carry on, so the page can say so
/// and start it again.</para>
/// </summary>
public sealed class ControllerService : IHostedService, IDisposable
{
    private readonly ConfigStore _store;
    private readonly AppOptions _options;
    private readonly ILogger _log;
    private readonly FeedbackHub _hub = new();
    private readonly LogFeedback _logFeedback;
    private readonly PadDisplayFeedback _padDisplay;
    private readonly RelayFeedback _relay = new();
    private readonly object _gate = new();

    private MsfsAdapter? _sim;
    private XPlaneAdapter? _xp;
    private SimSwitch? _sims;
    private ToolController? _controller;
    private volatile PadLayer _padLayer = PadLayer.Normal;   // the pad's layer, as it last said (outlives a Stop / Start)
    private KeyRouter? _keys;
    private RawHidDevice? _pad;
    private (int? Vid, int? Pid) _padIds;
    private AudioFeedback? _audio;
    private bool _running;
    private Timer? _simConnectRetry;          // while MSFS is on but SimConnect isn't found: look again now and then
    private bool _simConnectReported;         // the "install the SDK" message is logged once

    public ControllerService(ConfigStore store, AppOptions options, ILoggerFactory loggers)
    {
        _store = store;
        _options = options;
        _log = loggers.CreateLogger("CLIKSTP");
        _logFeedback = new LogFeedback(_log);
        _padDisplay = new PadDisplayFeedback(packet => _pad?.Send(packet) ?? false);
    }

    /// <summary>The controller, once started. The keyboard mode and the web API drive it directly.</summary>
    public ToolController? Controller => _controller;

    // --- For the web API ------------------------------------------------------------------------

    public ConfigStore Store => _store;
    public MsfsAdapter? Sim => _sim;
    public XPlaneAdapter? XPlane => _xp;

    /// <summary>True while X-Plane, not MSFS, is the connected sim.</summary>
    public bool OnXPlane => _sims?.Active is XPlaneAdapter { IsConnected: true };

    /// <summary>The sim the controller talks to right now (MSFS or X-Plane), for running a single action.</summary>
    public ISimAdapter? ActiveSim => _sims?.Active;
    public KeyRouter? Keys => _keys;
    public bool PadConnected => _pad?.IsConnected ?? false;

    /// <summary>Raised (on any thread) when the sim, the aircraft, the pad, the units or the config changed.</summary>
    public event Action? StateChanged;

    /// <summary>Raised when a tool is selected (with its readout), as the pad's screen hears it.</summary>
    public event Action<Tool, string?>? ToolSelected;

    /// <summary>Raised when the selected tool's readout changes.</summary>
    public event Action<Tool, string>? ReadoutChanged;

    /// <summary>True while it's connected to (or looking for) the pad and the sim; false after <see cref="Stop"/>.</summary>
    public bool Running
    {
        get { lock (_gate) return _running; }
    }

    /// <summary>
    /// Let go of the pad and the sim (the app keeps running: config, web page, tray). The pad's screen falls back to
    /// its own display within a few seconds. False when it was already stopped.
    /// </summary>
    public bool Stop()
    {
        lock (_gate)
        {
            if (!_running) return false;
            Halt();
        }
        _hub.Message("Stopped: the pad and the sim connection are let go. Start again from the tray or the CLIKSTP page.");
        RaiseState();
        return true;
    }

    /// <summary>Connect to the pad and the sim again, with the config as it is now. False when it was already running.</summary>
    public bool Start()
    {
        Action start;
        lock (_gate)
        {
            if (_running) return false;
            RebuildAudio(_store.Settings, _store.Tools);   // tools.json may have changed while stopped
            start = Run();
        }
        start();
        _hub.Message($"Started: awaiting sim connection ({SimNames}) and the pad.");
        RaiseState();
        return true;
    }

    /// <summary>A pad key press or release, routed like the pad's own (the web API's virtual keys).</summary>
    public void HandleKey(int key, bool pressed) => _keys?.Handle(key, pressed);

    private void RaiseState()
    {
        try { StateChanged?.Invoke(); } catch { /* a listener's problem must not reach the sim thread */ }
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _store.Load();
        _relay.ToolSelected += (t, r) => ToolSelected?.Invoke(t, r);
        _relay.ReadoutChanged += (t, r) => ReadoutChanged?.Invoke(t, r);
        _relay.Idle += _ => RaiseState();

        Action start;
        lock (_gate)
        {
            RebuildAudio(_store.Settings, _store.Tools);
            start = Run();
        }

        _store.ToolsChanged += OnToolsChanged;
        _store.SettingsChanged += OnSettingsChanged;
        _store.CatalogChanged += OnCatalogChanged;
        _store.StartWatching();

        start();
        if (OperatingSystem.IsWindows()) _ = Task.Run(RefreshMsfsAddons);
        _log.LogInformation("Awaiting sim connection ({Sims}) and the pad. Edit the files in {Folder} and saved changes apply live.", SimNames, _store.Paths.Root);
        return Task.CompletedTask;
    }

    /// <summary>
    /// After an update: the MSFS add-ons shipped with this version replace older copies that setup installed (never
    /// while the sim runs; then at the next start).
    /// </summary>
    private void RefreshMsfsAddons()
    {
        try
        {
            var result = MsfsSetup.Refresh(SetupCommand.Context(_store.Paths));
            if (result.Lines.Count == 0) return;
            SetupCommand.Log(_store.Paths, "MSFS add-on update at start", result);
            foreach (string line in result.Lines) _log.LogInformation("MSFS add-ons: {Line}", line);
        }
        catch (Exception e)
        {
            _log.LogWarning("MSFS add-ons: the update check failed: {Message}", e.Message);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _store.ToolsChanged -= OnToolsChanged;
        _store.SettingsChanged -= OnSettingsChanged;
        _store.CatalogChanged -= OnCatalogChanged;
        _log.LogInformation("Shutting down.");
        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _padDisplay.Dispose();
            _simConnectRetry?.Dispose(); _simConnectRetry = null;
            Halt();
            _audio?.Dispose(); _audio = null;
        }
    }

    /// <summary>
    /// True when this build talks to MSFS (Windows, with the SDK's SimConnect). A macOS or Linux build has a stand-in
    /// SimConnect and never starts its MSFS connection: it drives X-Plane only.
    /// </summary>
    public static bool MsfsSupported =>
#if CLIKSTP_MSFS
        OperatingSystem.IsWindows();
#else
        false;
#endif

    /// <summary>
    /// MSFS is on, but SimConnect (shipped next to the app, from the MSFS 2024 SDK) wasn't found, so the app can't talk
    /// to it. The page says how to fix it; the app keeps looking and connects once it's there.
    /// </summary>
    public bool SimConnectMissing => MsfsSupported && _store.Settings.Msfs.Enabled && !SimConnectLibrary.Loaded;

    /// <summary>The sims it looks for, "msfs" and / or "xplane" ("Sims you fly" on the page, less MSFS in a build without it).</summary>
    public IReadOnlyList<string> SimsOn
    {
        get
        {
            var s = _store.Settings;
            var on = new List<string>();
            if (MsfsSupported && s.Msfs.Enabled) on.Add("msfs");
            if (s.XPlane.Enabled) on.Add("xplane");
            return on;
        }
    }

    /// <summary>The sims it looks for: "MSFS 2024 or X-Plane 12".</summary>
    public string SimNames => string.Join(" or ", SimsOn.Select(s => s == "msfs" ? "MSFS 2024" : "X-Plane 12")) is { Length: > 0 } names
        ? names : "no sim (msfs and xplane are both off in settings.json)";

    // The running part: fresh sim connections, controller, key router and pad. Call with the lock held; call the
    // returned action (which starts the sims) outside it.
    private Action Run()
    {
        // MSFS only once SimConnect is loaded: nothing that uses it may even be created before
        // (see SimConnectLibrary). Until then X-Plane runs alone, and a timer keeps looking.
        var sim = MsfsSupported && FindSimConnect() ? NewMsfs() : null;
        _sim = sim;
        if (sim is null && MsfsSupported) _simConnectRetry ??= new Timer(_ => RetrySimConnect(), null, SimConnectRetry, SimConnectRetry);

        // X-Plane is looked for alongside MSFS (the setting is read on every attempt, so turning it off applies live).
        var xp = new XPlaneAdapter(() => _store.Settings.XPlane is { Enabled: true } x ? x.Port : null);
        xp.LogMessage += m => _hub.Message($"[xplane] {m}");
        xp.ConnectionChanged += RaiseState;
        xp.InputEventsChanged += RaiseState;
        xp.InputEventsChanged += () => ReportXPlaneGaps(xp);
        xp.AircraftChanged += _ => RaiseState();
        _xp = xp;

        var sims = sim is null ? new SimSwitch(xp) : new SimSwitch(sim, xp);
        _sims = sims;
        sims.ConnectionChanged += () => NoteIgnored(sims);

        var controller = new ToolController(_store.Tools, sims, _hub);
        controller.SetLayer(_padLayer);   // after Stop / Start the pad may still be in the FD layer
        _controller = controller;
        _catalog = _store.Catalog;
        CheckUnitTools(_store.Tools);
        var keys = new KeyRouter(_catalog, sims, () => controller.Current, m => _hub.Message(m),
            unit => controller.SelectTool(t => KeyRouter.ToolMatches(t, unit)));
        _keys = keys;
        // Tools follow the router's view of which GPS units are switched on.
        controller.ActiveUnit = keys.ActiveVariant;
        keys.Changed += controller.RefreshAvailability;
        controller.Selected += keys.NoteTool;
        keys.Changed += RaiseState;
        controller.RefreshAvailability();
        OpenPad(_store.Settings.Device);
        _running = true;
        return () =>
        {
            sim?.Start();
            xp.Start();
        };
    }

    // Looked for while "Sims you fly" has it (read on every attempt, so turning it on or off applies live).
    // Not inlined: creating it needs SimConnect loaded first.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private MsfsAdapter NewMsfs()
    {
        var sim = new MsfsAdapter { DumpDirectory = _store.Paths.Root, Enabled = () => _store.Settings.Msfs.Enabled };
        sim.LogMessage += m => _hub.Message($"[msfs] {m}");
        sim.ConnectionChanged += RaiseState;
        sim.InputEventsChanged += RaiseState;
        sim.BridgeChanged += RaiseState;
        sim.AircraftChanged += _ => RaiseState();
        return sim;
    }

    private static readonly TimeSpan SimConnectRetry = TimeSpan.FromSeconds(15);

    // Load SimConnect (shipped next to the app, or the user's MSFS 2024 SDK). Says where it came from, or once how to get it.
    private bool FindSimConnect()
    {
        bool wasLoaded = SimConnectLibrary.Loaded;
        if (SimConnectLibrary.TryLoad(_store.Settings.Msfs.SimConnect))
        {
            if (!wasLoaded) _log.LogInformation("SimConnect from {Folder}", SimConnectLibrary.Folder);
            return true;
        }
        if (!_simConnectReported && _store.Settings.Msfs.Enabled)
        {
            _simConnectReported = true;
            _hub.Message($"[msfs] {SimConnectLibrary.Problem ?? SimConnectSearch.MissingMessage}");
            _log.LogInformation("Looked for SimConnect in: {Folders}", string.Join("; ", SimConnectLibrary.Searched));
        }
        return false;
    }

    // The timer (and a settings change): once SimConnect turns up, start again so MSFS joins in.
    private void RetrySimConnect()
    {
        if (!MsfsSupported || SimConnectLibrary.Loaded || !_store.Settings.Msfs.Enabled) return;
        if (!SimConnectLibrary.TryLoad(_store.Settings.Msfs.SimConnect)) return;
        _hub.Message($"[msfs] Found SimConnect in {SimConnectLibrary.Folder}: connecting to MSFS.");
        bool running;
        lock (_gate)
        {
            _simConnectRetry?.Dispose();
            _simConnectRetry = null;
            running = _running;
        }
        if (running && Stop()) Start();
        RaiseState();
    }

    // Let go of the pad and the sim. Call with the lock held.
    private void Halt()
    {
        _running = false;
        _pad?.Dispose(); _pad = null;
        _sim?.Dispose(); _sim = null;
        _xp?.Dispose(); _xp = null;
        _sims = null;
        _controller = null;
        _keys = null;
    }

    // --- Live configuration changes ------------------------------------------------------------

    private void OnToolsChanged(ToolSet tools)
    {
        lock (_gate)
        {
            if (_controller is null) return;
            _controller.Reload(tools);
            RebuildAudio(_store.Settings, tools);   // the per-tool notes follow the tool order
            CheckUnitTools(tools);
        }
        _hub.Message($"Tools reloaded: {tools.Tools.Count} tools.");
        RaiseState();
    }

    // avionics.json saved: new spellings or units apply to the loaded aircraft right away.
    private void OnCatalogChanged(AvionicsCatalog catalog)
    {
        KeyRouter? keys;
        lock (_gate)
        {
            _catalog = catalog;
            keys = _keys;
            CheckUnitTools(_store.Tools);
        }
        keys?.Reload(catalog);
        _controller?.RefreshAvailability();
        _hub.Message($"Avionics reloaded: {catalog.Families.Count} units.");
        RaiseState();
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        lock (_gate)
        {
            RebuildAudio(settings, _store.Tools);
            if (_running && (settings.Device.VendorIdValue, settings.Device.ProductIdValue) != _padIds)
                OpenPad(settings.Device);
        }
        _hub.Message("Settings applied.");
        RetrySimConnect();   // msfs.simConnect may now say where the SDK is
        RaiseState();
    }

    // --- Pieces ---------------------------------------------------------------------------------

    private void RebuildAudio(AppSettings settings, ToolSet tools)
    {
        var a = settings.Audio;
        AudioFeedback? audio = null;

        if (a.Enabled && !_options.NoAudio)
        {
            var output = new LoggingAudioOutput(
                AudioOutputFactory.Create(m => _log.LogInformation("[audio] {Message}", m), a.VoiceRate), _log);

            audio = new AudioFeedback(tools, output, new AudioFeedback.Options
            {
                Tones = a.Tones && !_options.NoTones,
                SpeakTool = a.Speech && !_options.NoSpeech,
                SpeakActive = (a.SpeaksActive || _options.SpeakReadouts) && !_options.NoSpeech,
                SpeakStandby = (a.SpeaksStandby || _options.SpeakReadouts) && !_options.NoSpeech,
                SelectDelay = TimeSpan.FromMilliseconds(a.SelectDelayMs),
                ReadoutDelay = TimeSpan.FromMilliseconds(a.ReadoutDelayMs),
            });
        }

        var old = _audio;
        _audio = audio;
        _hub.SetOutputs(audio is null
            ? new IFeedback[] { _logFeedback, _padDisplay, _relay }
            : new IFeedback[] { _logFeedback, _padDisplay, _relay, audio });
        old?.Dispose();   // after the swap, so nothing new is sent to it
    }

    private void OpenPad(DeviceSettings device)
    {
        _pad?.Dispose();

        _padIds = (device.VendorIdValue, device.ProductIdValue);
        var pad = new RawHidDevice(_padIds.Vid, _padIds.Pid);
        pad.ConnectionChanged += connected =>
        {
            _hub.Message(connected ? "Pad connected." : "Pad disconnected. Looking for it...");
            if (connected) _padDisplay.PadConnected();
            else { _padLayer = PadLayer.Normal; _controller?.SetLayer(PadLayer.Normal); }   // the pad says its layer again when it's back
            RaiseState();
        };
        // Key 5 (double-tap or hold) puts the pad in the FD layer; the big encoder then visits the FD tools.
        pad.LayerChanged += layer =>
        {
            _padLayer = layer;
            _controller?.SetLayer(layer);
            RaiseState();
        };
        pad.InputReceived += input =>
        {
            // The 16 keys go to the avionics key layer (GPS buttons for the selected or first active unit).
            if (HidProtocol.KeyNumber(input.Control) is { } key)
            {
                _log.LogDebug("[pad] key {Key} {State}", key, input.Kind == InputKind.Press ? "down" : "up");
                if (input.Kind is InputKind.Press or InputKind.Release) _keys?.Handle(key, input.Kind == InputKind.Press);
                return;
            }
            // The FD layer's keys: autopilot and flight director modes (fdKeys in tools.json).
            if (HidProtocol.FdKeyNumber(input.Control) is { } fdKey)
            {
                _log.LogDebug("[pad] FD key {Key} {State}", fdKey, input.Kind == InputKind.Press ? "down" : "up");
                if (input.Kind is InputKind.Press or InputKind.Release) _controller?.HandleFdKey(fdKey, input.Kind == InputKind.Press);
                return;
            }
            _controller?.Handle(input);
        };
        _pad = pad;
        pad.Start();
    }

    /// <summary>
    /// Changes layer just like pressing the 5 key would.  With the pad connected, the pad is asked: it switches (OLED marker, FD key numbers)
    /// and reports the layer back through LayerChanged event.  Without it, the app just uses the selected layer's tools until the pad
    /// connects and says its own.
    /// </summary>
    public void RequestLayer(PadLayer layer)
    {
        if (_pad is { IsConnected: true } pad && pad.Send(HidProtocol.BuildLayer(layer))) return;
        _padLayer = layer;
        _controller?.SetLayer(layer);
        RaiseState();
    }

    // Two sims at once isn't supported: the first keeps the pad. Say so once when the second shows up.
    private ISimAdapter? _ignoredNoted;

    private void NoteIgnored(SimSwitch sims)
    {
        var ignored = sims.Ignored;
        if (ignored == _ignoredNoted) return;
        _ignoredNoted = ignored;
        if (ignored is null) return;
        string Name(ISimAdapter a) => a is XPlaneAdapter ? "X-Plane" : "MSFS 2024";
        _hub.Message($"WARNING {Name(ignored)} is running too, but {Name(sims.Active)} has the pad. " +
                     $"{Name(ignored)} is ignored (its tools stay hidden) until {Name(sims.Active)} closes.");
    }

    // X-Plane tools need every command and dataref they name; say which names are missing, once each, so a misspelled
    // or aircraft-specific name explains a tool that doesn't show up.
    private readonly HashSet<string> _xpGapsReported = new(StringComparer.Ordinal);

    private void ReportXPlaneGaps(XPlaneAdapter xp)
    {
        if (!xp.IsConnected) return;
        foreach (var tool in _store.Tools.Tools)
        {
            var actions = ToolController.ToolActions(tool).Where(a => a.Family == SimFamily.XPlane).ToList();
            if (actions.Count == 0) continue;
            var missing = actions.Select(a => a.Name).Distinct().Where(n => !n.Contains('{') && !xp.HasInputEvent(n)).ToList();
            if (missing.Count == 0) continue;
            lock (_xpGapsReported) if (!_xpGapsReported.Add(tool.Id + "|" + string.Join(",", missing))) continue;
            _hub.Message($"[xplane] {tool.Label} ({tool.Id}) is hidden in this aircraft: X-Plane has no {string.Join(", ", missing)}");
        }
    }

    // The avionics naming schemes: %APPDATA%\CLIKSTP\avionics.json if you've made your own, else the shipped one.
    private AvionicsCatalog _catalog = AvionicsCatalog.Empty;

    // Unit tools that don't fit the catalog would just do nothing in some aircraft; say so up front.
    private void CheckUnitTools(ToolSet tools)
    {
        foreach (var problem in UnitToolCheck.Problems(tools, _catalog)) _hub.Message($"WARNING {problem}");
    }


    /// <summary>Passes tool changes on as events (the web API's live stream).</summary>
    private sealed class RelayFeedback : IFeedback
    {
        public event Action<Tool, string?>? ToolSelected;
        public event Action<Tool, string>? ReadoutChanged;

        void IFeedback.ToolSelected(Tool tool, string? readout) => ToolSelected?.Invoke(tool, readout);
        void IFeedback.ReadoutChanged(Tool tool, string text) => ReadoutChanged?.Invoke(tool, text);
        void IFeedback.Message(string text) { }   // log lines reach the API through the logger
        void IFeedback.Idle(string text) => Idle?.Invoke(text);
        public event Action<string>? Idle;
    }

    /// <summary>Puts each spoken phrase in the log at Debug level, for when the voice seems silent.</summary>
    private sealed class LoggingAudioOutput : IAudioOutput
    {
        private readonly IAudioOutput _inner;
        private readonly ILogger _log;

        public LoggingAudioOutput(IAudioOutput inner, ILogger log) { _inner = inner; _log = log; }

        public void Play(byte[] wav) => _inner.Play(wav);
        public void StopSpeech() => _inner.StopSpeech();

        public void Speak(string text)
        {
            _log.LogDebug("[audio] say: {Text}", text);
            _inner.Speak(text);
        }
    }
}
