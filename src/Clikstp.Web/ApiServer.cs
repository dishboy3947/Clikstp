using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Learn;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Clikstp.Web;

/// <summary>
/// The local web API, on 127.0.0.1 only (and the pad's controls from the network with web.lan: see <see cref="LocalOnly"/>).
/// docs/web-api.md lists the endpoints; in short:
/// <code>
/// GET  /api                          what's here
/// GET  /api/status                   sim, pad, selected tool, offered tools, avionics units
/// GET  /api/log                      the latest log lines
/// GET  /api/events                   live changes (Server-Sent Events)
/// GET  /api/ws                       the same, over a WebSocket
/// GET  /api/config/{file}            settings | tools | avionics: your file's text, with an ETag
/// GET  /api/config/{file}/shipped    what the app ships for it
/// PUT  /api/config/{file}            save new text (checked first; applies live). If-Match: the ETag you read
/// POST /api/config/{file}/validate   check text without saving
/// POST /api/reload                   re-read the config files now
/// POST /api/tools/{id}/select        select a tool
/// POST /api/input                    a virtual encoder event: { "control": "left", "action": "cw", "count": 1 }
/// POST /api/layer                    set the layer the app should be using to determine tooling
/// POST /api/keys/{n}                 a virtual key: { "action": "click" | "press" | "release" }
/// GET  /api/tools/layout             every tool (hidden too), in order, with an ETag
/// PUT  /api/tools/layout             { "hide": [...], "order": [...] } into tools.json, comments kept
/// GET  /api/settings/audio           the Sound checkboxes: { tones, speakTool, speakActive, speakStandby }, with an ETag
/// PUT  /api/settings/audio           the same four into settings.json's "audio", comments kept (all false = Mute)
/// GET  /api/settings/sims            the "Sims you fly" checkboxes: { msfs, xplane }, with an ETag
/// PUT  /api/settings/sims            the same two into settings.json's msfs.enabled and xplane.enabled (one must be on)
/// GET  /api/settings/lan             "Phones on this network": { enabled, addresses, etag }, addresses to open on a phone
/// PUT  /api/settings/lan             { enabled } into settings.json's web.lan; the server restarts on the network or off it
/// GET  /api/editor                   what the tool editor offers: readouts, units and their placeholders
/// GET  /api/tools/{id}               one tool's definition (yours, or the shipped one)
/// PUT  /api/tools/{id}               { "tool": {...}, "create": false }: save it into tools.json
/// DELETE /api/tools/{id}             back to the shipped version, or delete one of yours
/// POST /api/actions/check            { "action": "...", "unit": "gns430"? }: is it valid?
/// POST /api/actions/try              the same, run once in the sim
/// GET  /api/learn                    learn mode: what changed in the cockpit, with suggested actions
/// POST /api/learn/start | stop       start (hands off for 2 s first) or stop
/// POST /api/learn/mute               { "source": "input|lVar", "name": "..." }: not that one
/// GET  /api/explore/inputs           the aircraft's input events, with values
/// GET  /api/explore/lvars            its L-vars, with values (bridge)
/// POST /api/explore/read             { "expressions": [ "A:INDICATED ALTITUDE, feet", ... ] }: read values (bridge)
/// GET  /api/explore/commands         X-Plane: its commands, with descriptions
/// GET  /api/explore/datarefs         X-Plane: its datarefs (names and types)
/// POST /api/explore/datarefs/values  X-Plane: { "names": [ "sim/...", "sim/...[2]", ... ] } (up to 300): latest values
/// GET  /                             the status page (wwwroot, embedded)
/// GET  /explore                      the Explorer page
/// GET  /panel                        the compact view for the MSFS toolbar panel (msfs-panel/)
/// GET  /api/panel/log?m=...          the panel's notes, into the app's log
/// POST /api/app/stop | start         let go of the pad and the sim, or connect again (the app keeps running)
/// </code>
/// </summary>
public sealed class ApiServer : IAsyncDisposable
{
    /// <summary>Largest config file accepted (the shipped avionics catalog is well under this).</summary>
    public const int MaxConfigBytes = 2 * 1024 * 1024;

    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(15);

