using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Clikstp.Core;

namespace Clikstp.XPlane;

/// <summary>
/// X-Plane 12 as an <see cref="ISimAdapter"/>, through X-Plane's own local web API (12.1.4 or later). Nothing to
/// install in X-Plane. It keeps looking for X-Plane every few seconds, so the sim can start before or after the app.
/// <list type="bullet">
/// <item>Commands run over REST (once) or the WebSocket (held down, released).</item>
/// <item>Datarefs are written over the WebSocket; the readouts and anything watched arrive there about 10 times a second.</item>
/// <item>"Input events" (tool requirements) are X-Plane command and dataref names: a tool needing an add-on's
/// command appears when an aircraft that registers it is loaded.</item>
/// </list>
/// </summary>
public sealed partial class XPlaneAdapter : ISimAdapter, IDisposable
{
    private const string AircraftDataref = "sim/aircraft/view/acf_relative_path";
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan EchoHold = TimeSpan.FromMilliseconds(400);

    private readonly Func<int?> _port;   // null = X-Plane support off
    private readonly CancellationTokenSource _stop = new();
    private readonly Channel<ActionSpec> _actions = Channel.CreateUnbounded<ActionSpec>(new() { SingleReader = true });
    private readonly object _gate = new();
    private readonly SemaphoreSlim _send = new(1, 1);
    private Task? _loop;

