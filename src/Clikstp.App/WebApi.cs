using System.Reflection;
using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Avionics;
using Clikstp.Core.Learn;
using Clikstp.Msfs;
using Clikstp.Web;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>The web API's view of the running app (<see cref="IAppApi"/>), over the controller service.</summary>
public sealed class AppApi : IAppApi, IDisposable
{
    private readonly ControllerService _service;
    private readonly RecentLog _log;
    private readonly DateTimeOffset _started = DateTimeOffset.Now;
    private volatile string? _readout;   // the selected tool's latest value
    private readonly LearnService _learn;

    public AppApi(ControllerService service, RecentLog log)
    {
        _service = service;
        _log = log;

        _service.StateChanged += () => Changed?.Invoke(AppEvent.Status);
        _service.ToolSelected += (tool, readout) =>
        {
            _readout = readout;
            Changed?.Invoke(new AppEvent(AppEvent.ToolType, Current(tool, readout)));
            Changed?.Invoke(AppEvent.Status);
        };
        _service.ReadoutChanged += (tool, text) =>
        {
            _readout = text;
            Changed?.Invoke(new AppEvent(AppEvent.ReadoutType, new ReadoutEvent(tool.Id, text)));
        };
        _log.Added += line => Changed?.Invoke(new AppEvent(AppEvent.LogType, line));
        _learn = new LearnService(service, () => Changed?.Invoke(AppEvent.Learn));
    }

    public void Dispose() => _learn.Dispose();

    public ConfigStore Config => _service.Store;

    public event Action<AppEvent>? Changed;

    public AppStatus GetStatus()
    {
        var sim = _service.Sim;
        var controller = _service.Controller;
        var keys = _service.Keys;

        var available = controller?.Available.Select(t => t.Id).ToHashSet() ?? new HashSet<string>();
        var current = controller?.Current;
        var target = keys?.Target?.Family.Id;

        return new AppStatus(
            new AppInfo("CLIKSTP", Version, Config.Paths.Root, _started, _service.Running, ControllerService.MsfsSupported, _service.SimsOn,
                _service.SimConnectMissing),
            _service.OnXPlane && _service.XPlane is { } xp
                ? new SimStatus("X-Plane " + (xp.Version ?? "12"), true, xp.AircraftPath, null)
                : sim is { IsConnected: true }
                    ? new SimStatus("MSFS 2024", true, sim.AircraftPath, sim.BridgeVersion)
                    : new SimStatus(_service.SimNames, false, null, null),
            new PadStatus(_service.PadConnected, controller?.Layer == PadLayer.FlightDirector ? "fd" : "normal"),
            current is null ? null : Current(current, _readout),
            (controller?.ToolSet ?? Config.Tools).Tools
                .Select(t => new ToolStatus(t.Id, t.Label, t.Unit, available.Contains(t.Id), SimOf(t),
                    t.Layer == PadLayer.FlightDirector ? "fd" : null)).ToList(),
            (keys?.Families ?? Array.Empty<Core.Avionics.ResolvedFamily>())
                .Select(f => new UnitStatus(f.Family.Id, f.Label, f.Variant.Id, f.Active, f.Family.Id == target)).ToList(),
            (controller?.OfferedFdKeys ?? Array.Empty<FdKey>()).Select(k => new FdKeyStatus(k.Key, k.Label)).ToList());
    }

    private static string? SimOf(Tool t)
    {
        var families = ToolController.ToolActions(t).Select(a => a.Family).Where(f => f != SimFamily.Any).Distinct().ToList();
        return families.Count != 1 ? null : families[0] == SimFamily.XPlane ? "xplane" : "msfs";
    }

    public IReadOnlyList<LogLine> RecentLog() => _log.Snapshot();

    public bool SelectTool(string id) =>
        _service.Controller?.SelectTool(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) ?? false;

    public void Input(PadControl control, InputKind kind, int count)
    {
        if (_service.Controller is not { } c) return;
        var map = c.ToolSet.Controls;
        byte number = control switch { PadControl.Left => map.Left, PadControl.Right => map.Right, _ => map.Big };
        c.Handle(new DeviceInput(number, kind, count));
    }

    public void Key(int key, bool pressed) => _service.HandleKey(key, pressed);

    public void SetLayer(PadLayer layer) => _service.RequestLayer(layer);

    public bool SetRunning(bool running) => running ? _service.Start() : _service.Stop();

    // --- Tool editor ---

    public IReadOnlyList<string> ReadoutNames => MsfsAdapter.ReadoutNames;

