using Clikstp.Core;

namespace Clikstp.Core.Tests;

/// <summary>Just enough of X-Plane's web API (REST + WebSocket) to drive the adapter.</summary>
public sealed class FakeXPlane : IDisposable
{
    public const long Flip = 101, ObsUp = 106, ObsDown = 107, Com1 = 201, Com1Stby = 202, Aircraft = 203, Light = 204, Landing = 205, Knob = 206;
    public List<long> CommandSubs { get; } = new();
    public List<long> Unsubscribed { get; } = new();
    public bool CommandsUnsubscribedAll;
    private readonly System.Net.HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<System.Net.WebSockets.WebSocket> _clients = new();
    public int Port { get; }
    public List<long> Subscribed { get; } = new();
    public List<long> Activated { get; } = new();
    public List<(long Id, bool Active)> Held { get; } = new();
    public List<(long Id, int Index, double Value)> Writes { get; } = new();

    /// <summary>Lists come only in pages (a plain list request answers empty), as some X-Plane builds might.</summary>
    public bool Paged { get; init; }
    public string Versions { get; init; } = "\"v1\",\"v2\"";
    public List<string> Paths { get; } = new();
    /// <summary>X-Plane early in its start-up: the web server answers, but nothing is registered yet.</summary>
    public volatile bool Starting;
    /// <summary>A command an aircraft's plugin registers later.</summary>
    public volatile bool LateCommand;

