using System.Net;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Learn;
using Clikstp.Web;

// Tests for the local web API (Clikstp.Web) and the config editing it sits on (ConfigStore.Write): a real server on a
// free 127.0.0.1 port, with a fake app behind it and a throwaway config folder seeded from the shipped defaults.
// Exit code 0 = all passed.

int failures = 0, checks = 0;

void Check(bool ok, string name)
{
    checks++;
    if (!ok) { failures++; Console.WriteLine($"  FAIL  {name}"); }
}

string root = Path.Combine(Path.GetTempPath(), "clikstp-web-tests-" + Guid.NewGuid().ToString("N")[..8]);
var paths = new ConfigPaths(root, Path.Combine(AppContext.BaseDirectory, "defaults"));
var store = new ConfigStore(paths);
store.Load();
var app = new FakeApp(store);

await using var server = await ApiServer.StartAsync(app, 0);
int port = server.Address.Port;
using var http = new HttpClient { BaseAddress = server.Address, Timeout = TimeSpan.FromSeconds(10) };

async Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> Send(HttpMethod method, string path,
    string? body = null, Action<HttpRequestMessage>? setUp = null)
{
    using var request = new HttpRequestMessage(method, path);
    if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
    setUp?.Invoke(request);
    var response = await http.SendAsync(request);
    return (response.StatusCode, await response.Content.ReadAsStringAsync(), response);
}

Task<(HttpStatusCode Status, string Body, HttpResponseMessage Response)> Get(string path, Action<HttpRequestMessage>? setUp = null) =>
    Send(HttpMethod.Get, path, null, setUp);

static JsonNode? J(string body) { try { return JsonNode.Parse(body); } catch (JsonException) { return null; } }
static string? Header(HttpResponseMessage r, string name) =>
    r.Headers.TryGetValues(name, out var v) ? v.First() : r.Content.Headers.TryGetValues(name, out var c) ? c.First() : null;