    public string? TryAction(string action, string? unit)
    {
        // X-Plane: run it there (no units or bridge to think about).
        if (_service.OnXPlane && _service.ActiveSim is { } xp)
        {
            if (ToolConfigLoader.Placeholders(action ?? "").FirstOrDefault() is { } hole) return $"{{{hole}}} isn't filled: write the name out.";
            ActionSpec xs;
            try { xs = ActionSpec.Parse(action ?? ""); }
            catch (FormatException ex) { return ex.Message; }
            if (xs.Kind == ActionKind.PageNext) return "page:next only means something on the pad.";
            if (xs.Family == SimFamily.Msfs) return "That's an MSFS action, and X-Plane is the sim that's connected.";
            for (int i = 0; i < xs.Repeat; i++) xp.Execute(xs);   // "*N": as many times as a click would
            return null;
        }
        if (_service.Sim is not { IsConnected: true } sim) return "Simulator not available.";
        string text = action ?? "";
        if (!string.IsNullOrWhiteSpace(unit))
        {
            var family = Config.Catalog.Families.FirstOrDefault(f => f.Id.Equals(unit, StringComparison.OrdinalIgnoreCase));
            if (family is null) return $"There's no unit \"{unit}\" in the avionics catalog.";
            if (_service.Keys?.ActiveVariant(family.Id) is not { } variant)
                return $"The {family.Label} isn't fitted or switched on in this aircraft, so its placeholders can't be filled.";
            text = AvionicsCatalog.Fill(text, variant);
        }
        if (ToolConfigLoader.Placeholders(text).FirstOrDefault() is { } left)
            return $"{{{left}}} isn't filled: pick the tool's unit, or write the name out.";

        ActionSpec spec;
        try { spec = ActionSpec.Parse(text); }
        catch (FormatException ex) { return ex.Message; }
        if (spec.Kind == ActionKind.PageNext) return "page:next only means something on the pad.";
        if (spec.Family == SimFamily.XPlane) return "That's an X-Plane action, and MSFS is the sim that's connected.";
        if (spec.NeedsBridge && sim.BridgeVersion is null) return "This action needs the WASM bridge, which isn't answering.";
        for (int i = 0; i < spec.Repeat; i++) sim.Execute(spec);
        return null;
    }

    public LearnStatus GetLearn() => _learn.Status();
    public LearnStatus StartLearning() => _learn.Start();
    public void StopLearning() => _learn.Stop();
    public void MuteLearned(LearnSource source, string name) => _learn.Mute(source, name);

    // --- Explorer ---

    public IReadOnlyList<SimInput> Inputs() =>
        _service.Sim is { IsConnected: true } sim
            ? sim.SnapshotInputEvents().Select(e => new SimInput(e.Name, e.Type, e.Value)).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList()
            : Array.Empty<SimInput>();

    public async Task<(IReadOnlyList<SimLVar>? LVars, string? Why)> LVarsAsync()
    {
        if (_service.Sim is not { IsConnected: true } sim) return (null, "Simulator not available.");
        if (sim.Bridge is not { } bridge) return (null, "Listing L-vars needs the WASM bridge, which isn't answering.");
        try
        {
            var all = await bridge.ListLVarsAsync().ConfigureAwait(false);
            return (all.Select(l => new SimLVar(l.Name, l.Value)).OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ToList(), null);
        }
        catch (Exception ex) { return (null, $"The bridge didn't list them: {ex.Message}"); }
    }

    // --- Explorer in X-Plane ---

    private XPlane.XPlaneAdapter? XPlaneUp => _service.OnXPlane ? _service.XPlane : null;

    public IReadOnlyList<SimCommand> Commands() =>
        XPlaneUp?.Commands().Select(c => new SimCommand(c.Name, c.Description)).ToList() ?? (IReadOnlyList<SimCommand>)Array.Empty<SimCommand>();

    public IReadOnlyList<SimDataref> Datarefs() =>
        XPlaneUp?.Datarefs().Select(d => new SimDataref(d.Name, d.Type)).ToList() ?? (IReadOnlyList<SimDataref>)Array.Empty<SimDataref>();

    public IReadOnlyList<DatarefReading> ReadDatarefs(IReadOnlyList<string> names)
    {
        if (XPlaneUp is not { } xp) return names.Select(n => new DatarefReading(n, null, null, false)).ToList();
        return xp.Read(names).Select(r => new DatarefReading(r.Name, r.Value?.Numbers, r.Value?.Text, r.Known)).ToList();
    }

    public async Task<IReadOnlyList<ReadResult>> ReadAsync(IReadOnlyList<string> expressions)
    {
        // X-Plane: the expressions are dataref names ("name" or "name[i]").
        if (XPlaneUp is { } xp)
        {
            return xp.Read(expressions).Select(r =>
                !r.Known ? new ReadResult(r.Name, null, "X-Plane has no dataref by that name.")
                : r.Value is null ? new ReadResult(r.Name, null, "Waiting for X-Plane's first value...")
                : r.Value.Text is { } text ? new ReadResult(r.Name, null, null, text)
                : r.Value.Numbers is { Length: 1 } one ? new ReadResult(r.Name, one[0], null)
                : new ReadResult(r.Name, null, null, "[" + string.Join(", ", (r.Value.Numbers ?? Array.Empty<double>()).Take(16)
                    .Select(v => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture)))
                    + ((r.Value.Numbers?.Length ?? 0) > 16 ? ", ...]" : "]"))).ToList();
        }