    public FakeXPlane()
    {
        var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start(); Port = ((System.Net.IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        _listener.Prefixes.Add($"http://localhost:{Port}/");
        _listener.Start();
        _ = Task.Run(Loop);
    }

    private async Task Loop()
    {
        while (!_stop.IsCancellationRequested)
        {
            System.Net.HttpListenerContext ctx;
            try { ctx = await _listener.GetContextAsync(); } catch { return; }
            _ = Task.Run(() => Handle(ctx));
        }
    }

    private async Task Handle(System.Net.HttpListenerContext ctx)
    {
        string path = System.Text.RegularExpressions.Regex.Replace(ctx.Request.Url!.AbsolutePath, "^/api/v[0-9]+", "/api/v2");
        lock (Paths) Paths.Add(ctx.Request.Url!.PathAndQuery);
        if (ctx.Request.IsWebSocketRequest && path == "/api/v2")
        {
            var ws = (await ctx.AcceptWebSocketAsync(null)).WebSocket;
            lock (_clients) _clients.Add(ws);
            var buf = new byte[65536];
            try
            {
                while (ws.State == System.Net.WebSockets.WebSocketState.Open)
                {
                    var r = await ws.ReceiveAsync(buf, _stop.Token);
                    if (r.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) break;
                    var msg = System.Text.Json.Nodes.JsonNode.Parse(System.Text.Encoding.UTF8.GetString(buf, 0, r.Count))!;
                    var p = msg["params"]!;
                    lock (this)
                        switch (msg["type"]!.GetValue<string>())
                        {
                            case "dataref_subscribe_values":
                                foreach (var d in p["datarefs"]!.AsArray()) Subscribed.Add(d!["id"]!.GetValue<long>());
                                break;
                            case "dataref_set_values":
                                foreach (var d in p["datarefs"]!.AsArray())
                                    Writes.Add((d!["id"]!.GetValue<long>(), d["index"]?.GetValue<int>() ?? -1, d["value"]!.GetValue<double>()));
                                break;
                            case "command_subscribe_is_active":
                                foreach (var c in p["commands"]!.AsArray()) CommandSubs.Add(c!["id"]!.GetValue<long>());
                                break;
                            case "command_unsubscribe_is_active":
                                CommandsUnsubscribedAll = p["commands"] is System.Text.Json.Nodes.JsonValue;
                                break;
                            case "dataref_unsubscribe_values":
                                foreach (var d in p["datarefs"]!.AsArray()) Unsubscribed.Add(d!["id"]!.GetValue<long>());
                                break;
                            case "command_set_is_active":
                                foreach (var c in p["commands"]!.AsArray()) Held.Add((c!["id"]!.GetValue<long>(), c["is_active"]!.GetValue<bool>()));
                                break;
                        }
                }
            }
            catch { }
            return;
        }

        string body = path switch
        {
            "/api/capabilities" => "{\"api\":{\"versions\":[" + Versions + "]},\"x-plane\":{\"version\":\"12.1.4\"}}",
            "/api/v2/commands/count" => Starting ? """{"data":0}""" : LateCommand ? """{"data":4}""" : """{"data":3}""",
            "/api/v2/datarefs/count" => Starting ? """{"data":0}""" : """{"data":6}""",
            "/api/v2/commands" or "/api/v2/datarefs" when Starting => """{"data":[]}""",
            "/api/v2/commands" when LateCommand => $$"""{"data":[{"id":{{Flip}},"name":"sim/radios/com1_standy_flip"},{"id":{{ObsUp}},"name":"sim/radios/obs1_up"},{"id":{{ObsDown}},"name":"sim/radios/obs1_down"},{"id":102,"name":"addon/late"}]}""",
            "/api/v2/commands" => $$"""{"data":[{"id":{{Flip}},"name":"sim/radios/com1_standy_flip","description":"COM 1 standby: flip"},{"id":{{ObsUp}},"name":"sim/radios/obs1_up","description":"OBS 1 up"},{"id":{{ObsDown}},"name":"sim/radios/obs1_down","description":"OBS 1 down"}]}""",
            "/api/v2/datarefs" => $$"""{"data":[{"id":{{Com1}},"name":"sim/cockpit2/radios/actuators/com1_frequency_hz_833","value_type":"int"},{"id":{{Com1Stby}},"name":"sim/cockpit2/radios/actuators/com1_standby_frequency_hz_833","value_type":"int"},{"id":{{Aircraft}},"name":"sim/aircraft/view/acf_relative_path","value_type":"data"},{"id":{{Light}},"name":"sim/light","value_type":"float_array"},{"id":{{Landing}},"name":"sim/cockpit2/switches/landing_lights_on","value_type":"int"},{"id":{{Knob}},"name":"addon/knob","value_type":"float_array"}]}""",
            _ when path == $"/api/v2/datarefs/{Light}/value" => """{"data":[0.2,0.9]}""",
            _ => "",
        };
        int status = 200;
        if (Paged && (path == "/api/v2/commands" || path == "/api/v2/datarefs"))
        {
            var q = ctx.Request.QueryString;
            var all = System.Text.Json.Nodes.JsonNode.Parse(body)!["data"]!.AsArray().Select(n => n!.ToJsonString()).ToList();
            body = q["limit"] is { } lim && int.Parse(lim) <= 100
                ? "{\"data\":[" + string.Join(",", all.Skip(int.Parse(q["start"] ?? "0")).Take(int.Parse(lim))) + "]}"
                : q["limit"] is not null ? """{"error_code":"limit_out_of_range"}""" : """{"data":[]}""";
            if (q["limit"] is { } big && int.Parse(big) > 100) status = 400;
        }
        if (path.StartsWith("/api/v2/command/") && path.EndsWith("/activate") && ctx.Request.HttpMethod == "POST")
        {
            lock (this) Activated.Add(long.Parse(path.Split('/')[4]));
            body = """{"data":null}""";
        }
        else if (body.Length == 0) { status = 404; body = """{"error_code":"not_found"}"""; }
        ctx.Response.StatusCode = status;
        ctx.Response.ContentType = "application/json";
        var bytes = System.Text.Encoding.UTF8.GetBytes(body);
        await ctx.Response.OutputStream.WriteAsync(bytes);
        ctx.Response.Close();
    }

    public void Push(string json)
    {
        lock (_clients)
            foreach (var ws in _clients.Where(c => c.State == System.Net.WebSockets.WebSocketState.Open))
                ws.SendAsync(System.Text.Encoding.UTF8.GetBytes(json), System.Net.WebSockets.WebSocketMessageType.Text, true, default).Wait();
    }

    /// <summary>Close every WebSocket, as X-Plane does when it quits.</summary>
    public void DropClients()
    {
        lock (_clients)
        {
            foreach (var ws in _clients)
                try { ws.CloseOutputAsync(System.Net.WebSockets.WebSocketCloseStatus.EndpointUnavailable, "bye", default).Wait(1000); } catch { }
            _clients.Clear();
        }
    }

    public void Dispose() { _stop.Cancel(); DropClients(); try { _listener.Stop(); } catch { } }
}