    public static JsonSerializerOptions Json { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        // Replies go to scripts, never into HTML, so quotes and the like needn't be escaped as \u0022.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly WebApplication _app;
    private readonly EventHub _events;

    private ApiServer(WebApplication app, EventHub events, Uri address)
    {
        _app = app;
        _events = events;
        Address = address;
    }

    /// <summary>Where it's listening, e.g. http://127.0.0.1:8780/.</summary>
    public Uri Address { get; }

    /// <summary>Live clients connected right now (SSE and WebSocket).</summary>
    public int LiveClients => _events.ClientCount;

    /// <summary>
    /// Starts listening on <paramref name="port"/> (0 picks a free one, for tests). Throws <see cref="IOException"/>
    /// when the port is taken.
    /// </summary>
    /// <param name="log">For things worth a line in the app's log (a refused origin).</param>
    /// <param name="lan">Listen on the network as well (web.lan), for phones to view the page: see <see cref="LocalOnly"/>.</param>
    public static async Task<ApiServer> StartAsync(IAppApi api, int port, ILoggerProvider? logs = null, CancellationToken cancel = default,
        Action<string>? log = null, bool lan = false)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = Array.Empty<string>(),
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.Logging.ClearProviders();
        if (logs is not null) builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(k =>
        {
            // localhost = both 127.0.0.1 and ::1 (tolerates a machine without IPv6); a free port needs one address.
            // On the network: every address (IPv4 and IPv6), loopback included.
            if (lan) k.ListenAnyIP(port);
            else if (port == 0) k.Listen(IPAddress.Loopback, 0);
            else k.ListenLocalhost(port);
            k.Limits.MaxRequestBodySize = MaxConfigBytes;
        });
        builder.Services.ConfigureHttpJsonOptions(o =>
        {
            o.SerializerOptions.PropertyNamingPolicy = Json.PropertyNamingPolicy;
            o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            o.SerializerOptions.Encoder = Json.Encoder;
        });

        var app = builder.Build();
        var events = new EventHub(api, Json);
        app.Use(LocalOnly.Middleware(() => api.Config.Settings.Web.AllowedOrigins, log, () => lan && api.Config.Settings.Web.Lan));
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = Heartbeat });
        Map(app, api, events, log);

        try { await app.StartAsync(cancel).ConfigureAwait(false); }
        catch
        {
            events.Dispose();
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        var bound = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        var uri = new Uri(bound.Replace("[::]", "127.0.0.1", StringComparison.Ordinal).Replace("0.0.0.0", "127.0.0.1", StringComparison.Ordinal)
            .Replace("localhost", "127.0.0.1", StringComparison.Ordinal) + "/");
        return new ApiServer(app, events, uri);
    }

    public async ValueTask DisposeAsync()
    {
        _events.Dispose();   // ends the live streams, so stopping doesn't wait on them
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try { await _app.StopAsync(timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync().ConfigureAwait(false);
    }

    // --- Endpoints -----------------------------------------------------------------------------------

    private static void Map(WebApplication app, IAppApi api, EventHub events, Action<string>? log)
    {
        var stopping = app.Lifetime.ApplicationStopping;

        app.MapGet("/api", () => Results.Json(new
        {
            name = "CLIKSTP",
            endpoints = new[]
            {
                "GET /api/status", "GET /api/log", "GET /api/events (Server-Sent Events)", "GET /api/ws (WebSocket)",
                "GET /api/config/{settings|tools|avionics}", "GET /api/config/{file}/shipped",
                "PUT /api/config/{file} (If-Match: ETag)", "POST /api/config/{file}/validate", "POST /api/reload",
                "POST /api/tools/{id}/select", "POST /api/input", "POST /api/keys/{n}",
                "GET /api/tools/layout", "PUT /api/tools/layout (If-Match: ETag)",
                "GET /api/settings/audio", "PUT /api/settings/audio (If-Match: ETag)",
                "GET /api/settings/sims", "PUT /api/settings/sims (If-Match: ETag)",
                "GET /api/settings/lan", "PUT /api/settings/lan (If-Match: ETag)",
                "GET /api/editor", "GET /api/tools/{id}", "PUT /api/tools/{id}", "DELETE /api/tools/{id}",
                "POST /api/actions/check", "POST /api/actions/try",
                "GET /api/learn", "POST /api/learn/start", "POST /api/learn/stop", "POST /api/learn/mute",
                "GET /api/explore/inputs", "GET /api/explore/lvars", "POST /api/explore/read",
                "GET /api/explore/commands", "GET /api/explore/datarefs", "POST /api/explore/datarefs/values",
                "POST /api/app/stop", "POST /api/app/start", "POST /api/layer"
            },
        }, Json));

        app.MapGet("/api/status", () => Results.Json(api.GetStatus(), Json));

        app.MapGet("/api/log", () => Results.Json(api.RecentLog(), Json));

        // The MSFS toolbar panel's notes for the app's log (what it found, what it tried), so what happens inside the
        // sim can be read without the sim's debugger. A GET with ?m=, so the panel can send it as an image load (no
        // CORS involved). At most 60 lines a minute.
        var panelLines = new Queue<DateTime>();
        app.MapGet("/api/panel/log", (string? m) =>
        {
            if (string.IsNullOrWhiteSpace(m)) return Results.NoContent();
            lock (panelLines)
            {
                var now = DateTime.UtcNow;
                while (panelLines.Count > 0 && now - panelLines.Peek() > TimeSpan.FromMinutes(1)) panelLines.Dequeue();
                if (panelLines.Count >= 60) return Results.NoContent();
                panelLines.Enqueue(now);
            }
            string text = new string(m.Where(c => !char.IsControl(c)).Take(500).ToArray());
            log?.Invoke($"Panel: {text}");
            return Results.NoContent();
        });

        // --- Live events ---

        app.MapGet("/api/events", async (HttpContext ctx) =>
        {
            ctx.Response.Headers.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, stopping);
            using var sub = events.Subscribe();
            try
            {
                await ctx.Response.WriteAsync("retry: 2000\n\n", stop.Token);
                await ctx.Response.Body.FlushAsync(stop.Token);
                while (await Next(sub, stop.Token) is var (has, e))
                {
                    if (!has) return;   // the server is stopping
                    string text = e is { } ev ? $"event: {ev.Type}\ndata: {ev.Json}\n\n" : ": still here\n\n";
                    await ctx.Response.WriteAsync(text, stop.Token);
                    await ctx.Response.Body.FlushAsync(stop.Token);
                }
            }
            catch (OperationCanceledException) { }
        });

        app.MapGet("/api/ws", async (HttpContext ctx) =>
        {
            if (!ctx.WebSockets.IsWebSocketRequest)
            {
                ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
                await ctx.Response.WriteAsJsonAsync(new { error = "Connect with a WebSocket." });
                return;
            }
            using var socket = await ctx.WebSockets.AcceptWebSocketAsync();
            using var clientClosed = new CancellationTokenSource();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted, stopping, clientClosed.Token);
            using var sub = events.Subscribe();
            var reading = DrainAsync(socket, clientClosed, ctx.RequestAborted);   // notices the client closing
            try
            {
                while (await Next(sub, stop.Token) is var (has, e) && has)
                {
                    if (e is not { } ev) continue;   // the socket has its own keep-alive
                    if (socket.State != WebSocketState.Open) break;
                    var bytes = Encoding.UTF8.GetBytes($"{{\"type\":\"{ev.Type}\",\"data\":{ev.Json}}}");
                    // Not cancelled by stop: cancelling a send aborts the socket. Messages are small.
                    await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ctx.RequestAborted);
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }

            // Finish the close handshake: answer the client's close, or start one if the server is stopping.
            try
            {
                if (socket.State == WebSocketState.CloseReceived)
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                else if (socket.State == WebSocketState.Open)
                    await socket.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "server stopping", CancellationToken.None);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
            await Task.WhenAny(reading, Task.Delay(TimeSpan.FromSeconds(1)));
        });

        // --- Config ---

        // HEAD too: a client can check the ETag (has it changed?) without fetching the file.
        app.MapMethods("/api/config/{file}", new[] { HttpMethods.Get, HttpMethods.Head }, (string file, HttpContext ctx) =>
        {
            if (!ConfigStore.TryParseFile(file, out var f)) return UnknownFile(file);
            var doc = api.Config.Read(f);
            ctx.Response.Headers.ETag = doc.ETag;
            return doc.Text is null
                ? Results.Json(new { error = $"You have no {Path.GetFileName(doc.Path)} yet: the shipped one applies as is. PUT one with If-Match: {ConfigStore.MissingETag} to make it." },
                    Json, statusCode: StatusCodes.Status404NotFound)
                : Results.Text(doc.Text, "application/json; charset=utf-8");
        });

        app.MapGet("/api/config/{file}/shipped", (string file) =>
        {
            if (!ConfigStore.TryParseFile(file, out var f)) return UnknownFile(file);
            return api.Config.Shipped(f) is { } text
                ? Results.Text(text, "application/json; charset=utf-8")
                : Results.Json(new { error = "The app's defaults folder doesn't have it." }, Json, statusCode: StatusCodes.Status404NotFound);
        });

        app.MapPut("/api/config/{file}", async (string file, HttpContext ctx) =>
        {
            if (!ConfigStore.TryParseFile(file, out var f)) return UnknownFile(file);
            string text = await ReadBody(ctx);
            string? ifMatch = ctx.Request.Headers.IfMatch.FirstOrDefault();
            return SaveResult(api.Config.Write(f, text, ifMatch), ctx);
        });

        app.MapPost("/api/config/{file}/validate", async (string file, HttpContext ctx) =>
        {
            if (!ConfigStore.TryParseFile(file, out var f)) return UnknownFile(file);
            string? error = api.Config.Validate(f, await ReadBody(ctx), out var warnings);
            return Results.Json(new { valid = error is null, error, warnings }, Json);
        });

        app.MapPost("/api/reload", () => Results.Json(new { changed = api.Config.ReloadNow() }, Json));

        // --- Tool layout (shown, hidden, order) ---

        app.MapGet("/api/tools/layout", (HttpContext ctx) =>
        {
            ToolLayout layout;
            try { layout = api.Config.ReadToolLayout(); }
            catch (FormatException ex)
            {
                return Results.Json(new { error = $"tools.json can't be read ({ex.Message}). Fix it by hand, then reload." },
                    Json, statusCode: StatusCodes.Status409Conflict);
            }
            ctx.Response.Headers.ETag = layout.ETag;
            return Results.Json(new
            {
                etag = layout.ETag,
                order = layout.Order,
                tools = layout.Tools.Select(e => new {
                    id = e.Tool.Id,
                    label = e.Tool.Label,
                    unit = e.Tool.Unit,
                    hidden = e.Hidden,
                    source = e.Source,
                    layer = e.Tool.Layer == PadLayer.FlightDirector ? "fd" : null
                }),
            }, Json);
        });

        app.MapPut("/api/tools/layout", (LayoutRequest? body, HttpContext ctx) =>
        {
            if (body?.Hide is null || body.Order is null)
                return Results.Json(new { error = "Expected { \"hide\": [ids], \"order\": [ids] }." }, Json, statusCode: StatusCodes.Status400BadRequest);
            // From a phone or tablet the order may change, but not which tools are hidden: that's set on this computer.
            if (LocalOnly.IsFromNetwork(ctx))
            {
                var hidden = api.Config.ReadToolLayout().Tools.Where(e => e.Hidden).Select(e => e.Tool.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
                if (!hidden.SetEquals(body.Hide))
                    return Results.Json(new { error = "From another device you can reorder the tools, but show or hide them on the computer that runs CLIKSTP." },
                        Json, statusCode: StatusCodes.Status403Forbidden);
            }
            var result = api.Config.SaveToolLayout(body.Hide, body.Order, ctx.Request.Headers.IfMatch.FirstOrDefault());
            return SaveResult(result, ctx);
        });

        // --- Sound (the page's checkboxes, into settings.json's "audio") ---

        app.MapGet("/api/settings/audio", (HttpContext ctx) =>
        {
            string etag = api.Config.Read(ConfigFile.Settings).ETag;
            ctx.Response.Headers.ETag = etag;
            return Results.Json(AudioReply(AudioChoices.From(api.Config.Settings.Audio), etag), Json);
        });

        app.MapPut("/api/settings/audio", (AudioRequest? body, HttpContext ctx) =>
        {
            if (body?.Tones is not { } tones || body.SpeakTool is not { } tool || body.SpeakActive is not { } active || body.SpeakStandby is not { } standby)
                return Results.Json(new { error = "Expected { \"tones\", \"speakTool\", \"speakActive\", \"speakStandby\" }, each true or false." },
                    Json, statusCode: StatusCodes.Status400BadRequest);
            var choices = new AudioChoices(tones, tool, active, standby);
            var result = api.Config.SaveAudio(choices, ctx.Request.Headers.IfMatch.FirstOrDefault());
            if (result.Status != ConfigWriteStatus.Saved) return SaveResult(result, ctx);
            ctx.Response.Headers.ETag = result.ETag;
            return Results.Json(new { saved = true, audio = AudioReply(AudioChoices.From(api.Config.Settings.Audio), result.ETag) }, Json);
        });

        // --- Sims you fly (into settings.json's msfs.enabled and xplane.enabled) ---

        app.MapGet("/api/settings/sims", (HttpContext ctx) =>
        {
            string etag = api.Config.Read(ConfigFile.Settings).ETag;
            ctx.Response.Headers.ETag = etag;
            return Results.Json(SimsReply(SimChoices.From(api.Config.Settings), etag), Json);
        });

        app.MapPut("/api/settings/sims", (SimsRequest? body, HttpContext ctx) =>
        {
            if (body?.Msfs is not { } msfs || body.XPlane is not { } xplane)
                return Results.Json(new { error = "Expected { \"msfs\", \"xplane\" }, each true or false." }, Json, statusCode: StatusCodes.Status400BadRequest);
            if (!msfs && !xplane)
                return Results.Json(new { error = "Keep at least one sim on." }, Json, statusCode: StatusCodes.Status400BadRequest);
            var result = api.Config.SaveSims(new SimChoices(msfs, xplane), ctx.Request.Headers.IfMatch.FirstOrDefault());
            if (result.Status != ConfigWriteStatus.Saved) return SaveResult(result, ctx);
            ctx.Response.Headers.ETag = result.ETag;
            return Results.Json(new { saved = true, sims = SimsReply(SimChoices.From(api.Config.Settings), result.ETag) }, Json);
        });

        // --- Phones on this network (into settings.json's web.lan) ---

        app.MapGet("/api/settings/lan", (HttpContext ctx) =>
        {
            string etag = api.Config.Read(ConfigFile.Settings).ETag;
            ctx.Response.Headers.ETag = etag;
            return Results.Json(LanReply(api.Config.Settings.Web.Lan, ctx.Connection.LocalPort, etag), Json);
        });

        app.MapPut("/api/settings/lan", (LanRequest? body, HttpContext ctx) =>
        {
            if (body?.Enabled is not { } on)
                return Results.Json(new { error = "Expected { \"enabled\": true or false }." }, Json, statusCode: StatusCodes.Status400BadRequest);
            var result = api.Config.SaveLan(on, ctx.Request.Headers.IfMatch.FirstOrDefault());
            if (result.Status != ConfigWriteStatus.Saved) return SaveResult(result, ctx);
            ctx.Response.Headers.ETag = result.ETag;
            return Results.Json(new { saved = true, lan = LanReply(api.Config.Settings.Web.Lan, api.Config.Settings.Web.Port, result.ETag) }, Json);
        });

        // --- The tool editor ---

        app.MapGet("/api/editor", () => Results.Json(new
        {
            readouts = api.ReadoutNames,
            units = api.Config.Catalog.Families.Select(f => new
            {
                id = f.Id,
                label = f.Label,
                // What a unit tool's actions can say, filled from the aircraft's spelling of the unit.
                placeholders = new[] { "unit", "range" }
                    .Concat(f.Variants.SelectMany(v => v.Vars.Keys)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                spellings = f.Variants.Select(v => new { id = v.Id, unit = v.Unit, vars = v.Vars }),
            }),
            syntax = ActionSyntax,
        }, Json));

        app.MapGet("/api/tools/{id}", (string id, HttpContext ctx) =>
        {
            ToolLibrary.ToolSource? found;
            string etag;
            try { (found, etag) = api.Config.ReadTool(id); }
            catch (FormatException ex) { return Results.Json(new { error = $"tools.json can't be read ({ex.Message})." }, Json, statusCode: StatusCodes.Status409Conflict); }
            ctx.Response.Headers.ETag = etag;
            if (found is null) return Results.Json(new { error = $"No tool has the id \"{id}\"." }, Json, statusCode: StatusCodes.Status404NotFound);
            return Results.Json(new
            {
                etag,
                source = found.Source,
                tool = found.Json,
                shipped = found.Source == "changed" ? api.Config.ShippedTool(id) : null,
            }, Json);
        });

        app.MapPut("/api/tools/{id}", async (string id, HttpContext ctx) =>
        {
            JsonObject? tool;
            bool create;
            try
            {
                var body = JsonNode.Parse(await ReadBody(ctx)) as JsonObject;
                tool = body?["tool"] as JsonObject;
                create = body?["create"] is JsonValue c && c.TryGetValue<bool>(out var b) && b;
            }
            catch (JsonException ex) { return Results.Json(new { error = $"Invalid JSON: {ex.Message}" }, Json, statusCode: StatusCodes.Status400BadRequest); }
            if (tool is null) return Results.Json(new { error = "Expected { \"tool\": { ... }, \"create\": false }." }, Json, statusCode: StatusCodes.Status400BadRequest);
            if (!string.Equals((string?)tool["id"], id, StringComparison.OrdinalIgnoreCase))
                return Results.Json(new { error = "The tool's id must match the address (/api/tools/{id})." }, Json, statusCode: StatusCodes.Status400BadRequest);
            return SaveResult(api.Config.SaveTool((JsonObject)tool.DeepClone(), create, ctx.Request.Headers.IfMatch.FirstOrDefault()), ctx);
        });

        app.MapDelete("/api/tools/{id}", (string id, HttpContext ctx) =>
            SaveResult(api.Config.RemoveTool(id, ctx.Request.Headers.IfMatch.FirstOrDefault()), ctx));

        app.MapPost("/api/actions/check", (ActionRequest? body) => Results.Json(Check(api, body), Json));

        app.MapPost("/api/actions/try", (ActionRequest? body) =>
        {
            var check = Check(api, body);
            if (!check.Ok) return Results.Json(check, Json, statusCode: StatusCodes.Status400BadRequest);
            string? error = api.TryAction(body!.Action!, body.Unit);
            return error is null
                ? Results.Json(check, Json)
                : Results.Json(check with { Ok = false, Error = error }, Json, statusCode: StatusCodes.Status409Conflict);
        });

        // --- Learn mode ---

        app.MapGet("/api/learn", () => Results.Json(api.GetLearn(), Json));
        app.MapPost("/api/learn/start", () => Results.Json(api.StartLearning(), Json));
        app.MapPost("/api/learn/stop", () => { api.StopLearning(); return Results.Json(api.GetLearn(), Json); });
        app.MapPost("/api/learn/mute", (MuteRequest? body) =>
        {
            if (body?.Name is not { Length: > 0 } name || !Enum.TryParse<LearnSource>(body.Source, true, out var source))
                return Results.Json(new { error = "Expected { \"source\": \"input|lVar\", \"name\": \"...\" }." }, Json, statusCode: StatusCodes.Status400BadRequest);
            api.MuteLearned(source, name);
            return Results.Json(api.GetLearn(), Json);
        });

        // --- Explorer ---

        app.MapGet("/api/explore/inputs", () =>
        {
            var status = api.GetStatus();
            return Results.Json(new { connected = status.Sim.Connected, aircraft = status.Sim.Aircraft, inputs = api.Inputs() }, Json);
        });

        app.MapGet("/api/explore/lvars", async () =>
        {
            var (lvars, why) = await api.LVarsAsync();
            return Results.Json(new { available = lvars is not null, why, lvars = lvars ?? Array.Empty<SimLVar>() }, Json);
        });

        app.MapPost("/api/explore/read", async (ReadRequest? body) =>
        {
            var list = body?.Expressions;
            if (list is null || list.Count is 0 or > MaxReads || list.Any(e => string.IsNullOrWhiteSpace(e) || e.Length > 300 || e.IndexOfAny(new[] { '\n', '\r' }) >= 0))
                return Results.Json(new { error = $"Expected {{ \"expressions\": [ ... ] }}: 1 to {MaxReads}, one line each, up to 300 characters." },
                    Json, statusCode: StatusCodes.Status400BadRequest);
            return Results.Json(await api.ReadAsync(list), Json);
        });

        app.MapGet("/api/explore/commands", () =>
        {
            var commands = api.Commands();
            return Results.Json(new { connected = commands.Count > 0, commands }, Json);
        });

        app.MapGet("/api/explore/datarefs", () =>
        {
            var datarefs = api.Datarefs();
            return Results.Json(new { connected = datarefs.Count > 0, datarefs }, Json);
        });

        app.MapPost("/api/explore/datarefs/values", (DatarefsRequest? body) =>
        {
            var names = body?.Names;
            if (names is null || names.Count is 0 or > MaxDatarefReads || names.Any(n => string.IsNullOrWhiteSpace(n) || n.Length > 300 || n.IndexOfAny(new[] { '\n', '\r' }) >= 0))
                return Results.Json(new { error = $"Expected {{ \"names\": [ ... ] }}: 1 to {MaxDatarefReads} dataref names." },
                    Json, statusCode: StatusCodes.Status400BadRequest);
            return Results.Json(api.ReadDatarefs(names), Json);
        });

        // --- Stop and start (the tray does the same) ---

        app.MapPost("/api/app/stop", () => Results.Json(new { changed = api.SetRunning(false), running = false }, Json));
        app.MapPost("/api/app/start", () => Results.Json(new { changed = api.SetRunning(true), running = true }, Json));

        // --- Driving the controller ---

        app.MapPost("/api/tools/{id}/select", (string id) =>
            api.SelectTool(id)
                ? Results.Json(new { selected = id }, Json)
                : Results.Json(new { error = $"No tool \"{id}\" is offered right now (GET /api/status lists them)." },
                    Json, statusCode: StatusCodes.Status404NotFound));

        app.MapPost("/api/input", (InputRequest? body) =>
        {
            if (body is null || !Enum.TryParse<PadControl>(body.Control, true, out var control) || !Enum.IsDefined(control)
                || !TryKinds(body.Action, out var kinds) || body.Count is < 1 or > 50)
                return Results.Json(new { error = "Expected { \"control\": \"left|right|big\", \"action\": \"cw|ccw|press|release|click\", \"count\": 1..50 }." },
                    Json, statusCode: StatusCodes.Status400BadRequest);
            foreach (var k in kinds) api.Input(control, k, k is InputKind.Cw or InputKind.Ccw ? body.Count ?? 1 : 1);
            return Results.Json(new { ok = true }, Json);
        });

        app.MapPost("/api/layer", (LayerRequest? body) =>
        {
            PadLayer? layer = body?.Layer?.ToLowerInvariant() switch { "normal" => PadLayer.Normal, "fd" => PadLayer.FlightDirector, _ => null };
            if (layer is not { } l)
            {
                return Results.Json(new { error = "Expected { \"layer\": \"normal\" | \"fd\" }." }, Json, statusCode: StatusCodes.Status400BadRequest);
            }
            api.SetLayer(l);
            return Results.Json(new { ok = true }, Json);
        });

        app.MapPost("/api/keys/{n:int}", async (int n, HttpContext ctx) =>
        {
            // The body is optional: none means a click.
            string action = "click";
            string body = await ReadBody(ctx);
            if (!string.IsNullOrWhiteSpace(body))
            {
                try { action = JsonSerializer.Deserialize<KeyRequest>(body, Json)?.Action?.ToLowerInvariant() ?? "click"; }
                catch (JsonException) { action = "?"; }
            }
            if (n is < 1 or > 16 || action is not ("click" or "press" or "release"))
                return Results.Json(new { error = "Keys are 1..16; the body, if any, is { \"action\": \"click\" | \"press\" | \"release\" }." },
                    Json, statusCode: StatusCodes.Status400BadRequest);
            if (action != "release") api.Key(n, true);
            if (action != "press") api.Key(n, false);
            return Results.Json(new { ok = true }, Json);
        });

        app.MapFallback("/api/{**rest}", () =>
            Results.Json(new { error = "No such endpoint. GET /api lists them." }, Json, statusCode: StatusCodes.Status404NotFound));

        // --- The status page ---

        app.MapGet("/", (HttpContext ctx) => Page(ctx, "index.html"));
        app.MapGet("/explore", (HttpContext ctx) => Page(ctx, "explore.html"));
        // The compact view the MSFS toolbar panel shows in its frame (the status page in panel mode).
        app.MapGet("/panel", (HttpContext ctx) => Page(ctx, "index.html"));
        app.MapGet("/ui/{name}", (string name, HttpContext ctx) => Page(ctx, name));
    }

    // The page's files are embedded in this assembly (wwwroot), so there's nothing to install beside the exe.
    private static IResult Page(HttpContext ctx, string name)
    {
        string? type = Path.GetExtension(name).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".svg" => "image/svg+xml",
            ".png" => "image/png",   // ping.png: how the MSFS panel checks the app is up (an image needs no CORS)
            _ => null,
        };
        var stream = type is null ? null : typeof(ApiServer).Assembly.GetManifestResourceStream("ui/" + name);
        if (stream is null) return Results.NotFound();

        var h = ctx.Response.Headers;
        // Only this server's own scripts and styles, and calls back to it. Framing: only by these pages and by MSFS's
        // in-game panels (coui://), which show /panel in a frame.
        h.ContentSecurityPolicy = "default-src 'self'; connect-src 'self' ws: wss:; img-src 'self' data:; frame-ancestors 'self' coui:";
        h.XContentTypeOptions = "nosniff";
        h.CacheControl = "no-cache";
        return Results.Stream(stream, type);
    }

    private static object AudioReply(AudioChoices c, string etag) => new
    {
        tones = c.Tones,
        speakTool = c.SpeakTool,
        speakActive = c.SpeakActive,
        speakStandby = c.SpeakStandby,
        muted = c.Muted,
        etag,
    };

    private static object LanReply(bool on, int port, string etag) => new
    {
        enabled = on,
        addresses = LanAddresses.List().Select(ip => $"http://{ip}:{port}/").ToArray(),
        etag,
    };

    private static object SimsReply(SimChoices c, string etag) => new { msfs = c.Msfs, xplane = c.XPlane, etag };

    private static IResult SaveResult(ConfigWriteResult result, HttpContext ctx)
    {
        ctx.Response.Headers.ETag = result.ETag;
        return result.Status switch
        {
            ConfigWriteStatus.Saved => Results.Json(new { saved = true, etag = result.ETag, warnings = result.Warnings }, Json),
            ConfigWriteStatus.Conflict => Results.Json(new { saved = false, etag = result.ETag, error = result.Error },
                Json, statusCode: StatusCodes.Status412PreconditionFailed),
            _ => Results.Json(new { saved = false, etag = result.ETag, error = result.Error },
                Json, statusCode: StatusCodes.Status400BadRequest),
        };
    }

    // The next event, or null after a quiet spell (time for a heartbeat); has = false when the stream has ended.
    private static async Task<(bool Has, ServerEvent? Event)> Next(EventHub.Subscription sub, CancellationToken cancel)
    {
        if (sub.Reader.TryRead(out var ready)) return (true, ready);
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        quiet.CancelAfter(Heartbeat);
        try
        {
            if (!await sub.Reader.WaitToReadAsync(quiet.Token)) return (false, null);
            return sub.Reader.TryRead(out var e) ? (true, e) : (true, null);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return (true, null); }
    }

    // Reads (and ignores) what the client sends, until it closes; then signals the sender to stop.
    private static async Task DrainAsync(WebSocket socket, CancellationTokenSource closed, CancellationToken aborted)
    {
        var buffer = new byte[1024];
        try
        {
            while (socket.State is WebSocketState.Open or WebSocketState.CloseSent)
            {
                var r = await socket.ReceiveAsync(buffer, aborted);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException) { }
        try { closed.Cancel(); } catch (ObjectDisposedException) { }
    }

    private static bool TryKinds(string? action, out InputKind[] kinds)
    {
        kinds = (action ?? "").ToLowerInvariant() switch
        {
            "cw" => new[] { InputKind.Cw },
            "ccw" => new[] { InputKind.Ccw },
            "press" => new[] { InputKind.Press },
            "release" => new[] { InputKind.Release },
            "click" => new[] { InputKind.Press, InputKind.Release },
            _ => Array.Empty<InputKind>(),
        };
        return kinds.Length > 0;
    }

    private static async Task<string> ReadBody(HttpContext ctx)
    {
        using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(ctx.RequestAborted);
    }

    private static IResult UnknownFile(string file) =>
        Results.Json(new { error = $"\"{file}\" isn't a config file: use settings, tools or avionics." },
            Json, statusCode: StatusCodes.Status404NotFound);

    private sealed record InputRequest(string? Control, string? Action, int? Count);

    private sealed record KeyRequest(string? Action);

    private sealed record LayoutRequest(List<string>? Hide, List<string>? Order);
    private sealed record AudioRequest(bool? Tones, bool? SpeakTool, bool? SpeakActive, bool? SpeakStandby);

    private sealed record SimsRequest(bool? Msfs, bool? XPlane);

    private sealed record LayerRequest(string? Layer);

    private sealed record LanRequest(bool? Enabled);

    private sealed record ActionRequest(string? Action, string? Unit);

    private sealed record ReadRequest(List<string>? Expressions);

    /// <summary>Most expressions one read takes (each is a round trip to the sim).</summary>
    public const int MaxReads = 20;

    /// <summary>Datarefs read in one Explorer request (the rows on screen).</summary>
    public const int MaxDatarefReads = 300;

    private sealed record MuteRequest(string? Source, string? Name);
    private sealed record DatarefsRequest(List<string>? Names);

    /// <summary>What /api/actions/check says about one action string.</summary>
    /// <param name="Placeholders">The {names} it uses, filled from the unit when the tool runs.</param>
    public sealed record ActionCheck(bool Ok, string? Error, string? Kind, bool NeedsBridge, IReadOnlyList<string> Placeholders);

    // Parses with stand-ins for the placeholders a unit fills, so "input:{unit}_CRSR=1" checks out.
    private static ActionCheck Check(IAppApi api, ActionRequest? body)
    {
        string text = (body?.Action ?? "").Trim();
        if (text.Length == 0) return new ActionCheck(false, "Write an action, e.g. event:COM_STBY_RADIO_SWAP.", null, false, Array.Empty<string>());
        var placeholders = ToolConfigLoader.Placeholders(text).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (placeholders.Count > 0)
        {
            var unit = string.IsNullOrWhiteSpace(body?.Unit) ? null
                : api.Config.Catalog.Families.FirstOrDefault(f => f.Id.Equals(body!.Unit, StringComparison.OrdinalIgnoreCase));
            if (unit is null)
                return new ActionCheck(false, $"{{{placeholders[0]}}} only works in a tool with a unit, which fills it in.", null, false, placeholders);
            var known = new[] { "unit", "range" }.Concat(unit.Variants.SelectMany(v => v.Vars.Keys)).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (placeholders.FirstOrDefault(p => !known.Contains(p)) is { } bad)
                return new ActionCheck(false, $"The {unit.Label} doesn't fill {{{bad}}}. It fills: {string.Join(", ", known.Select(k => "{" + k + "}"))}.", null, false, placeholders);
            text = System.Text.RegularExpressions.Regex.Replace(text, @"\{(\w+)\}", "X");
        }
        try
        {
            var spec = ActionSpec.Parse(text);
            return new ActionCheck(true, null, JsonNamingPolicy.CamelCase.ConvertName(spec.Kind.ToString()), spec.NeedsBridge, placeholders);
        }
        catch (FormatException ex) { return new ActionCheck(false, ex.Message, null, false, placeholders); }
    }

    /// <summary>The action forms, for the editor's help.</summary>
    private static readonly object[] ActionSyntax =
    {
        new { form = "event:NAME", example = "event:COM_STBY_RADIO_SWAP", meaning = "Fire a sim event (K: event).", bridge = false },
        new { form = "event:NAME@value", example = "event:SOME_EVENT@1", meaning = "...with a value.", bridge = false },
        new { form = "input:NAME=value", example = "input:AS530_GPS_INNER=1", meaning = "Set an input event (B: variable) the aircraft exposes.", bridge = false },
        new { form = "step:NAME=amount[:min:max]", example = "step:LIGHTING_CABIN_LIGHT_INTENSITY=0.05", meaning = "Nudge an input event's level, within 0..1 or the range given.", bridge = false },
        new { form = "lvar:NAME=value", example = "lvar:A2A_G5_1_BRIGHTNESS=0.5", meaning = "Set an L-var.", bridge = true },
        new { form = "lvar-step:NAME=amount[:min:max]", example = "lvar-step:CABIN_LIGHT=5:0:100", meaning = "Nudge an L-var within a range.", bridge = true },
        new { form = "hvar:NAME", example = "hvar:GTN750_KnobLargeInc", meaning = "Fire an H-event.", bridge = true },
        new { form = "bvar:NAME", example = "bvar:AS5_a2amod_1_Knob_Button_Push", meaning = "Call a B: event binding.", bridge = true },
        new { form = "calc:CODE", example = "calc:(L:SWITCH) ! (>L:SWITCH)", meaning = "Run calculator code (RPN).", bridge = true },
        new { form = "page:next", example = "page:next", meaning = "The tool's next page (pad only).", bridge = false },
    };
}