        var bridge = _service.Sim is { IsConnected: true } sim ? sim.Bridge : null;
        var results = new List<ReadResult>();
        foreach (var raw in expressions)
        {
            string code = ReadCode(raw);
            if (bridge is null) { results.Add(new ReadResult(raw, null, _service.Sim?.IsConnected == true ? "Needs the WASM bridge." : "Simulator not available.")); continue; }
            try { results.Add(new ReadResult(raw, await bridge.CalcAsync(code, TimeSpan.FromSeconds(2)).ConfigureAwait(false), null)); }
            catch (Exception ex) { results.Add(new ReadResult(raw, null, ex.Message)); }
        }
        return results;
    }

    /// <summary>"A:INDICATED ALTITUDE, feet" or "L:NAME" become "(A:INDICATED ALTITUDE, feet)"; code in parentheses stays as is.</summary>
    public static string ReadCode(string expression)
    {
        string e = (expression ?? "").Trim();
        return System.Text.RegularExpressions.Regex.IsMatch(e, @"^[A-Za-z]:") ? $"({e})" : e;
    }

    private static CurrentTool Current(Tool t, string? readout) => new(t.Id, t.Label, t.ScreenText, readout, t.Unit);

    private static string Version =>
        typeof(AppApi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(AppApi).Assembly.GetName().Version?.ToString() ?? "dev";
}

/// <summary>
/// Runs the web API alongside the controller, as settings.json's "web" section says: on, off, or moved to another
/// port while the app runs. A taken port is reported and the rest of the app carries on without the API.
/// </summary>
public sealed class WebService : IHostedService
{
    private readonly AppApi _api;
    private readonly ConfigStore _store;
    private readonly ILogger _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private ApiServer? _server;
    private (bool Enabled, int Port, bool Lan) _running;
    private volatile int _port;   // 0 = not serving

    /// <summary>The port the page is served on, or null when it's off (or its port was taken).</summary>
    public int? Port => _port == 0 ? null : _port;

    /// <summary>Raised when the page starts or stops being served (the tray's Open items follow it).</summary>
    public event Action? PortChanged;

    public WebService(AppApi api, ConfigStore store, ILoggerFactory loggers)
    {
        _api = api;
        _store = store;
        _log = loggers.CreateLogger("Web");
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        _store.SettingsChanged += OnSettingsChanged;
        await ApplyAsync(_store.Settings.Web).ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        _store.SettingsChanged -= OnSettingsChanged;
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { await StopServerAsync().ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        var web = settings.Web;
        // allowedOrigins are read live: only on/off, the port and the network (web.lan) need a restart (or a retry, if
        // the port was taken).
        if ((web.Enabled, web.Port, web.Lan) == _running && (_server is not null || !web.Enabled)) return;
        _ = Task.Run(() => ApplyAsync(web));
    }

    private async Task ApplyAsync(WebSettings web)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_server is not null && (web.Enabled, web.Port, web.Lan) == _running) return;
            await StopServerAsync().ConfigureAwait(false);
            _running = (web.Enabled, web.Port, web.Lan);
            if (!web.Enabled)
            {
                _log.LogInformation("Web API off (settings.json: web.enabled).");
                return;
            }
            try
            {
                _server = await ApiServer.StartAsync(_api, web.Port, log: m =>
                {
                    if (m.StartsWith("Panel: ", StringComparison.Ordinal)) _log.LogInformation("{Message}", m);
                    else _log.LogWarning("{Message}", m);
                }, lan: web.Lan).ConfigureAwait(false);
                _port = web.Port;
                PortChanged?.Invoke();
                _log.LogInformation("Web API on {Address}api/status", _server.Address);
                if (web.Lan)
                    _log.LogInformation("Phones on this network can use the page at {Addresses}",
                        LanAddresses.List() is { Count: > 0 } ips ? string.Join(" or ", ips.Select(ip => $"http://{ip}:{web.Port}/")) : "this computer's address (none found yet)");
            }
            catch (IOException ex)
            {
                _log.LogWarning("Web API couldn't use port {Port} ({Reason}). Pick another in settings.json (web.port); the rest of the app runs as usual.",
                    web.Port, ex.Message);
            }
        }
        finally { _gate.Release(); }
    }

    private async Task StopServerAsync()
    {
        if (_server is null) return;
        await _server.DisposeAsync().ConfigureAwait(false);
        _server = null;
        _port = 0;
        PortChanged?.Invoke();
        _log.LogInformation("Web API stopped.");
    }
}