    // Guarded by _gate.
    private Dictionary<string, long> _commands = new(StringComparer.Ordinal);
    private Dictionary<long, XpItem> _commandsById = new();
    private Dictionary<string, XpItem> _datarefs = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _names = new();           // subscribed dataref id -> name
    private readonly Dictionary<string, DrefValue> _values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTime> _wrote = new(StringComparer.Ordinal);   // our last write, per dataref
    private readonly HashSet<string> _watched = new(StringComparer.Ordinal);    // subscribed (readouts, aircraft, these:)
    private readonly HashSet<string> _asked = new(StringComparer.Ordinal);      // ...asked for through WatchLVar
    private readonly HashSet<long> _subscribed = new();
    private readonly Dictionary<string, string> _readouts = new();
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);   // log once per missing name

    private volatile bool _connected;
    private ClientWebSocket? _ws;
    private HttpClient? _http;
    private int _reqId;
    private string? _aircraft;
    private string? _version;
    private string _api = XPlaneProtocol.Version;   // the newest API version both sides know

    /// <param name="port">The web API's port, read on every connection attempt; null turns X-Plane support off.</param>
    public XPlaneAdapter(Func<int?> port)
    {
        _port = port;
        foreach (var d in XPlaneReadouts.Datarefs) _watched.Add(d);
        _watched.Add(AircraftDataref);
    }

    public SimFamily Family => SimFamily.XPlane;
    public bool IsConnected => _connected;

    /// <summary>X-Plane's version ("12.1.4"), while connected.</summary>
    public string? Version => _connected ? _version : null;

    /// <summary>The loaded aircraft's .acf, relative to the X-Plane folder ("Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP.acf").</summary>
    public string? AircraftPath => _connected ? _aircraft : null;

    public event Action? ConnectionChanged;
    public event Action? InputEventsChanged;
    public event Action<string, string>? ReadoutChanged;
    public event Action<string, double>? LVarChanged;
    public event Action<string?>? AircraftChanged;
    public event Action<string>? LogMessage;

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    public void Dispose()
    {
        _stop.Cancel();
        try { _loop?.Wait(TimeSpan.FromSeconds(3)); } catch { }
        _ws?.Dispose();
        _http?.Dispose();
    }

    // --- ISimAdapter -------------------------------------------------------------------------------

    public bool HasInputEvent(string name)
    {
        var (n, _) = XPlaneProtocol.SplitIndex(name);
        lock (_gate) return _commands.ContainsKey(n) || _datarefs.ContainsKey(n);
    }

    public bool HasInputEventMatching(string pattern)
    {
        lock (_gate) return _commands.Keys.Any(n => Requirement.Matches(pattern, n)) || _datarefs.Keys.Any(n => Requirement.Matches(pattern, n));
    }

    public void Execute(ActionSpec action)
    {
        if (action.Family == SimFamily.XPlane && _connected) _actions.Writer.TryWrite(action);
    }

    /// <summary>For X-Plane, an "L-var" is a dataref ("L:" is dropped; "name[2]" watches one element).</summary>
    public void WatchLVar(string name)
    {
        var (n, _) = XPlaneProtocol.SplitIndex(name);
        bool added;
        lock (_gate) { _asked.Add(n); added = _watched.Add(n); }
        if (added && _connected) _ = SubscribeKnownAsync(_stop.Token);
    }

    public double? LVarValue(string name)
    {
        var (n, i) = XPlaneProtocol.SplitIndex(name);
        lock (_gate) return _values.TryGetValue(n, out var v) ? v.At(i) : null;
    }

    // --- Connection ----------------------------------------------------------------------------------

    private async Task RunAsync(CancellationToken stop)
    {
        string? lastProblem = null;
        while (!stop.IsCancellationRequested)
        {
            string? problem = null;
            if (_port() is { } port)
            {
                try { problem = await SessionAsync(port, stop).ConfigureAwait(false); }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (HttpRequestException) { problem = null; }          // not running: the usual case, say nothing
                catch (WebSocketException ex) { problem = $"X-Plane's connection dropped ({ex.Message})."; }
                catch (TaskCanceledException) { problem = null; }          // a timeout while it starts up
                catch (Exception ex) { problem = $"X-Plane: {ex.Message}"; }
                finally { Disconnected(); }
            }
            if (problem is not null && problem != lastProblem) Log(problem);
            lastProblem = problem;
            try { await Task.Delay(Retry, stop).ConfigureAwait(false); } catch (OperationCanceledException) { break; }
        }
    }

    /// <summary>One connection to X-Plane, until it closes. Returns a problem worth reporting, or null.</summary>
    private async Task<string?> SessionAsync(int port, CancellationToken stop)
    {
        _http?.Dispose();
        var http = _http = new HttpClient { BaseAddress = new Uri($"http://localhost:{port}/api/"), Timeout = TimeSpan.FromSeconds(5) };
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json");

        using (var caps = await http.GetAsync("capabilities", stop).ConfigureAwait(false))
        {
            if (caps.StatusCode == HttpStatusCode.Forbidden)
                return "X-Plane is running but refuses connections: untick \"Disable Incoming Traffic\" in X-Plane's Settings > Network.";
            if (caps.StatusCode == HttpStatusCode.NotFound)
                return "X-Plane is running but has no web API: CLIKSTP needs X-Plane 12.1.4 or later.";
            caps.EnsureSuccessStatusCode();
            var (versions, xp) = XPlaneProtocol.ParseCapabilities(await caps.Content.ReadAsStringAsync(stop).ConfigureAwait(false));
            if (XPlaneProtocol.PickVersion(versions) is not { } api)
                return $"X-Plane {xp} is too old for CLIKSTP: it needs 12.1.4 or later (for commands in the web API).";
            _api = api;
            _version = xp;
        }

        await LoadListsAsync(stop).ConfigureAwait(false);
        // Started before X-Plane? Its web server answers early in its start-up, before anything is registered.
        // Wait until there are names to work with (and keep watching for more: see WatchListsAsync).
        bool empty;
        lock (_gate) empty = _commands.Count == 0 && _datarefs.Count == 0;
        if (empty) return "X-Plane is starting up (no commands or datarefs yet); waiting for it.";

        var ws = new ClientWebSocket();
        _ws?.Dispose();
        _ws = ws;
        await ws.ConnectAsync(new Uri($"ws://localhost:{port}/api/{_api}"), stop).ConfigureAwait(false);
        lock (_gate) { _subscribed.Clear(); _names.Clear(); _values.Clear(); _readouts.Clear(); }
        await SubscribeKnownAsync(stop).ConfigureAwait(false);

        if (_learning) await SubscribeAllCommandsAsync(stop).ConfigureAwait(false);

        _connected = true;
        Log($"Connected to X-Plane {_version} ({_commands.Count} commands, {_datarefs.Count} datarefs).");
        Raise(ConnectionChanged);
        Raise(InputEventsChanged);

        using var session = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var receive = ReceiveAsync(ws, session.Token);
        var act = ActAsync(session.Token);
        var lists = WatchListsAsync(session.Token);
        await Task.WhenAny(receive, act).ConfigureAwait(false);
        session.Cancel();
        try { await Task.WhenAll(receive, act, lists).ConfigureAwait(false); } catch { }
        return stop.IsCancellationRequested ? null : "X-Plane closed the connection.";
    }

    private void Disconnected()
    {
        if (!_connected) return;
        _connected = false;
        _aircraft = null;
        while (_actions.Reader.TryRead(out _)) { }   // nothing queued survives a reconnect
        Log("X-Plane disconnected.");
        Raise(ConnectionChanged);
        AircraftChanged?.Invoke(null);
    }

    // How many commands and datarefs X-Plane said it had when the lists were last read.
    private (int? Commands, int? Datarefs) _counts;
    private readonly HashSet<string> _emptyReported = new();   // say what an empty answer looked like once, not every retry

    /// <summary>
    /// X-Plane keeps registering names after its web server is up: while it starts, as an aircraft loads, when a plugin
    /// starts late. Every few seconds, compare its counts with the last read and read the lists again when they grew.
    /// </summary>
    private async Task WatchListsAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stop).ConfigureAwait(false);
                var now = (await CountAsync("commands", stop).ConfigureAwait(false), await CountAsync("datarefs", stop).ConfigureAwait(false));
                await PruneExploreAsync(stop).ConfigureAwait(false);
                if (now == _counts || now.Item1 is null || now.Item2 is null) continue;
                await LoadListsAsync(stop).ConfigureAwait(false);
                lock (_gate) if (_learning) foreach (var dr in _datarefs.Values) if (XPlaneLearn.Watch(dr)) _learnSet.Add(dr.Name);
                await SubscribeKnownAsync(stop).ConfigureAwait(false);
                if (_learning) await SubscribeAllCommandsAsync(stop).ConfigureAwait(false);
                Log($"X-Plane's lists changed: {_commands.Count} commands, {_datarefs.Count} datarefs.");
                Raise(InputEventsChanged);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
            catch (Exception) { /* a slow or missed answer: try again next round */ }
        }
    }

    private async Task<int?> CountAsync(string what, CancellationToken stop)
    {
        try { return XPlaneProtocol.ParseCount(await _http!.GetStringAsync($"{_api}/{what}/count", stop).ConfigureAwait(false)); }
        catch (HttpRequestException) { return null; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    /// <summary>X-Plane's command and dataref lists: ids are fixed for the session, but add-ons add names when they load.</summary>
    private async Task LoadListsAsync(CancellationToken stop)
    {
        var counts = (await CountAsync("commands", stop).ConfigureAwait(false), await CountAsync("datarefs", stop).ConfigureAwait(false));
        var commands = await LoadListAsync("commands", "id,name,description", stop).ConfigureAwait(false);
        var datarefs = await LoadListAsync("datarefs", "id,name,value_type", stop).ConfigureAwait(false);
        var c = new Dictionary<string, long>(StringComparer.Ordinal);
        var byId = new Dictionary<long, XpItem>();
        foreach (var item in commands) { c.TryAdd(item.Name, item.Id); byId.TryAdd(item.Id, item); }
        var d = new Dictionary<string, XpItem>(StringComparer.Ordinal);
        foreach (var item in datarefs) d.TryAdd(item.Name, item);
        lock (_gate) { _commands = c; _commandsById = byId; _datarefs = d; }
        _counts = counts;
    }

    /// <summary>
    /// One list, as robustly as we can: the whole list in one go; if that comes back short of X-Plane's own count,
    /// page through it; if it's still empty, say exactly what X-Plane answered, so the next version can read it.
    /// </summary>
    private async Task<List<XpItem>> LoadListAsync(string what, string fields, CancellationToken stop)
    {
        var http = _http!;
        string v = _api;
        int? count = null;
        try { count = XPlaneProtocol.ParseCount(await http.GetStringAsync($"{v}/{what}/count", stop).ConfigureAwait(false)); }
        catch (HttpRequestException) { }

        var (status, body) = await GetAsync($"{v}/{what}?fields={fields}", stop).ConfigureAwait(false);
        var items = status == HttpStatusCode.OK ? Parse(body) : new List<XpItem>();
        if (items.Count == 0)
        {
            // Maybe "fields" isn't understood: try the full records.
            var (s2, b2) = await GetAsync($"{v}/{what}", stop).ConfigureAwait(false);
            if (s2 == HttpStatusCode.OK) { items = Parse(b2); (status, body) = (s2, b2); }
        }

        if (count is { } total && items.Count < total)
        {
            // Paged: ask in pages until we have them all (or X-Plane stops giving more).
            var paged = new List<XpItem>();
            int page = 1000;
            while (paged.Count < total)
            {
                var (ps, pb) = await GetAsync($"{v}/{what}?fields={fields}&start={paged.Count}&limit={page}", stop).ConfigureAwait(false);
                if (ps == HttpStatusCode.BadRequest && page > 100) { page = 100; continue; }   // limit_out_of_range
                if (ps != HttpStatusCode.OK) break;
                var got = Parse(pb);
                if (got.Count == 0) break;
                paged.AddRange(got);
            }
            if (paged.Count > items.Count) items = paged;
        }

        bool firstEmpty;
        lock (_gate) firstEmpty = items.Count == 0 && _emptyReported.Add(what + count);
        if (firstEmpty)
        {
            string snippet = body.Length > 300 ? body[..300] + "..." : body;
            Log($"X-Plane's {what} list came back empty (HTTP {(int)status}, count {count?.ToString() ?? "unknown"}): {snippet}");
        }
        return items;

        List<XpItem> Parse(string json)
        {
            try { return XPlaneProtocol.ParseList(json).ToList(); }
            catch (System.Text.Json.JsonException) { return new List<XpItem>(); }
        }
    }

    private async Task<(HttpStatusCode Status, string Body)> GetAsync(string path, CancellationToken stop)
    {
        using var r = await _http!.GetAsync(path, stop).ConfigureAwait(false);
        return (r.StatusCode, await r.Content.ReadAsStringAsync(stop).ConfigureAwait(false));
    }

    /// <summary>Subscribe to every watched dataref X-Plane has and we aren't subscribed to yet.</summary>
    private async Task SubscribeKnownAsync(CancellationToken stop)
    {
        List<long> ids;
        lock (_gate)
        {
            ids = new();
            foreach (var name in _watched.Concat(_learnSet).Concat(_explore.Keys))
                if (_datarefs.TryGetValue(name, out var item) && _subscribed.Add(item.Id))
                {
                    _names[item.Id] = name;
                    ids.Add(item.Id);
                }
        }
        if (ids.Count > 0) await SendAsync(id => XPlaneProtocol.SubscribeDatarefs(id, ids), stop).ConfigureAwait(false);
    }

    // --- Receiving -----------------------------------------------------------------------------------

    private async Task ReceiveAsync(ClientWebSocket ws, CancellationToken stop)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        while (!stop.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            message.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buffer, stop).ConfigureAwait(false);
                if (r.MessageType == WebSocketMessageType.Close) return;
                message.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);

            XPlaneProtocol.Message m;
            try { m = XPlaneProtocol.ParseMessage(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)); }
            catch (Exception ex) { Log($"X-Plane sent something unreadable: {ex.Message}"); continue; }

            if (m.Values is { } values) OnValues(values);
            else if (m.Active is { } active) OnCommandActivity(active);
            else if (m.Type == "result" && !m.Success) Log($"X-Plane refused a request: {m.Error}");
        }
    }

    private void OnValues(IReadOnlyDictionary<long, DrefValue> values)
    {
        var changed = new List<(string Name, double Value)>();
        var learned = new List<(string Name, double? Was, double Now)>();
        string? aircraft = null;
        bool readouts = false;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            foreach (var (id, value) in values)
            {
                if (!_names.TryGetValue(id, out var name)) continue;
                // Right after we wrote it, X-Plane may still echo the old value: keep ours, so fast spins add up.
                if (_wrote.TryGetValue(name, out var at) && now - at < EchoHold) continue;
                if (_learning && _learnSet.Contains(name) && _values.TryGetValue(name, out var before))
                    LearnDiff(name, before, value, learned);
                _values[name] = value;
                if (name == AircraftDataref) aircraft = value.Text;
                else if (XPlaneReadouts.Datarefs.Contains(name)) readouts = true;
                if (_asked.Contains(name) && value.At(-1) is { } v) changed.Add((name, v));
            }
        }

        if (readouts) PublishReadouts();
        foreach (var (name, was, v) in learned) LearnValueChanged?.Invoke(name, was, v);
        foreach (var (name, v) in changed) LVarChanged?.Invoke(name, v);
        if (aircraft is not null && aircraft != _aircraft)
        {
            bool first = _aircraft is null;
            _aircraft = aircraft;
            Log($"Aircraft: {aircraft}");
            AircraftChanged?.Invoke(aircraft);
            Raise(InputEventsChanged);   // tools limited to some aircraft ("aircraft") re-check
            if (!first) _ = ReloadAfterAircraftAsync(_stop.Token);
        }
    }

    // An aircraft's plugin registers its commands and datarefs as it loads, sometimes a moment later: list twice.
    private async Task ReloadAfterAircraftAsync(CancellationToken stop)
    {
        foreach (var wait in new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5) })
        {
            try
            {
                await Task.Delay(wait, stop).ConfigureAwait(false);
                if (!_connected) return;
                await LoadListsAsync(stop).ConfigureAwait(false);
                await SubscribeKnownAsync(stop).ConfigureAwait(false);
                Raise(InputEventsChanged);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { Log($"X-Plane: couldn't refresh the lists after the aircraft changed ({ex.Message})."); }
        }
    }

    private void PublishReadouts()
    {
        var updates = new List<(string, string)>();
        lock (_gate)
        {
            foreach (var (key, text) in XPlaneReadouts.Compute(n => _values.TryGetValue(n, out var v) ? v.At(-1) : null))
            {
                if (_readouts.TryGetValue(key, out var old) && old == text) continue;
                _readouts[key] = text;
                updates.Add((key, text));
            }
        }
        foreach (var (k, t) in updates) ReadoutChanged?.Invoke(k, t);
    }

    // --- Actions -----------------------------------------------------------------------------------

    private async Task ActAsync(CancellationToken stop)
    {
        await foreach (var action in _actions.Reader.ReadAllAsync(stop).ConfigureAwait(false))
        {
            try { await RunAsync(action, stop).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (WebSocketException) { throw; }   // the session is over
            catch (Exception ex) { Log($"{action} failed: {ex.Message}"); }
        }
    }

    private async Task RunAsync(ActionSpec a, CancellationToken stop)
    {
        switch (a.Kind)
        {
            case ActionKind.Command:
                if (Command(a.Name) is { } once) await ActivateOnceAsync(once, stop).ConfigureAwait(false);
                break;
            case ActionKind.CommandBegin or ActionKind.CommandEnd:
                if (Command(a.Name) is { } held)
                    await SendAsync(id => XPlaneProtocol.SetCommandActive(id, held, a.Kind == ActionKind.CommandBegin), stop).ConfigureAwait(false);
                break;
            case ActionKind.DrefSet:
                if (Dataref(a.Name) is { } set) await WriteAsync(set, a.Index, a.Value, stop).ConfigureAwait(false);
                break;
            case ActionKind.DrefStep:
                if (Dataref(a.Name) is { } step && await CurrentAsync(step, a.Index, stop).ConfigureAwait(false) is { } now)
                    await WriteAsync(step, a.Index, Math.Clamp(now + a.Value, a.Min, a.Max), stop).ConfigureAwait(false);
                break;
            case ActionKind.DrefToggle:
                if (Dataref(a.Name) is { } toggle && await CurrentAsync(toggle, a.Index, stop).ConfigureAwait(false) is { } state)
                    await WriteAsync(toggle, a.Index, state != 0 ? 0 : 1, stop).ConfigureAwait(false);
                break;
        }
    }

    // REST: POST /v2/command/{id}/activate with a duration of 0 presses and releases. (The docs spell it "command",
    // singular, while the list is "commands"; the plural is tried if the singular isn't found.)
    private async Task ActivateOnceAsync(long id, CancellationToken stop)
    {
        foreach (var path in new[] { "command", "commands" })
        {
            using var body = new StringContent(XPlaneProtocol.ActivateOnceBody, Encoding.UTF8, "application/json");
            using var r = await _http!.PostAsync($"{_api}/{path}/{id}/activate", body, stop).ConfigureAwait(false);
            if (r.StatusCode == HttpStatusCode.NotFound && path == "command") continue;
            if (!r.IsSuccessStatusCode) Log($"X-Plane refused command {id}: {(int)r.StatusCode} {await r.Content.ReadAsStringAsync(stop).ConfigureAwait(false)}");
            return;
        }
    }

    private async Task WriteAsync(XpItem dref, int index, double value, CancellationToken stop)
    {
        lock (_gate)
        {
            // Remember what we wrote, so a step that follows at once builds on it rather than on a stale echo.
            if (_values.TryGetValue(dref.Name, out var old) && old.Numbers is { } n)
            {
                var copy = (double[])n.Clone();
                int i = index < 0 ? 0 : index;
                if (i < copy.Length) { copy[i] = value; _values[dref.Name] = old with { Numbers = copy }; }
            }
            else if (index < 0) _values[dref.Name] = new DrefValue(new[] { value }, null);
            _wrote[dref.Name] = DateTime.UtcNow;
        }
        await SendAsync(id => XPlaneProtocol.SetDataref(id, dref.Id, value, index), stop).ConfigureAwait(false);
    }

    /// <summary>A dataref's value now: the subscribed copy, or a REST read (and a subscription for next time).</summary>
    private async Task<double?> CurrentAsync(XpItem dref, int index, CancellationToken stop)
    {
        lock (_gate)
            if (_values.TryGetValue(dref.Name, out var v) && v.At(index) is { } known) return known;

        lock (_gate) _watched.Add(dref.Name);
        await SubscribeKnownAsync(stop).ConfigureAwait(false);
        string json = await _http!.GetStringAsync($"{_api}/datarefs/{dref.Id}/value", stop).ConfigureAwait(false);
        var value = XPlaneProtocol.ParseValueReply(json);
        if (value is null) return null;
        lock (_gate) _values[dref.Name] = value;
        return value.At(index);
    }

    private long? Command(string name)
    {
        lock (_gate) if (_commands.TryGetValue(name, out var id)) return id;
        Missing("command", name);
        return null;
    }

    private XpItem? Dataref(string name)
    {
        lock (_gate) if (_datarefs.TryGetValue(name, out var item)) return item;
        Missing("dataref", name);
        return null;
    }

    private void Missing(string what, string name)
    {
        bool first;
        lock (_gate) first = _reported.Add(name);
        if (first) Log($"X-Plane has no {what} \"{name}\" (with this aircraft).");
    }

    private async Task SendAsync(Func<int, string> message, CancellationToken stop)
    {
        if (_ws is not { State: WebSocketState.Open } ws) return;
        await _send.WaitAsync(stop).ConfigureAwait(false);
        try
        {
            int id = Interlocked.Increment(ref _reqId) & int.MaxValue;
            await ws.SendAsync(Encoding.UTF8.GetBytes(message(id)), WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
        }
        finally { _send.Release(); }
    }

    private void Log(string m) { try { LogMessage?.Invoke(m); } catch { } }
    private static void Raise(Action? e) { try { e?.Invoke(); } catch { } }
}