try
{
    Console.WriteLine("Status and discovery");
    {
        var (status, body, _) = await Get("api/status");
        var j = J(body);
        Check(status == HttpStatusCode.OK, "GET /api/status answers");
        Check(j?["sim"]?["name"]?.GetValue<string>() == "Fake Sim" && j["sim"]!["connected"]!.GetValue<bool>(), "status carries the sim");
        Check(j?["tool"]?["id"]?.GetValue<string>() == "com1" && j["tool"]!["readout"]!.GetValue<string>() == "121.500 / 118.000", "status carries the selected tool and its readout");
        Check(j?["tools"]?.AsArray().Count == 3 && j["tools"]![2]!["available"]!.GetValue<bool>() == false, "status lists every tool with whether it's offered");
        Check(j?["units"]?[0]?["keys"]?.GetValue<bool>() == true && j["units"]![0]!["variant"]!.GetValue<string>() == "wt", "status lists the avionics units");
        Check(j?["app"]?["configDir"]?.GetValue<string>() == paths.Root, "status says where the config lives");
        Check(j?["app"]?["msfs"]?.GetValue<bool>() == true, "status says whether this build can drive MSFS");
        Check(j?["app"]?["simConnectMissing"]?.GetValue<bool>() == false, "and whether MSFS waits for the SDK's SimConnect");

        var index = await Get("api");
        Check(index.Status == HttpStatusCode.OK && index.Body.Contains("/api/events"), "GET /api lists the endpoints");

        var log = await Get("api/log");
        Check(log.Status == HttpStatusCode.OK && J(log.Body)?[0]?["text"]?.GetValue<string>() == "Fake: hello", "GET /api/log returns the recent lines");

        var missing = await Get("api/nothing-here");
        Check(missing.Status == HttpStatusCode.NotFound && J(missing.Body)?["error"] is not null, "an unknown endpoint is a JSON 404");
    }

    Console.WriteLine("Local only");
    {
        var rebound = await Get("api/status", r => r.Headers.Host = "evil.example");
        Check(rebound.Status == HttpStatusCode.Forbidden, "a request addressed to another host name is refused (DNS rebinding)");
        Check((await Get("api/status", r => r.Headers.Host = $"localhost:{port}")).Status == HttpStatusCode.OK, "Host: localhost is fine");

        var site = await Get("api/status", r => r.Headers.Add("Origin", "https://evil.example"));
        Check(site.Status == HttpStatusCode.Forbidden && Header(site.Response, "Access-Control-Allow-Origin") is null,
            "a request from another web site is refused, with no CORS headers");
        var put = await Send(HttpMethod.Put, "api/config/settings", "{}", r => r.Headers.Add("Origin", "https://evil.example"));
        Check(put.Status == HttpStatusCode.Forbidden, "another web site can't save config");
        var nullOrigin = await Get("api/status", r => r.Headers.Add("Origin", "null"));
        Check(nullOrigin.Status == HttpStatusCode.Forbidden, "Origin: null (a file:// page) is refused");

        var panel = await Get("api/status", r => r.Headers.Add("Origin", "coui://html_ui"));
        Check(panel.Status == HttpStatusCode.OK && Header(panel.Response, "Access-Control-Allow-Origin") == "coui://html_ui",
            "an MSFS panel (coui://) is allowed, with CORS headers");
        Check(Header(panel.Response, "Access-Control-Expose-Headers") == "ETag", "CORS exposes the ETag to panels");

        var own = await Get("api/status", r => r.Headers.Add("Origin", $"http://127.0.0.1:{port}"));
        Check(own.Status == HttpStatusCode.OK, "a page served from the API's own address is allowed");
        var otherPort = await Get("api/status", r => r.Headers.Add("Origin", $"http://localhost:{port + 1}"));
        Check(otherPort.Status == HttpStatusCode.Forbidden, "a page on another localhost port is refused unless listed");

        var preflight = await Send(HttpMethod.Options, "api/config/settings", null, r =>
        {
            r.Headers.Add("Origin", "coui://html_ui");
            r.Headers.Add("Access-Control-Request-Method", "PUT");
            r.Headers.Add("Access-Control-Request-Headers", "content-type, if-match");
        });
        Check(preflight.Status == HttpStatusCode.NoContent
              && Header(preflight.Response, "Access-Control-Allow-Methods")?.Contains("PUT") == true
              && Header(preflight.Response, "Access-Control-Allow-Headers")?.Contains("If-Match") == true,
            "a panel's preflight for PUT with If-Match is answered");
    }

    Console.WriteLine("Config: settings");
    {
        var (status, text, response) = await Get("api/config/settings");
        string? etag = response.Headers.ETag?.Tag;
        Check(status == HttpStatusCode.OK && text == File.ReadAllText(paths.SettingsFile), "GET returns the file's text, comments and all");
        Check(etag == ConfigStore.ETagOf(text), "GET sends the file's ETag");
        var head = await Send(HttpMethod.Head, "api/config/settings");
        Check(head.Status == HttpStatusCode.OK && head.Response.Headers.ETag?.Tag == etag && head.Body.Length == 0, "HEAD sends just the ETag");

        string bad = text.Replace("\"voiceRate\": 1", "\"voiceRate\": 99");
        var rejected = await Send(HttpMethod.Put, "api/config/settings", bad, r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(rejected.Status == HttpStatusCode.BadRequest && J(rejected.Body)?["error"]?.GetValue<string>().Contains("voiceRate") == true,
            "an invalid edit is refused with the reason");
        Check(File.ReadAllText(paths.SettingsFile) == text, "a refused edit leaves the file alone");

        var broken = await Send(HttpMethod.Put, "api/config/settings", "{ \"schema\": 1, ", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(broken.Status == HttpStatusCode.BadRequest && J(broken.Body)?["error"]?.GetValue<string>().Contains("JSON") == true, "broken JSON is refused");

        string good = text.Replace("\"voiceRate\": 1", "\"voiceRate\": 3");
        var stale = await Send(HttpMethod.Put, "api/config/settings", good, r => r.Headers.TryAddWithoutValidation("If-Match", "\"0123456789abcdef\""));
        Check(stale.Status == HttpStatusCode.PreconditionFailed && J(stale.Body)?["etag"]?.GetValue<string>() == etag,
            "a save based on an old read is refused (412) with the current ETag");

        AppSettings? applied = null;
        store.SettingsChanged += s => applied = s;
        var saved = await Send(HttpMethod.Put, "api/config/settings", good, r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(saved.Status == HttpStatusCode.OK && J(saved.Body)?["saved"]?.GetValue<bool>() == true, "a valid save with the right ETag succeeds");
        Check(File.ReadAllText(paths.SettingsFile) == good, "the file now holds exactly what was sent (comments kept)");
        Check(store.Settings.Audio.VoiceRate == 3 && applied?.Audio.VoiceRate == 3, "the save applies right away, as a hand edit would");
        Check(saved.Response.Headers.ETag?.Tag == ConfigStore.ETagOf(good), "the reply carries the new ETag");
        Check(saved.Body.Contains("\"etag\":\"\\\"") && !saved.Body.Contains("\\u0022"), "JSON replies don't escape quotes as \\u0022");
        Check(!File.Exists(paths.SettingsFile + ".saving"), "no temporary file is left behind");

        var unconditional = await Send(HttpMethod.Put, "api/config/settings", good.Replace("\"voiceRate\": 3", "\"voiceRate\": 2"));
        Check(unconditional.Status == HttpStatusCode.OK && store.Settings.Audio.VoiceRate == 2, "a save without If-Match overwrites");

        // Extra origins are read live from settings.
        string withOrigin = File.ReadAllText(paths.SettingsFile).Replace("\"allowedOrigins\": []", "\"allowedOrigins\": [ \"http://localhost:5173\" ]");
        Check(withOrigin.Contains("5173"), "(the settings template has web.allowedOrigins)");
        await Send(HttpMethod.Put, "api/config/settings", withOrigin);
        var dev = await Get("api/status", r => r.Headers.Add("Origin", "http://localhost:5173"));
        Check(dev.Status == HttpStatusCode.OK, "an origin listed in web.allowedOrigins is allowed, without a restart");

        string badOrigin = withOrigin.Replace("http://localhost:5173", "http://localhost:5173/app");
        var refused = await Send(HttpMethod.Put, "api/config/settings", badOrigin);
        Check(refused.Status == HttpStatusCode.BadRequest && J(refused.Body)?["error"]?.GetValue<string>().Contains("allowedOrigins") == true,
            "an allowed origin with a path is refused");
        string badPort = withOrigin.Replace("\"port\": 8780", "\"port\": 80");
        Check((await Send(HttpMethod.Put, "api/config/settings", badPort)).Status == HttpStatusCode.BadRequest, "a privileged port is refused");
    }

    Console.WriteLine("Config: tools and avionics");
    {
        var shipped = await Get("api/config/tools/shipped");
        Check(shipped.Status == HttpStatusCode.OK && shipped.Body.Contains("\"com1\""), "GET .../shipped returns the shipped tools");
        Check((await Get("api/config/avionics/shipped")).Body.Contains("gns530"), "and the shipped avionics catalog");

        Check(store.Tools.Tools.Any(t => t.Id == "nav2"), "(nav2 is offered before the edit)");
        var full = await Send(HttpMethod.Put, "api/config/tools", shipped.Body);
        Check(full.Status == HttpStatusCode.BadRequest && J(full.Body)?["error"]?.GetValue<string>().Contains("extends") == true,
            "a full tools list (not an overlay) is refused");

        var hide = await Send(HttpMethod.Put, "api/config/tools", """{ "extends": "shipped", "hide": [ "nav2", "no-such-tool" ] }""");
        var hj = J(hide.Body);
        Check(hide.Status == HttpStatusCode.OK && !store.Tools.Tools.Any(t => t.Id == "nav2"), "hiding a tool applies right away");
        Check(hj?["warnings"]?.AsArray().Any(w => w!.GetValue<string>().Contains("no-such-tool")) == true, "a hidden id no tool has comes back as a warning");

        var badTool = await Send(HttpMethod.Put, "api/config/tools",
            """{ "extends": "shipped", "tools": [ { "id": "x", "label": "X", "left": { "cw": "bogus:thing" } } ] }""");
        Check(badTool.Status == HttpStatusCode.BadRequest && store.Tools.Tools.Any(t => t.Id == "com1"), "a tool with a bad action is refused, the old tools stay");

        var none = await Get("api/config/avionics");
        Check(none.Status == HttpStatusCode.NotFound && none.Response.Headers.ETag?.Tag == ConfigStore.MissingETag,
            "no avionics.json yet: 404 with the 'none' ETag");
        string overlay = """{ "families": { "gns530": { "label": "GNS 530", "variants": [ { "id": "mine", "detect": "MY_530_GPS_INNER", "unit": "MY530" } ] } } }""";
        var created = await Send(HttpMethod.Put, "api/config/avionics", overlay, r => r.Headers.TryAddWithoutValidation("If-Match", ConfigStore.MissingETag));
        Check(created.Status == HttpStatusCode.OK && File.Exists(paths.AvionicsFile), "PUT with If-Match: \"none\" creates it");
        Check(store.Catalog.Families.First(f => f.Id == "gns530").Variants.Any(v => v.Id == "mine"), "the new spelling is in the catalog right away");
        var again = await Send(HttpMethod.Put, "api/config/avionics", overlay, r => r.Headers.TryAddWithoutValidation("If-Match", ConfigStore.MissingETag));
        Check(again.Status == HttpStatusCode.PreconditionFailed, "a second create (the file exists now) is refused");

        var valid = await Send(HttpMethod.Post, "api/config/tools/validate", """{ "extends": "shipped" """);
        Check(valid.Status == HttpStatusCode.OK && J(valid.Body)?["valid"]?.GetValue<bool>() == false, "validate reports a problem without saving");
        var ok = await Send(HttpMethod.Post, "api/config/tools/validate", """{ "extends": "shipped", "hide": [ "xpdr" ] }""");
        Check(J(ok.Body)?["valid"]?.GetValue<bool>() == true && store.Tools.Tools.Any(t => t.Id == "xpdr"), "validate says yes and changes nothing");

        Check((await Get("api/config/bogus")).Status == HttpStatusCode.NotFound, "an unknown config file is a 404");
        Check((await Get("api/config/0")).Status == HttpStatusCode.NotFound, "a number isn't a config file");

        var unchanged = await Send(HttpMethod.Post, "api/reload");
        Check(unchanged.Status == HttpStatusCode.OK && J(unchanged.Body)?["changed"]?.GetValue<bool>() == false, "reload with nothing new says so");
        File.WriteAllText(paths.ToolsFile, """{ "extends": "shipped", "hide": [ "com2" ] }""");
        var changed = await Send(HttpMethod.Post, "api/reload");
        Check(J(changed.Body)?["changed"]?.GetValue<bool>() == true && !store.Tools.Tools.Any(t => t.Id == "com2"), "reload picks up a hand edit at once");
    }

    Console.WriteLine("Tool layout");
    {
        // tools.json is { "extends": "shipped", "hide": [ "com2" ] } from the reload check above.
        var (status, body, response) = await Get("api/tools/layout");
        var j = J(body);
        var tools = j?["tools"]?.AsArray();
        Check(status == HttpStatusCode.OK && tools?.Count == store.Tools.Tools.Count + 1, "the layout lists every tool, hidden ones included");
        Check(tools?.Any(t => t!["id"]!.GetValue<string>() == "com2" && t["hidden"]!.GetValue<bool>()) == true, "a hidden tool is marked hidden");
        Check(tools?[0]?["source"]?.GetValue<string>() == "shipped" && j?["order"]?.AsArray().Count == 0, "sources and the (empty) pinned order come back");
        Check(response.Headers.ETag?.Tag == ConfigStore.ETagOf(File.ReadAllText(paths.ToolsFile)), "the layout carries tools.json's ETag");
        Check(tools?.Any(t => t!["id"]!.GetValue<string>() == "fd-hdg" && t["layer"]?.GetValue<string>() == "fd") == true
              && tools.Single(t => t!["id"]!.GetValue<string>() == "com1")!["layer"] is null,
            "FD-layer tools are marked layer: fd (the page groups them), the others aren't");
        string etag = response.Headers.ETag!.Tag;

        string commented = """
            {
              // my notes about the pad
              "extends": "shipped",
              "hide": [ "com2" ], /* hidden while I fly VFR */
              "tools": [ { "id": "mine", "label": "Mine", "left": { "cw": "event:COM_RADIO_WHOLE_INC" } } ]
            }
            """;
        File.WriteAllText(paths.ToolsFile, commented);
        store.ReloadNow();
        etag = ConfigStore.ETagOf(commented);

        var all = (await Get("api/tools/layout")).Body;
        var ids = J(all)!["tools"]!.AsArray().Select(t => t!["id"]!.GetValue<string>()).ToList();
        Check(J(all)!["tools"]!.AsArray().Any(t => t!["id"]!.GetValue<string>() == "mine" && t["source"]!.GetValue<string>() == "yours"), "your own tool is marked yours");

        var order = new List<string>(ids);
        order.Remove("nav1");
        order.Insert(0, "nav1");
        var save = await Send(HttpMethod.Put, "api/tools/layout",
            JsonSerializer.Serialize(new { hide = new[] { "xpdr" }, order }), r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        string after = File.ReadAllText(paths.ToolsFile);
        Check(save.Status == HttpStatusCode.OK, "a layout save with the right ETag succeeds");
        Check(after.Contains("// my notes about the pad") && after.Contains("/* hidden while I fly VFR */") && after.Contains("\"id\": \"mine\""),
            "the save keeps comments and your own tools");
        Check(after.Contains("\"hide\": [ \"xpdr\" ]") && !after.Contains("\"com2\" ]"), "the hide list is replaced");
        Check(store.Tools.Tools[0].Id == "nav1" && !store.Tools.Tools.Any(t => t.Id == "xpdr") && store.Tools.Tools.Any(t => t.Id == "com2"),
            "the new order and hidden set apply right away");
        Check(J((await Get("api/tools/layout")).Body)!["order"]!.AsArray().Count == order.Count, "the pinned order comes back");

        var stale = await Send(HttpMethod.Put, "api/tools/layout", """{ "hide": [], "order": [] }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(stale.Status == HttpStatusCode.PreconditionFailed, "a layout save from an old read is refused (412)");
        Check((await Send(HttpMethod.Put, "api/tools/layout", """{ "hide": [] }""")).Status == HttpStatusCode.BadRequest, "a layout without an order is refused");

        var reset = await Send(HttpMethod.Put, "api/tools/layout", """{ "hide": [], "order": [] }""");
        Check(reset.Status == HttpStatusCode.OK && store.Tools.Tools[0].Id == "com1" && File.ReadAllText(paths.ToolsFile).Contains("\"order\": []"),
            "an empty order goes back to the shipped order");

        // WithLayout on its own
        string bare = "{ \"extends\": \"shipped\" }";
        string added = ToolLibrary.WithLayout(bare, new[] { "a" }, new[] { "b", "c" });
        Check(ToolLibrary.IsOverlay(added) && added.Contains("\"hide\": [ \"a\" ]") && added.Contains("\"order\": [ \"b\", \"c\" ]"),
            "missing hide and order lists are added");
        Check(ToolLibrary.Order(added).SequenceEqual(new[] { "b", "c" }), "and read back");
        string quoted = ToolLibrary.WithLayout(bare, new[] { "say \"hi\"" }, Array.Empty<string>());
        Check(quoted.Contains("\"say \\u0022hi\\u0022\"") || quoted.Contains("\"say \\\"hi\\\"\""), "ids are escaped as JSON strings");
        string trailing = ToolLibrary.WithLayout("{ \"extends\": \"shipped\", \"Hide\": [ \"x\", ], }", new[] { "y" }, Array.Empty<string>());
        Check(trailing.Contains("\"Hide\": [ \"y\" ]") && !trailing.Contains("\"x\""), "an existing list is found whatever its case, trailing commas and all");
        bool threw = false;
        try { ToolLibrary.WithLayout("[ 1, 2 ]", Array.Empty<string>(), Array.Empty<string>()); } catch (FormatException) { threw = true; }
        Check(threw, "a tools.json that isn't an object is refused");
        string utf = ToolLibrary.WithLayout("{ \"extends\": \"shipped\", // café ✈\n \"hide\": [] }", new[] { "z" }, Array.Empty<string>());
        Check(utf.Contains("café ✈") && utf.Contains("\"hide\": [ \"z\" ]"), "non-ASCII text before a list survives");
    }

    Console.WriteLine("Sound settings");
    {
        string commented = """
            {
              // my settings
              "audio": {
                "enabled": false,      // quiet while I test
                "tones": true,
                "speakReadouts": true  // the older switch: both frequencies
              },
              "web": { "enabled": true } /* keep this */
            }
            """;
        File.WriteAllText(paths.SettingsFile, commented);
        store.ReloadNow();

        var (status, body, response) = await Get("api/settings/audio");
        var j = J(body);
        Check(status == HttpStatusCode.OK && j?["muted"]?.GetValue<bool>() == true && j["tones"]?.GetValue<bool>() == false,
            "\"enabled\": false reads as Mute");
        Check(response.Headers.ETag?.Tag == ConfigStore.ETagOf(commented), "it carries settings.json's ETag");
        string etag = response.Headers.ETag!.Tag;

        var save = await Send(HttpMethod.Put, "api/settings/audio",
            """{ "tones": true, "speakTool": false, "speakActive": true, "speakStandby": false }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        string after = File.ReadAllText(paths.SettingsFile);
        var a = store.Settings.Audio;
        Check(save.Status == HttpStatusCode.OK && J(save.Body)?["audio"]?["speakActive"]?.GetValue<bool>() == true, "a save with the right ETag succeeds and says what's on now");
        Check(after.Contains("// my settings") && after.Contains("// quiet while I test") && after.Contains("/* keep this */") && after.Contains("\"speakReadouts\": true"),
            "the save keeps the comments and the other settings");
        Check(after.Contains("\"enabled\": true") && after.Contains("\"speech\": false") && after.Contains("\"speakActive\": true") && after.Contains("\"speakStandby\": false"),
            "the four choices are written, and turning one on lifts \"enabled\": false");
        Check(a.Enabled && a.Tones && !a.Speech && a.SpeaksActive && !a.SpeaksStandby, "they apply right away (and win over the older speakReadouts)");

        var stale = await Send(HttpMethod.Put, "api/settings/audio",
            """{ "tones": false, "speakTool": false, "speakActive": false, "speakStandby": false }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(stale.Status == HttpStatusCode.PreconditionFailed, "a save from an old read is refused (412)");
        Check((await Send(HttpMethod.Put, "api/settings/audio", """{ "tones": true }""")).Status == HttpStatusCode.BadRequest, "all four are needed");

        var mute = await Send(HttpMethod.Put, "api/settings/audio", """{ "tones": false, "speakTool": false, "speakActive": false, "speakStandby": false }""");
        Check(mute.Status == HttpStatusCode.OK && J(mute.Body)?["audio"]?["muted"]?.GetValue<bool>() == true, "all four off is Mute");

        // A file with no audio section gets one; the shipped settings go back for the checks below.
        string noAudio = SettingsText.WithAudio("{ \"web\": { } }", new AudioChoices(true, true, false, false));
        var parsed = SettingsLoader.Parse(noAudio).Audio;
        Check(noAudio.StartsWith("{\n  \"audio\": {") && parsed.Tones && parsed.Speech && !parsed.SpeaksActive, "a missing audio section is added");
        File.WriteAllText(paths.SettingsFile, File.ReadAllText(paths.DefaultSettingsFile));
        store.ReloadNow();
        Check(AudioChoices.From(store.Settings.Audio) == new AudioChoices(true, true, false, false), "shipped: tone and tool name on, frequencies off");
    }

    Console.WriteLine("Sims you fly");
    {
        Check(SimChoices.From(store.Settings) == new SimChoices(true, true), "shipped: both sims on");
        Check(SettingsLoader.Parse(File.ReadAllText(paths.DefaultSettingsFile)).Msfs.Enabled, "the shipped settings.json has msfs.enabled");
        string commented = """
            {
              // my settings
              "xplane": { "enabled": true, "port": 8087 /* custom */ }
            }
            """;
        File.WriteAllText(paths.SettingsFile, commented);
        store.ReloadNow();

        var (status, body, response) = await Get("api/settings/sims");
        var j = J(body);
        Check(status == HttpStatusCode.OK && j?["msfs"]?.GetValue<bool>() == true && j["xplane"]?.GetValue<bool>() == true, "no msfs section reads as MSFS on");
        string etag = response.Headers.ETag!.Tag;

        var save = await Send(HttpMethod.Put, "api/settings/sims", """{ "msfs": true, "xplane": false }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        string after = File.ReadAllText(paths.SettingsFile);
        Check(save.Status == HttpStatusCode.OK && J(save.Body)?["sims"]?["xplane"]?.GetValue<bool>() == false, "a save with the right ETag succeeds and says what's on now");
        Check(after.Contains("// my settings") && after.Contains("/* custom */") && after.Contains("\"port\": 8087"), "the save keeps the comments and the port");
        Check(!store.Settings.XPlane.Enabled && store.Settings.Msfs.Enabled && store.Settings.XPlane.Port == 8087, "it applies right away, and adds the msfs section");

        Check((await Send(HttpMethod.Put, "api/settings/sims", """{ "msfs": false, "xplane": true }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag))).Status
            == HttpStatusCode.PreconditionFailed, "a save from an old read is refused (412)");
        Check((await Send(HttpMethod.Put, "api/settings/sims", """{ "msfs": false, "xplane": false }""")).Status == HttpStatusCode.BadRequest, "one sim has to stay on");
        Check((await Send(HttpMethod.Put, "api/settings/sims", """{ "msfs": true }""")).Status == HttpStatusCode.BadRequest, "both are needed");
        var xp = await Send(HttpMethod.Put, "api/settings/sims", """{ "msfs": false, "xplane": true }""");
        Check(xp.Status == HttpStatusCode.OK && !store.Settings.Msfs.Enabled && store.Settings.XPlane.Enabled, "X-Plane only");

        File.WriteAllText(paths.SettingsFile, File.ReadAllText(paths.DefaultSettingsFile));
        store.ReloadNow();
    }

    Console.WriteLine("Phones on this network");
    {
        Check(!store.Settings.Web.Lan, "shipped: off");
        var (status, body, response) = await Get("api/settings/lan");
        var j = J(body);
        Check(status == HttpStatusCode.OK && j?["enabled"]?.GetValue<bool>() == false && j["addresses"] is JsonArray, "GET says off, with the addresses a phone would open");
        Check(j?["addresses"]?.AsArray().All(a => a!.GetValue<string>().StartsWith("http://") && a.GetValue<string>().EndsWith($":{port}/")) == true, "each address is a URL with this port");
        string etag = response.Headers.ETag!.Tag;
        var on = await Send(HttpMethod.Put, "api/settings/lan", """{ "enabled": true }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(on.Status == HttpStatusCode.OK && J(on.Body)?["lan"]?["enabled"]?.GetValue<bool>() == true && store.Settings.Web.Lan, "PUT turns it on, at once");
        Check(File.ReadAllText(paths.SettingsFile).Contains("\"lan\": true"), "written to settings.json");
        Check((await Send(HttpMethod.Put, "api/settings/lan", """{ "enabled": false }""", r => r.Headers.TryAddWithoutValidation("If-Match", etag))).Status
            == HttpStatusCode.PreconditionFailed, "a save from an old read is refused (412)");
        Check((await Send(HttpMethod.Put, "api/settings/lan", "{}")).Status == HttpStatusCode.BadRequest, "enabled is needed");

        // What another device may do: read the page, the status, its updates and the tool list, and use the pad.
        Check(LocalOnly.IsAllowedFromNetwork("GET", "/") && LocalOnly.IsAllowedFromNetwork("GET", "/ui/app.js") && LocalOnly.IsAllowedFromNetwork("GET", "/api/status")
            && LocalOnly.IsAllowedFromNetwork("GET", "/api/events") && LocalOnly.IsAllowedFromNetwork("GET", "/api/ws") && LocalOnly.IsAllowedFromNetwork("GET", "/api/tools/layout")
            && LocalOnly.IsAllowedFromNetwork("HEAD", "/api/config/tools"), "from the network: the page, status, live updates and tool list");
        Check(LocalOnly.IsAllowedFromNetwork("POST", "/api/input") && LocalOnly.IsAllowedFromNetwork("POST", "/api/tools/com1/select"),
            "and the pad's controls: pick a tool, work the encoders");
        Check(LocalOnly.IsAllowedFromNetwork("PUT", "/api/tools/layout"), "and the tools' order (the endpoint checks nothing else changes)");
        Check(!LocalOnly.IsAllowedFromNetwork("PUT", "/api/tools/com1")
            && !LocalOnly.IsAllowedFromNetwork("POST", "/api/tools/a/b/select") && !LocalOnly.IsAllowedFromNetwork("POST", "/api/app/stop")
            && !LocalOnly.IsAllowedFromNetwork("POST", "/api/actions/try") && !LocalOnly.IsAllowedFromNetwork("POST", "/api/learn/start")
            && !LocalOnly.IsAllowedFromNetwork("GET", "/api/config/tools") && !LocalOnly.IsAllowedFromNetwork("GET", "/api/log") && !LocalOnly.IsAllowedFromNetwork("GET", "/api/settings/lan")
            && !LocalOnly.IsAllowedFromNetwork("GET", "/api/editor") && !LocalOnly.IsAllowedFromNetwork("GET", "/api/explore/inputs") && !LocalOnly.IsAllowedFromNetwork("GET", "/explore")
            && !LocalOnly.IsAllowedFromNetwork("GET", "/ui/../api/log"), "but no changes to tools or settings, no config, log, editor, learn mode or Explorer");
        Check(LocalOnly.IsNetworkHost("192.168.1.50") && LocalOnly.IsNetworkHost("[fe80::1]") && LocalOnly.IsNetworkHost(Dns.GetHostName())
            && LocalOnly.IsNetworkHost(Dns.GetHostName() + ".local") && !LocalOnly.IsNetworkHost("evil.example"), "an IP address or this computer's name, not a domain");
        Check(LocalOnly.IsAllowedFromNetwork("POST", "/api/layer"), "devices can call the app page");

        // For real, over this machine's network address: a second server, on the network.
        string? ip = LanAddresses.List().FirstOrDefault();
        if (ip is null) Console.WriteLine("  (no network address here: the over-the-network checks are skipped)");
        else
        {
            await using var lanServer = await ApiServer.StartAsync(app, 0, lan: true);
            using var phone = new HttpClient { BaseAddress = new Uri($"http://{ip}:{lanServer.Address.Port}/"), Timeout = TimeSpan.FromSeconds(10) };
            async Task<HttpStatusCode> Phone(HttpMethod m, string path, string? origin = null, string body = "{}", string? host = null)
            {
                using var r = new HttpRequestMessage(m, path);
                if (m != HttpMethod.Get && m != HttpMethod.Head) r.Content = new StringContent(body, Encoding.UTF8, "application/json");
                if (origin is not null) r.Headers.TryAddWithoutValidation("Origin", origin);
                if (host is not null) r.Headers.Host = host;
                return (await phone.SendAsync(r)).StatusCode;
            }
            Check(await Phone(HttpMethod.Get, "api/status") == HttpStatusCode.OK, "a phone reads the status");
            Check(await Phone(HttpMethod.Get, "") == HttpStatusCode.OK && await Phone(HttpMethod.Get, "ui/app.js") == HttpStatusCode.OK, "and gets the page");
            Check(await Phone(HttpMethod.Get, "api/tools/layout", $"http://{ip}:{lanServer.Address.Port}") == HttpStatusCode.OK, "from the page it was given (same origin)");
            Check(await Phone(HttpMethod.Get, "api/status", "http://evil.example") == HttpStatusCode.Forbidden, "not from another site open on the phone");
            Check(await Phone(HttpMethod.Put, "api/tools/com1") == HttpStatusCode.Forbidden
                && await Phone(HttpMethod.Put, "api/settings/lan") == HttpStatusCode.Forbidden && await Phone(HttpMethod.Post, "api/app/stop") == HttpStatusCode.Forbidden,
                "a phone can't change tools or settings, or stop the app");
            app.Turns.Clear();
            string origin = $"http://{ip}:{lanServer.Address.Port}";

            // The tools' order, from the phone: yes. Which tools are hidden: no, that's for this computer.
            var hidden = store.ReadToolLayout().Tools.Where(e => e.Hidden).Select(e => e.Tool.Id).ToList();
            var ids = store.ReadToolLayout().Tools.Select(e => e.Tool.Id).ToList();
            var swapped = new List<string> { ids[1], ids[0] }.Concat(ids.Skip(2)).ToList();
            string Layout(IEnumerable<string> hide, IEnumerable<string> order) =>
                JsonSerializer.Serialize(new { hide = hide.ToArray(), order = order.ToArray() });
            Check(await Phone(HttpMethod.Put, "api/tools/layout", origin, Layout(hidden, swapped)) == HttpStatusCode.OK
                && store.ReadToolLayout().Tools.Select(e => e.Tool.Id).Take(2).SequenceEqual(new[] { ids[1], ids[0] }), "a phone reorders the tools");
            Check(await Phone(HttpMethod.Put, "api/tools/layout", origin, Layout(hidden.Append(ids[2]), ids)) == HttpStatusCode.Forbidden
                && !store.ReadToolLayout().Tools.Single(e => e.Tool.Id == ids[2]).Hidden, "but can't hide one");
            Check(await Phone(HttpMethod.Put, "api/tools/layout", origin, Layout(hidden, ids)) == HttpStatusCode.OK, "(and puts the order back)");
            Check(await Phone(HttpMethod.Post, "api/input", origin, """{ "control": "left", "action": "cw", "count": 1 }""") == HttpStatusCode.OK
                && app.Turns.SequenceEqual(new[] { (PadControl.Left, InputKind.Cw, 1) }), "a phone's page turns an encoder");
            Check(await Phone(HttpMethod.Post, "api/tools/nav1/select", origin) == HttpStatusCode.OK && app.Selected == "nav1", "and picks a tool");
            Check(await Phone(HttpMethod.Post, "api/input", "http://evil.example", """{ "control": "left", "action": "cw", "count": 1 }""") == HttpStatusCode.Forbidden
                && app.Turns.Count == 1, "but another site open on the phone can't");
            Check(await Phone(HttpMethod.Post, "api/input", null, """{ "control": "left", "action": "cw", "count": 1 }""", host: $"evil.example:{lanServer.Address.Port}")
                == HttpStatusCode.Forbidden && app.Turns.Count == 1, "nor a page that points its own domain name at this computer (DNS rebinding)");
            Check(await Phone(HttpMethod.Get, "api/log") == HttpStatusCode.Forbidden && await Phone(HttpMethod.Get, "api/config/settings") == HttpStatusCode.Forbidden,
                "or read the log and the config");
            using (var local = new HttpClient { BaseAddress = lanServer.Address })
                Check((await local.PutAsync("api/settings/lan", new StringContent("{ \"enabled\": true }", Encoding.UTF8, "application/json"))).StatusCode == HttpStatusCode.OK,
                    "this computer still changes things on the same server");

            await Send(HttpMethod.Put, "api/settings/lan", """{ "enabled": false }""");
            Check(await Phone(HttpMethod.Get, "api/status") == HttpStatusCode.Forbidden, "switched off, a phone is refused at once (before the restart)");
        }
        File.WriteAllText(paths.SettingsFile, File.ReadAllText(paths.DefaultSettingsFile));
        store.ReloadNow();
    }

    Console.WriteLine("Tool editor");
    {
        // tools.json still has the comments and "mine" from the layout checks.
        var editor = await Get("api/editor");
        var ej = J(editor.Body);
        Check(editor.Status == HttpStatusCode.OK && ej?["readouts"]?.AsArray().Count == 4, "the editor gets the readout names");
        var gtn = ej?["units"]?.AsArray().FirstOrDefault(u => u!["id"]!.GetValue<string>() == "gtn650");
        Check(gtn?["placeholders"]?.AsArray().Any(p => p!.GetValue<string>() == "h") == true, "and each unit's placeholders ({h} for the GTN 650)");
        Check(ej?["syntax"]?.AsArray().Count >= 9, "and the action forms");

        var shipped = await Get("api/tools/com1");
        var sj = J(shipped.Body);
        Check(shipped.Status == HttpStatusCode.OK && sj?["source"]?.GetValue<string>() == "shipped"
              && sj["tool"]?["left"]?["press"]?.GetValue<string>() == "event:COM_STBY_RADIO_SWAP", "GET a shipped tool's definition");
        Check((await Get("api/tools/no-such")).Status == HttpStatusCode.NotFound, "an unknown tool is a 404");
        string etag = shipped.Response.Headers.ETag!.Tag;

        // Change the shipped COM 1: the right press does something else.
        var com1 = J(shipped.Body)!["tool"]!.AsObject();
        com1["right"]!.AsObject()["press"] = "event:COM1_RADIO_SWAP";
        var change = await Send(HttpMethod.Put, "api/tools/com1", new JsonObject { ["tool"] = com1.DeepClone() }.ToJsonString(),
            r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        string text = File.ReadAllText(paths.ToolsFile);
        Check(change.Status == HttpStatusCode.OK, "PUT a changed shipped tool");
        Check(text.Contains("// my notes about the pad") && text.Contains("/* hidden while I fly VFR */") && text.Contains("\"id\": \"mine\""),
            "the rest of tools.json, comments included, is untouched");
        Check(text.Contains("\"right\": { \"cw\": \"event:COM_RADIO_FRACT_INC\""), "the tool is written one encoder to a line, like the shipped file");
        var changed = J((await Get("api/tools/com1")).Body);
        Check(changed?["source"]?.GetValue<string>() == "changed" && changed["shipped"]?["right"]?["press"]?.GetValue<string>() == "event:COM_STBY_RADIO_SWAP",
            "it now reads as changed, with the shipped version alongside");
        var reloaded = store.Tools.Tools.First(t => t.Id == "com1");
        Check(reloaded.Pages[0].Right.Press?.Name == "COM1_RADIO_SWAP", "the change applies at once");

        var stale = await Send(HttpMethod.Put, "api/tools/com1", new JsonObject { ["tool"] = com1.DeepClone() }.ToJsonString(),
            r => r.Headers.TryAddWithoutValidation("If-Match", etag));
        Check(stale.Status == HttpStatusCode.PreconditionFailed, "a save from an old read is refused (412)");

        var broken = com1.DeepClone().AsObject();
        broken["left"]!.AsObject()["cw"] = "event:";
        var bad = await Send(HttpMethod.Put, "api/tools/com1", new JsonObject { ["tool"] = broken }.ToJsonString());
        Check(bad.Status == HttpStatusCode.BadRequest && J(bad.Body)?["error"]?.GetValue<string>().Contains("com1") == true,
            "a tool with a broken action is refused, saying which tool");
        Check(store.Tools.Tools.First(t => t.Id == "com1").Pages[0].Right.Press?.Name == "COM1_RADIO_SWAP", "and the last good version stays");

        var mismatch = await Send(HttpMethod.Put, "api/tools/com2", new JsonObject { ["tool"] = com1.DeepClone() }.ToJsonString());
        Check(mismatch.Status == HttpStatusCode.BadRequest, "the id in the body must match the address");

        // A new tool of my own.
        var cowl = new JsonObject
        {
            ["id"] = "cowl-flaps",
            ["label"] = "Cowl flaps",
            ["left"] = new JsonObject { ["cw"] = "lvar-step:COWL=0.1", ["ccw"] = "lvar-step:COWL=-0.1" },
        };
        var created = await Send(HttpMethod.Put, "api/tools/cowl-flaps", new JsonObject { ["tool"] = cowl.DeepClone(), ["create"] = true }.ToJsonString());
        Check(created.Status == HttpStatusCode.OK && store.Tools.Tools.Any(t => t.Id == "cowl-flaps"), "create a new tool");
        var again = await Send(HttpMethod.Put, "api/tools/cowl-flaps", new JsonObject { ["tool"] = cowl.DeepClone(), ["create"] = true }.ToJsonString());
        Check(again.Status == HttpStatusCode.BadRequest && J(again.Body)?["error"]?.GetValue<string>().Contains("already") == true,
            "creating one whose id is taken is refused");
        var takenShipped = new JsonObject { ["id"] = "nav1", ["label"] = "x", ["left"] = new JsonObject { ["cw"] = "event:X" } };
        Check((await Send(HttpMethod.Put, "api/tools/nav1", new JsonObject { ["tool"] = takenShipped, ["create"] = true }.ToJsonString())).Status
              == HttpStatusCode.BadRequest, "including a shipped tool's id");
        var badId = new JsonObject { ["id"] = "two words", ["label"] = "x", ["left"] = new JsonObject { ["cw"] = "event:X" } };
        Check((await Send(HttpMethod.Put, "api/tools/two%20words", new JsonObject { ["tool"] = badId, ["create"] = true }.ToJsonString())).Status
              == HttpStatusCode.BadRequest, "an id with spaces is refused");

        // Hide and order it, then delete it: it leaves the lists too.
        await Send(HttpMethod.Put, "api/tools/layout", """{ "hide": [ "cowl-flaps" ], "order": [ "cowl-flaps", "com1" ] }""");
        var removed = await Send(HttpMethod.Delete, "api/tools/cowl-flaps");
        string afterDelete = File.ReadAllText(paths.ToolsFile);
        Check(removed.Status == HttpStatusCode.OK && !store.Tools.Tools.Any(t => t.Id == "cowl-flaps"), "delete one of your tools");
        Check(!afterDelete.Contains("cowl-flaps") && afterDelete.Contains("\"order\": [ \"com1\" ]"), "it's gone from hide and order too");
        Check(afterDelete.Contains("\"id\": \"mine\"") && afterDelete.Contains("// my notes about the pad"), "and nothing else went with it");

        var revert = await Send(HttpMethod.Delete, "api/tools/com1");
        Check(revert.Status == HttpStatusCode.OK && J((await Get("api/tools/com1")).Body)?["source"]?.GetValue<string>() == "shipped"
              && store.Tools.Tools.First(t => t.Id == "com1").Pages[0].Right.Press?.Name != "COM1_RADIO_SWAP", "removing a changed shipped tool reverts it");
        Check((await Send(HttpMethod.Delete, "api/tools/nav2")).Status == HttpStatusCode.BadRequest, "a shipped tool you haven't changed can't be removed");

        // WithTool / WithoutTool on their own.
        string none = "{ \"extends\": \"shipped\" }";
        var t1 = new JsonObject { ["id"] = "a", ["label"] = "A", ["left"] = new JsonObject { ["cw"] = "event:X" } };
        string added = ToolLibrary.WithTool(none, t1);
        Check(ToolLibrary.FindTool("""{ "tools": [] }""", added, "a")?.Source == "yours", "a tools list is added when there's none");
        string two = ToolLibrary.WithTool(ToolLibrary.WithTool("{ \"extends\": \"shipped\", \"tools\": [] }", t1),
            new JsonObject { ["id"] = "b", ["label"] = "B", ["right"] = new JsonObject { ["press"] = "event:Y" } });
        Check(ToolLibrary.FindTool("""{ "tools": [] }""", two, "b") is not null && ToolLibrary.FindTool("""{ "tools": [] }""", two, "a") is not null,
            "an empty list fills, then grows");
        string firstGone = ToolLibrary.WithoutTool(two, "a");
        Check(ToolLibrary.IsOverlay(firstGone) && ToolLibrary.FindTool("""{ "tools": [] }""", firstGone, "a") is null
              && ToolLibrary.FindTool("""{ "tools": [] }""", firstGone, "b") is not null, "removing the first of two leaves valid JSON");
        string bothGone = ToolLibrary.WithoutTool(firstGone, "b");
        Check(JsonNode.Parse(bothGone, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })?["tools"]?.AsArray().Count == 0,
            "and removing the last leaves an empty list");
        string paged = ToolLibrary.FormatTool(new JsonObject
        {
            ["id"] = "p",
            ["label"] = "P",
            ["requires"] = new JsonArray("X_EVENT"),
            ["pages"] = new JsonArray(new JsonObject { ["left"] = new JsonObject { ["cw"] = "event:A", ["press"] = "page:next" } },
                                      new JsonObject { ["left"] = new JsonObject { ["press"] = "page:next", ["cw"] = "event:B" } }),
        });
        Check(paged.Contains("\"requires\": [ \"X_EVENT\" ]") && paged.Contains("\"left\":  { \"cw\": \"event:B\", \"press\": \"page:next\" }"),
            "pages are laid out one encoder a line, cw / ccw / press / release in that order");
        Check(ToolConfigLoader.Parse("{ \"tools\": [ " + paged + " ] }").Tools[0].Pages.Count == 2, "and still load");
    }

    Console.WriteLine("Checking and trying actions");
    {
        async Task<JsonNode?> CheckAction(string action, string? unit = null) =>
            J((await Send(HttpMethod.Post, "api/actions/check", JsonSerializer.Serialize(new { action, unit }))).Body);

        var ok = await CheckAction("event:COM_STBY_RADIO_SWAP");
        Check(ok?["ok"]?.GetValue<bool>() == true && ok["kind"]?.GetValue<string>() == "clientEvent" && ok["needsBridge"]?.GetValue<bool>() == false,
            "a plain sim event checks out");
        Check((await CheckAction("hvar:GTN750_KnobPush"))?["needsBridge"]?.GetValue<bool>() == true, "an H-event is flagged as needing the bridge");
        var wrong = await CheckAction("evnt:X");
        Check(wrong?["ok"]?.GetValue<bool>() == false && wrong["error"]?.GetValue<string>().Contains("Unknown action") == true, "a typo says what's wrong");
        Check((await CheckAction("input:{unit}_CRSR=1"))?["ok"]?.GetValue<bool>() == false, "a placeholder without a unit is refused");
        var filled = await CheckAction("input:{unit}_CRSR=1", "gns430");
        Check(filled?["ok"]?.GetValue<bool>() == true && filled["placeholders"]?[0]?.GetValue<string>() == "unit", "with the unit it checks out");
        var foreign = await CheckAction("hvar:{h}_KnobPush", "gns430");
        Check(foreign?["ok"]?.GetValue<bool>() == false && foreign["error"]?.GetValue<string>().Contains("{h}") == true, "a placeholder the unit doesn't fill is named");
        Check((await CheckAction("hvar:{h}_KnobPush", "gtn650"))?["ok"]?.GetValue<bool>() == true, "{h} is fine for a GTN");

        var tried = await Send(HttpMethod.Post, "api/actions/try", """{ "action": "event:XPNDR_IDENT_ON" }""");
        Check(tried.Status == HttpStatusCode.OK && app.Tried.Contains("event:XPNDR_IDENT_ON"), "try sends a valid action to the sim");
        var invalid = await Send(HttpMethod.Post, "api/actions/try", """{ "action": "event:" }""");
        Check(invalid.Status == HttpStatusCode.BadRequest && !app.Tried.Contains("event:"), "an invalid one isn't sent");
        app.TryError = "Simulator not available.";
        var refused = await Send(HttpMethod.Post, "api/actions/try", """{ "action": "event:X" }""");
        Check(refused.Status == HttpStatusCode.Conflict && J(refused.Body)?["error"]?.GetValue<string>() == "Simulator not available.", "the app's reason comes back");
        app.TryError = null;
    }

    Console.WriteLine("Learn mode");
    {
        // The session's own logic.
        var t0 = DateTimeOffset.Now;
        var session = new LearnSession(t0, TimeSpan.FromSeconds(2));
        session.Baseline(LearnSource.Input, "CABIN_LIGHT", 0.5);
        Check(session.Observe(LearnSource.LVar, "CLOCK_SECONDS", 1, 2, t0.AddSeconds(1)) is null, "a change while settling is ignored...");
        Check(session.Observe(LearnSource.LVar, "CLOCK_SECONDS", 2, 3, t0.AddSeconds(5)) is null, "...and that variable stays muted");
        var dim = session.Observe(LearnSource.Input, "CABIN_LIGHT", null, 0.55, t0.AddSeconds(3));
        Check(dim?.Values.SequenceEqual(new[] { 0.5, 0.55 }) == true, "the first change starts from the baseline");
        session.Observe(LearnSource.Input, "CABIN_LIGHT", null, 0.6, t0.AddSeconds(3.1));
        dim = session.Observe(LearnSource.Input, "CABIN_LIGHT", null, 0.65, t0.AddSeconds(3.2));
        Check(session.Observe(LearnSource.Input, "CABIN_LIGHT", null, 0.65, t0.AddSeconds(3.3)) is null, "the same value again isn't a change");
        Check(dim?.Suggestions.Any(x => x.Slot == "cw" && x.Action == "step:CABIN_LIGHT=0.05:0:1") == true
              && dim.Suggestions.Any(x => x.Slot == "ccw" && x.Action == "step:CABIN_LIGHT=-0.05:0:1"), "a dimmer suggests steps of the size it moved, in 0..1");
        Check(dim?.Suggestions.Any(x => x.Slot == "press" && x.Action == "input:CABIN_LIGHT=0.65") == true, "and pressing to set the last value");

        var sw = session.Observe(LearnSource.LVar, "FUEL_PUMP", 0, 1, t0.AddSeconds(4));
        sw = session.Observe(LearnSource.LVar, "FUEL_PUMP", 1, 0, t0.AddSeconds(4.5));
        Check(sw?.Suggestions.Any(x => x.Slot == "press" && x.Action == "calc:(L:FUEL_PUMP) ! (>L:FUEL_PUMP)") == true
              && sw.Suggestions.Any(x => x.Slot == "cw" && x.Action == "lvar:FUEL_PUMP=1"), "an L-var switch suggests toggle on press, on/off on the knob");
        var button = session.Observe(LearnSource.Input, "STARTER", 0, 1, t0.AddSeconds(5));
        Check(button?.Suggestions.Any(x => x.Slot == "release" && x.Action == "input:STARTER=0") == true, "an input-event switch suggests press and release");
        var pct = new LearnSession(t0, TimeSpan.Zero);
        pct.Observe(LearnSource.LVar, "COWL", 20, 25, t0); pct.Observe(LearnSource.LVar, "COWL", 25, 30, t0);
        var cowl = pct.Observe(LearnSource.LVar, "COWL", 30, 35, t0);
        Check(cowl?.Suggestions.Any(x => x.Action == "lvar-step:COWL=5:0:100") == true, "a 0..100 control steps by 5 within 0..100");
        Check(LearnSuggestions.Step(new[] { 29.92, 29.93, 29.94000001 }) == 0.01, "a step is rounded to a tidy figure");
        Check(LearnSuggestions.Range(new[] { 950.0, 1013.0 }) == (950, 1013), "an odd range is what was seen");
        Check(session.Candidates[0].Name == "STARTER", "candidates come most recent first");
        session.Mute(LearnSource.Input, "STARTER");
        Check(!session.Candidates.Any(c => c.Name == "STARTER") && session.Observe(LearnSource.Input, "STARTER", 1, 0, t0.AddSeconds(9)) is null,
            "a muted variable is dropped and stays quiet");

        // Through the API, with the live stream.
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/events");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());
        async Task<(string Type, string Data)?> NextOf(string type)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            string? current = null;
            try
            {
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (line.StartsWith("event: ")) current = line[7..];
                    else if (line.StartsWith("data: ") && current == type) return (current, line[6..]);
                }
            }
            catch (OperationCanceledException) { }
            return null;
        }

        Check(J((await Get("api/learn")).Body)?["active"]?.GetValue<bool>() == false, "learn mode starts off");
        var started = await Send(HttpMethod.Post, "api/learn/start");
        Check(J(started.Body)?["active"]?.GetValue<bool>() == true, "start it");
        Check((await NextOf("learn"))?.Data is { } first && J(first)?["active"]?.GetValue<bool>() == true, "the stream announces it");

        var now = DateTimeOffset.Now;
        for (int i = 1; i <= 30; i++) app.Session!.Observe(LearnSource.LVar, "PMS50_GTN_UNIT_1_KNOBCOMNAV", i - 1, i % 2, now);
        app.Raise(AppEvent.Learn);
        var learned = await NextOf("learn");
        var lj = learned is { } l ? J(l.Data) : null;
        Check(lj?["candidates"]?[0]?["name"]?.GetValue<string>() == "PMS50_GTN_UNIT_1_KNOBCOMNAV" && lj["candidates"]![0]!["source"]!.GetValue<string>() == "lVar",
            "what changed arrives with its source");
        Check(lj?["candidates"]?[0]?["suggestions"]?.AsArray().Count > 0, "and its suggestions");

        var mute = await Send(HttpMethod.Post, "api/learn/mute", """{ "source": "lVar", "name": "PMS50_GTN_UNIT_1_KNOBCOMNAV" }""");
        Check(J(mute.Body)?["candidates"]?.AsArray().Count == 0 && J(mute.Body)?["muted"]?.GetValue<int>() == 1, "mute one");
        Check((await Send(HttpMethod.Post, "api/learn/mute", """{ "source": "x", "name": "y" }""")).Status == HttpStatusCode.BadRequest, "mute needs a real source");
        var stopped = await Send(HttpMethod.Post, "api/learn/stop");
        Check(J(stopped.Body)?["active"]?.GetValue<bool>() == false, "stop it");
    }

    Console.WriteLine("Explorer");
    {
        var inputs = await Get("api/explore/inputs");
        var ij = J(inputs.Body);
        Check(inputs.Status == HttpStatusCode.OK && ij?["connected"]?.GetValue<bool>() == true && ij["aircraft"]?.GetValue<string>() == "Asobo C172",
            "inputs come with the connection and the aircraft");
        Check(ij?["inputs"]?.AsArray().Count == 3 && ij["inputs"]![1]!["value"]!.GetValue<double>() == 0.4
              && ij["inputs"]![2]!["type"]!.GetValue<string>() == "STRING" && ij["inputs"]![2]!["value"] is null,
            "each with its type and value (null before the sim reports one)");

        var lv = J((await Get("api/explore/lvars")).Body);
        Check(lv?["available"]?.GetValue<bool>() == true && lv["lvars"]?.AsArray().Count == 2, "L-vars are listed through the bridge");
        app.BridgeUp = false;
        var none = J((await Get("api/explore/lvars")).Body);
        Check(none?["available"]?.GetValue<bool>() == false && none["why"]?.GetValue<string>().Contains("bridge") == true
              && none["lvars"]?.AsArray().Count == 0, "without the bridge it says why, with an empty list");
        app.BridgeUp = true;

        var read = await Send(HttpMethod.Post, "api/explore/read", """{ "expressions": [ "A:INDICATED ALTITUDE, feet", "A:NOPE, bool" ] }""");
        var rj = J(read.Body)?.AsArray();
        Check(read.Status == HttpStatusCode.OK && rj?.Count == 2 && rj[0]!["value"]!.GetValue<double>() == 4500 && rj[0]!["error"] is null,
            "read returns a value per expression");
        Check(rj is not null && rj[1]?["value"] is null && rj[1]!["error"]!.GetValue<string>() == "Unknown variable", "or why it couldn't be read");
        Check((await Send(HttpMethod.Post, "api/explore/read", """{ "expressions": [] }""")).Status == HttpStatusCode.BadRequest, "an empty read is refused");
        var many = JsonSerializer.Serialize(new { expressions = Enumerable.Range(0, ApiServer.MaxReads + 1).Select(i => $"L:X{i}") });
        Check((await Send(HttpMethod.Post, "api/explore/read", many)).Status == HttpStatusCode.BadRequest, $"more than {ApiServer.MaxReads} is refused");
        Check((await Send(HttpMethod.Post, "api/explore/read", """{ "expressions": [ "A:X\nY" ] }""")).Status == HttpStatusCode.BadRequest,
            "a multi-line expression is refused (the bridge protocol is one line)");

        var page = await Get("explore");
        Check(page.Status == HttpStatusCode.OK && page.Body.Contains("ui/explore.js") && Header(page.Response, "Content-Security-Policy") is not null,
            "GET /explore serves the Explorer page");
        var js = await Get("ui/explore.js");
        Check(js.Status == HttpStatusCode.OK && !js.Body.Contains("?.") && !js.Body.Contains("??"), "its script is served, and panel-safe");
        Check((await Get("")).Body.Contains("href=\"explore\""), "the status page links to it");
    }

    Console.WriteLine("The status page");
    {
        var page = await Get("");
        Check(page.Status == HttpStatusCode.OK && page.Response.Content.Headers.ContentType?.MediaType == "text/html" && page.Body.Contains("ui/app.js"),
            "GET / serves the status page");
        string? csp = Header(page.Response, "Content-Security-Policy");
        Check(csp?.Contains("default-src 'self'") == true, "with a content security policy");
        var js = await Get("ui/app.js");
        Check(js.Status == HttpStatusCode.OK && js.Response.Content.Headers.ContentType?.MediaType == "text/javascript", "the script is served");
        Check((await Get("ui/app.css")).Status == HttpStatusCode.OK && (await Get("ui/icon.svg")).Status == HttpStatusCode.OK, "the stylesheet and icon too");
        Check((await Get("ui/missing.js")).Status == HttpStatusCode.NotFound, "an unknown file is a 404");
        Check((await Get("ui/app.exe")).Status == HttpStatusCode.NotFound, "only page file types are served");
        var editorJs = await Get("ui/editor.js");
        Check(editorJs.Status == HttpStatusCode.OK && page.Body.Contains("ui/editor.js"), "the editor script is served and loaded");
        Check(!js.Body.Contains("?.") && !js.Body.Contains("??") && !editorJs.Body.Contains("?.") && !editorJs.Body.Contains("??"),
            "the scripts avoid ?. and ?? (older panel engines)");
    }

    Console.WriteLine("The MSFS toolbar panel");
    {
        var panel = await Get("panel");
        string? csp = Header(panel.Response, "Content-Security-Policy");
        Check(panel.Status == HttpStatusCode.OK && panel.Body.Contains("ui/app.js"), "GET /panel serves the compact view");
        Check(csp?.Contains("frame-ancestors 'self' coui:") == true, "which MSFS panels (coui://) and the app's own pages may frame");
        Check(csp?.Contains("frame-ancestors 'none'") == false && csp?.Contains("https:") == false, "and nothing else");
        var ping = await Get("ui/ping.png");
        Check(ping.Status == HttpStatusCode.OK && ping.Response.Content.Headers.ContentType?.MediaType == "image/png", "ping.png answers (the panel's is-it-up check)");
        var pingNoOrigin = await Get("ui/ping.png", r => r.Headers.Host = $"localhost:{port}");
        Check(pingNoOrigin.Status == HttpStatusCode.OK, "an image load needs no Origin");
        var compat = await Get("ui/compat.js");
        Check(compat.Status == HttpStatusCode.OK && page_has(await Get(""), "ui/compat.js") && page_has(await Get("explore"), "ui/compat.js"),
            "compat.js is served and loaded first by both pages");
        static bool page_has((HttpStatusCode, string Body, HttpResponseMessage) p, string what) => p.Body.Contains(what);
        var app_js = (await Get("ui/app.js")).Body;
        Check(app_js.Contains("panel-mode") && app_js.Contains("poll=1"), "the status page knows panel mode and the polling switch");

        // Refused origins are logged, once each.
        var logged = new List<string>();
        await using var watched = await ApiServer.StartAsync(app, 0, log: m => { lock (logged) logged.Add(m); });
        using var w = new HttpClient { BaseAddress = watched.Address };
        for (int i = 0; i < 3; i++)
        {
            using var rq = new HttpRequestMessage(HttpMethod.Get, "api/status");
            rq.Headers.Add("Origin", "https://evil.example");
            (await w.SendAsync(rq)).Dispose();
        }
        using (var rq = new HttpRequestMessage(HttpMethod.Get, "api/status")) { rq.Headers.Add("Origin", "coui://html_ui"); (await w.SendAsync(rq)).Dispose(); }
        Check(logged.Count == 1 && logged[0].Contains("https://evil.example") && logged[0].Contains("web.allowedOrigins"),
            "a refused origin is logged once, naming it and the setting");

        // The panel's notes reach the app's log, cleaned and rate-limited.
        logged.Clear();
        var note = await w.GetAsync("api/panel/log?m=" + Uri.EscapeDataString("close: tried ui.closePanel()\nsecond line"));
        Check(note.StatusCode == HttpStatusCode.NoContent && logged.Count == 1 && logged[0] == "Panel: close: tried ui.closePanel()second line",
            "a panel note is logged, without control characters");
        for (int i = 0; i < 80; i++) (await w.GetAsync("api/panel/log?m=x")).Dispose();
        Check(logged.Count == 60, "at most 60 panel notes a minute");
        Check((await w.GetAsync("api/panel/log")).StatusCode == HttpStatusCode.NoContent, "an empty note is ignored");
    }

    Console.WriteLine("Explorer in X-Plane");
    {
        var none = J((await Get("api/explore/commands")).Body);
        Check(none?["connected"]?.GetValue<bool>() == false && none["commands"]!.AsArray().Count == 0, "no X-Plane: no commands");
        app.XpCommands.Add(new SimCommand("sim/radios/com1_standy_flip", "COM 1 standby: flip"));
        app.XpDatarefs.Add(new SimDataref("sim/cockpit2/switches/panel_brightness_ratio", "float_array"));
        app.XpValues["sim/cockpit2/switches/panel_brightness_ratio"] = new[] { 0.5, 1.0 };
        var cmds = J((await Get("api/explore/commands")).Body);
        Check(cmds?["commands"]?[0]?["description"]?.GetValue<string>() == "COM 1 standby: flip", "commands come with X-Plane's descriptions");
        var drs = J((await Get("api/explore/datarefs")).Body);
        Check(drs?["datarefs"]?[0]?["type"]?.GetValue<string>() == "float_array", "datarefs with their types");
        var vals = await Send(HttpMethod.Post, "api/explore/datarefs/values", """{ "names": [ "sim/cockpit2/switches/panel_brightness_ratio", "sim/nope" ] }""");
        var va = J(vals.Body)!.AsArray();
        Check(vals.Status == HttpStatusCode.OK && va[0]!["values"]![1]!.GetValue<double>() == 1.0 && va[1]!["known"]!.GetValue<bool>() == false, "dataref values, and unknown names say so");
        var tooMany = await Send(HttpMethod.Post, "api/explore/datarefs/values", "{ \"names\": [" + string.Join(",", Enumerable.Repeat("\"a\"", 301)) + "] }");
        Check(tooMany.Status == HttpStatusCode.BadRequest, "at most 300 at a time");
        var page = await Get("ui/explore.js");
        Check(page.Body.Contains("/api/explore/commands") && page.Body.Contains("cmd-begin:"), "the Explorer page knows X-Plane");
        app.XpCommands.Clear(); app.XpDatarefs.Clear(); app.XpValues.Clear();
    }

    Console.WriteLine("Stop and start");
    {
        var stop = await Send(HttpMethod.Post, "api/app/stop");
        Check(stop.Status == HttpStatusCode.OK && J(stop.Body)?["changed"]?.GetValue<bool>() == true && !app.Running, "POST /api/app/stop stops the controller");
        Check(J((await Get("api/status")).Body)?["app"]?["running"]?.GetValue<bool>() == false, "status says it's stopped");
        var again = await Send(HttpMethod.Post, "api/app/stop");
        Check(J(again.Body)?["changed"]?.GetValue<bool>() == false, "stopping twice changes nothing");
        var site = await Send(HttpMethod.Post, "api/app/start", null, r => r.Headers.Add("Origin", "https://evil.example"));
        Check(site.Status == HttpStatusCode.Forbidden && !app.Running, "another web site can't start it");
        var start = await Send(HttpMethod.Post, "api/app/start");
        Check(start.Status == HttpStatusCode.OK && J(start.Body)?["running"]?.GetValue<bool>() == true && app.Running, "POST /api/app/start starts it again");
        var page = await Get("ui/app.js");
        Check(page.Body.Contains("/api/app/start") && page.Body.Contains("running === false"), "the page offers Start when it's stopped");
    }

    Console.WriteLine("Driving the controller");
    {
        var sel = await Send(HttpMethod.Post, "api/tools/nav1/select");
        Check(sel.Status == HttpStatusCode.OK && app.Selected == "nav1", "select a tool by id");
        var notOffered = await Send(HttpMethod.Post, "api/tools/gns530/select");
        Check(notOffered.Status == HttpStatusCode.NotFound, "a tool that isn't offered can't be selected");

        app.Turns.Clear();
        var turn = await Send(HttpMethod.Post, "api/input", """{ "control": "left", "action": "cw", "count": 3 }""");
        Check(turn.Status == HttpStatusCode.OK && app.Turns.SequenceEqual(new[] { (PadControl.Left, InputKind.Cw, 3) }), "turn an encoder");
        app.Turns.Clear();
        await Send(HttpMethod.Post, "api/input", """{ "control": "Big", "action": "click" }""");
        Check(app.Turns.SequenceEqual(new[] { (PadControl.Big, InputKind.Press, 1), (PadControl.Big, InputKind.Release, 1) }),
            "click = press then release");
        Check((await Send(HttpMethod.Post, "api/input", """{ "control": "middle", "action": "cw" }""")).Status == HttpStatusCode.BadRequest, "an unknown control is refused");
        Check((await Send(HttpMethod.Post, "api/input", """{ "control": "left", "action": "spin" }""")).Status == HttpStatusCode.BadRequest, "an unknown action is refused");
        Check((await Send(HttpMethod.Post, "api/input", """{ "control": "left", "action": "cw", "count": 500 }""")).Status == HttpStatusCode.BadRequest, "a huge count is refused");
        Check((await Send(HttpMethod.Post, "api/layer", """{ "layer": "fd" }""")).Status == HttpStatusCode.OK, "valid layer sets and returns ok");
        Check((await Send(HttpMethod.Post, "api/layer", """{ "layer": "boom"}""")).Status == HttpStatusCode.BadRequest, "an unknown layer is refused");


        app.Keys.Clear();
        var click = await Send(HttpMethod.Post, "api/keys/5");
        Check(click.Status == HttpStatusCode.OK && app.Keys.SequenceEqual(new[] { (5, true), (5, false) }), "a key with no body clicks");
        app.Keys.Clear();
        await Send(HttpMethod.Post, "api/keys/16", """{ "action": "press" }""");
        Check(app.Keys.SequenceEqual(new[] { (16, true) }), "a key can be held down");
        Check((await Send(HttpMethod.Post, "api/keys/17")).Status == HttpStatusCode.BadRequest, "key 17 is refused");
    }

    Console.WriteLine("Live events (SSE)");
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/events");
        request.Headers.Add("Origin", "coui://html_ui");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Check(response.Content.Headers.ContentType?.MediaType == "text/event-stream", "the stream is text/event-stream");
        Check(Header(response, "Access-Control-Allow-Origin") == "coui://html_ui", "a panel can open it (CORS)");
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync());

        async Task<(string Type, string Data)?> NextEvent(TimeSpan within)
        {
            using var timeout = new CancellationTokenSource(within);
            string? type = null;
            try
            {
                while (await reader.ReadLineAsync(timeout.Token) is { } line)
                {
                    if (line.StartsWith("event: ")) type = line[7..];
                    else if (line.StartsWith("data: ") && type is not null) return (type, line[6..]);
                }
            }
            catch (OperationCanceledException) { }
            return null;
        }

        var first = await NextEvent(TimeSpan.FromSeconds(3));
        Check(first?.Type == "status" && J(first.Value.Data)?["tool"]?["id"] is not null, "a new client gets the status first");
        Check(server.LiveClients >= 1, "the server counts it as a live client");

        app.Raise(new AppEvent(AppEvent.ToolType, new CurrentTool("nav1", "NAV 1", "NAV 1", "110.50 / 113.90", null)));
        var tool = await NextEvent(TimeSpan.FromSeconds(3));
        Check(tool?.Type == "tool" && J(tool.Value.Data)?["readout"]?.GetValue<string>() == "110.50 / 113.90", "a tool change arrives as a 'tool' event");

        app.Raise(new AppEvent(AppEvent.ReadoutType, new ReadoutEvent("nav1", "110.55 / 113.90")));
        var readout = await NextEvent(TimeSpan.FromSeconds(3));
        Check(readout?.Type == "readout" && J(readout.Value.Data)?["text"]?.GetValue<string>() == "110.55 / 113.90", "a readout change arrives as a 'readout' event");

        app.StatusCalls = 0;
        for (int i = 0; i < 40; i++) app.Raise(AppEvent.Status);
        // Other kinds may be in flight (learn mode stopping, from the checks above): count the status messages only.
        int statuses = 0;
        var deadline = DateTime.UtcNow.AddMilliseconds(700);
        while (DateTime.UtcNow < deadline && await NextEvent(deadline - DateTime.UtcNow) is { } ev)
            if (ev.Type == "status") statuses++;
        Check(statuses == 1, $"a burst of 40 changes comes out as one status (got {statuses})");
        Check(app.StatusCalls == 1, "and builds the status once");
    }

    Console.WriteLine("Live events (WebSocket)");
    {
        using var ws = new ClientWebSocket();
        ws.Options.SetRequestHeader("Origin", "coui://html_ui");
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/api/ws"), CancellationToken.None);

        async Task<JsonNode?> Receive()
        {
            var buffer = new byte[64 * 1024];
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try
            {
                var r = await ws.ReceiveAsync(buffer, timeout.Token);
                return r.MessageType == WebSocketMessageType.Text ? J(Encoding.UTF8.GetString(buffer, 0, r.Count)) : null;
            }
            catch (OperationCanceledException) { return null; }
        }

        var hello = await Receive();
        Check(hello?["type"]?.GetValue<string>() == "status" && hello["data"]?["sim"] is not null, "the socket starts with the status");
        app.Raise(new AppEvent(AppEvent.LogType, new LogLine(DateTimeOffset.Now, "info", "Fake: tick")));
        var log = await Receive();
        Check(log?["type"]?.GetValue<string>() == "log" && log["data"]?["text"]?.GetValue<string>() == "Fake: tick", "then the same events as the SSE stream");
        await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);

        using var evil = new ClientWebSocket();
        evil.Options.SetRequestHeader("Origin", "https://evil.example");
        bool refused = false;
        try { await evil.ConnectAsync(new Uri($"ws://127.0.0.1:{port}/api/ws"), CancellationToken.None); }
        catch (WebSocketException) { refused = true; }
        Check(refused, "another web site can't open the socket");

        var plain = await Get("api/ws");
        Check(plain.Status == HttpStatusCode.BadRequest, "a plain GET of /api/ws explains itself");
    }

    Console.WriteLine("Starting and stopping");
    {
        await using var second = await ApiServer.StartAsync(app, 0);
        using var open = new HttpClient { BaseAddress = second.Address };
        var stream = await open.GetAsync("api/events", HttpCompletionOption.ResponseHeadersRead);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        await second.DisposeAsync();
        Check(sw.Elapsed < TimeSpan.FromSeconds(3), "stopping doesn't hang on an open live stream");
        stream.Dispose();

        bool taken = false;
        try { await using var clash = await ApiServer.StartAsync(app, port); }
        catch (IOException) { taken = true; }
        Check(taken, "a port in use is an IOException (the app reports it and carries on)");
    }
}
finally
{
    store.Dispose();
    try { Directory.Delete(root, recursive: true); } catch { }
}

Console.WriteLine(failures == 0 ? $"All {checks} checks passed." : $"{failures} of {checks} checks FAILED.");
return failures == 0 ? 0 : 1;

/// <summary>An app with one sim, three tools and a GPS, recording what the API asks of it.</summary>
sealed class FakeApp : IAppApi
{
    public FakeApp(ConfigStore config) => Config = config;

    public ConfigStore Config { get; }
    public event Action<AppEvent>? Changed;
    public string? Selected;
    public int StatusCalls;
    public PadLayer? Layer;
    public readonly List<(PadControl, InputKind, int)> Turns = new();
    public readonly List<(int, bool)> Keys = new();

    public void Raise(AppEvent e) => Changed?.Invoke(e);
    public void SetLayer(PadLayer l) => Layer = l;

    public AppStatus GetStatus()
    {
        Interlocked.Increment(ref StatusCalls);
        return new AppStatus(
            new AppInfo("CLIKSTP", "test", Config.Paths.Root, DateTimeOffset.Now, Running),
            new SimStatus("Fake Sim", true, "Asobo C172", "clikstp-bridge 6"),
            new PadStatus(true),
            new CurrentTool("com1", "COM 1", "COM 1", "121.500 / 118.000", null),
            new[]
            {
                new ToolStatus("com1", "COM 1", null, true),
                new ToolStatus("nav1", "NAV 1", null, true),
                new ToolStatus("gns530", "GNS 530", "gns530", false),
            },
            new[] { new UnitStatus("gns430", "GNS 430", "wt", true, true) });
    }

    public IReadOnlyList<LogLine> RecentLog() => new[] { new LogLine(DateTimeOffset.Now, "info", "Fake: hello") };

    public bool SelectTool(string id)
    {
        if (id is not ("com1" or "nav1")) return false;
        Selected = id;
        return true;
    }

    public void Input(PadControl control, InputKind kind, int count) { lock (Turns) Turns.Add((control, kind, count)); }
    public void Key(int key, bool pressed) { lock (Keys) Keys.Add((key, pressed)); }

    public bool Running = true;
    public List<SimCommand> XpCommands { get; } = new();
    public List<SimDataref> XpDatarefs { get; } = new();
    public Dictionary<string, double[]> XpValues { get; } = new();
    public IReadOnlyList<SimCommand> Commands() => XpCommands;
    public IReadOnlyList<SimDataref> Datarefs() => XpDatarefs;
    public IReadOnlyList<DatarefReading> ReadDatarefs(IReadOnlyList<string> names) =>
        names.Select(n => new DatarefReading(n, XpValues.TryGetValue(n, out var v) ? v : null, null, XpDatarefs.Any(d => d.Name == n))).ToList();

    public bool SetRunning(bool running)
    {
        if (Running == running) return false;
        Running = running;
        Changed?.Invoke(AppEvent.Status);
        return true;
    }

    // Tool editor and learn mode: a session the tests feed by hand.
    public IReadOnlyList<string> ReadoutNames { get; } = new[] { "com1", "com2", "xpdr", "altimeter1" };
    public readonly List<string> Tried = new();
    public string? TryError;
    public LearnSession? Session;
    public bool LearnLVars = true;

    public string? TryAction(string action, string? unit)
    {
        if (TryError is not null) return TryError;
        lock (Tried) Tried.Add(unit is null ? action : $"{unit}:{action}");
        return null;
    }

    public LearnStatus GetLearn() => Session is { } s
        ? new LearnStatus(true, s.Settling(DateTimeOffset.Now), LearnLVars, s.Started, s.MutedCount, s.Candidates)
        : LearnStatus.Off;

    public LearnStatus StartLearning()
    {
        Session = new LearnSession(DateTimeOffset.Now, TimeSpan.Zero);
        Changed?.Invoke(AppEvent.Learn);
        return GetLearn();
    }

    public void StopLearning() { Session = null; Changed?.Invoke(AppEvent.Learn); }

    public void MuteLearned(LearnSource source, string name) { Session?.Mute(source, name); Changed?.Invoke(AppEvent.Learn); }

    // Explorer: a small aircraft.
    public bool BridgeUp = true;
    public readonly List<IReadOnlyList<string>> Reads = new();

    public IReadOnlyList<SimInput> Inputs() => new[]
    {
        new SimInput("AS430_GNS430_GPS_INNER", "DOUBLE", 0),
        new SimInput("LIGHTING_PANEL_1", "DOUBLE", 0.4),
        new SimInput("PA24_TAIL_NUMBER", "STRING", null),
    };

    public Task<(IReadOnlyList<SimLVar>? LVars, string? Why)> LVarsAsync() => Task.FromResult<(IReadOnlyList<SimLVar>?, string?)>(
        BridgeUp ? (new[] { new SimLVar("PA24_FUEL_PUMP_SWITCH", 1), new SimLVar("CLIKSTP_BRIDGE_VERSION", 6) }, null)
                 : (null, "Listing L-vars needs the WASM bridge, which isn't answering."));

    public Task<IReadOnlyList<ReadResult>> ReadAsync(IReadOnlyList<string> expressions)
    {
        lock (Reads) Reads.Add(expressions);
        return Task.FromResult<IReadOnlyList<ReadResult>>(expressions.Select(e => e.StartsWith("A:INDICATED ALTITUDE")
            ? new ReadResult(e, 4500, null) : new ReadResult(e, null, "Unknown variable")).ToList());
    }
}
