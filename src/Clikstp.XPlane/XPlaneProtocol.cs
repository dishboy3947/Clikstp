using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clikstp.XPlane;

/// <summary>A dataref's value as X-Plane sends it: a number, an array of numbers, or text (base64 "data").</summary>
public sealed record DrefValue(double[]? Numbers, string? Text)
{
    /// <summary>One number: the element at <paramref name="index"/> of an array (element 0 when -1), or the value.</summary>
    public double? At(int index)
    {
        if (Numbers is not { Length: > 0 } n) return null;
        int i = index < 0 ? 0 : index;
        return i < n.Length ? n[i] : null;
    }
}

/// <summary>
/// A command or dataref from X-Plane's lists. <see cref="Type"/> is null for commands; <see cref="Description"/> is
/// X-Plane's own words for a command ("COM 1 standby: flip"), when it gave them.
/// </summary>
public sealed record XpItem(long Id, string Name, string? Type, string? Description = null);

/// <summary>
/// The X-Plane web API's messages (developer.x-plane.com, "X-Plane Web API"): builders for what we send and parsers
/// for what comes back. Pure, so it can be tested without X-Plane.
/// </summary>
public static class XPlaneProtocol
{
    /// <summary>The oldest API version we can use: v2 (X-Plane 12.1.4) added commands.</summary>
    public const string Version = "v2";

    /// <summary>The newest version X-Plane offers that's v2 or later ("v3" on 12.4), or null when it's too old.</summary>
    public static string? PickVersion(IEnumerable<string> versions) =>
        versions
            .Select(v => (Text: v, N: v.Length > 1 && v[0] == 'v' && int.TryParse(v[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0))
            .Where(v => v.N >= 2)
            .OrderByDescending(v => v.N)
            .Select(v => v.Text)
            .FirstOrDefault();

    public const int DefaultPort = 8086;

    // --- WebSocket requests ---

    public static string SubscribeDatarefs(int reqId, IEnumerable<long> ids) =>
        Request(reqId, "dataref_subscribe_values", new JsonObject
        {
            ["datarefs"] = new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["id"] = id }).ToArray()),
        });

    public static string UnsubscribeDatarefs(int reqId, IEnumerable<long> ids) =>
        Request(reqId, "dataref_unsubscribe_values", new JsonObject
        {
            ["datarefs"] = new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["id"] = id }).ToArray()),
        });

    /// <summary>Ask to be told whenever these commands start or stop (from the cockpit, a key, anything).</summary>
    public static string SubscribeCommands(int reqId, IEnumerable<long> ids) =>
        Request(reqId, "command_subscribe_is_active", new JsonObject
        {
            ["commands"] = new JsonArray(ids.Select(id => (JsonNode)new JsonObject { ["id"] = id }).ToArray()),
        });

    public static string UnsubscribeAllCommands(int reqId) =>
        Request(reqId, "command_unsubscribe_is_active", new JsonObject { ["commands"] = "all" });

    public static string SetDataref(int reqId, long id, double value, int index = -1)
    {
        var item = new JsonObject { ["id"] = id, ["value"] = Number(value) };
        if (index >= 0) item["index"] = index;
        return Request(reqId, "dataref_set_values", new JsonObject { ["datarefs"] = new JsonArray(item) });
    }

    /// <summary>Hold a command down (<paramref name="active"/>) or let it go.</summary>
    public static string SetCommandActive(int reqId, long id, bool active) =>
        Request(reqId, "command_set_is_active", new JsonObject
        {
            ["commands"] = new JsonArray(new JsonObject { ["id"] = id, ["is_active"] = active }),
        });

    /// <summary>The REST body for running a command once: a duration of 0 is press-and-release.</summary>
    public const string ActivateOnceBody = """{"duration":0}""";

    private static string Request(int reqId, string type, JsonObject parameters) =>
        new JsonObject { ["req_id"] = reqId, ["type"] = type, ["params"] = parameters }.ToJsonString();

    // Whole numbers go out as integers, so int datarefs accept them.
    private static JsonNode Number(double value) =>
        value == Math.Floor(value) && Math.Abs(value) < 1e15 ? JsonValue.Create((long)value) : JsonValue.Create(value);

    // --- Responses ---

    /// <summary>The "versions" of GET /api/capabilities, and X-Plane's version.</summary>
    public static (IReadOnlyList<string> Versions, string? XPlane) ParseCapabilities(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var versions = new List<string>();
        if (root.TryGetProperty("api", out var api) && api.TryGetProperty("versions", out var v) && v.ValueKind == JsonValueKind.Array)
            versions.AddRange(v.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!));
        string? xp = root.TryGetProperty("x-plane", out var x) && x.TryGetProperty("version", out var xv) ? xv.ToString() : null;
        return (versions, xp);
    }

    /// <summary>
    /// The "data" list of GET /datarefs or /commands (with fields=id,name[,value_type]). Tolerant: a bare array, ids as
    /// numbers (signed or unsigned 64-bit) or strings.
    /// </summary>
    public static IReadOnlyList<XpItem> ParseList(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var list = new List<XpItem>();
        var root = doc.RootElement;
        var data = root.ValueKind == JsonValueKind.Array ? root
            : root.ValueKind == JsonValueKind.Object && root.TryGetProperty("data", out var d) ? d : default;
        if (data.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in data.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("id", out var id) || Id(id) is not { } n) continue;
            if (!e.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || name.GetString() is not { Length: > 0 } s) continue;
            string? type = e.TryGetProperty("value_type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            string? description = e.TryGetProperty("description", out var ds) && ds.ValueKind == JsonValueKind.String ? ds.GetString() : null;
            list.Add(new XpItem(n, s, type, string.IsNullOrWhiteSpace(description) ? null : description));
        }
        return list;
    }

    private static long? Id(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.Number when id.TryGetInt64(out long l) => l,
        JsonValueKind.Number when id.TryGetUInt64(out ulong u) => unchecked((long)u),
        JsonValueKind.Number when id.TryGetDouble(out double f) && f >= 0 && f == Math.Floor(f) => (long)f,
        JsonValueKind.String when long.TryParse(id.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long sl) => sl,
        _ => null,
    };

    /// <summary>The number in a count reply ({"data": n}), or null.</summary>
    public static int? ParseCount(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("data", out var d)
            && d.TryGetInt32(out int n) ? n : null;
    }

    /// <summary>The value in a REST reply ({"data": value}).</summary>
    public static DrefValue? ParseValueReply(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("data", out var data) ? Value(data) : null;
    }

    /// <summary>A WebSocket message from X-Plane, sorted out.</summary>
    /// <param name="Active">For "command_update_is_active": command id → running now.</param>
    public sealed record Message(string Type, IReadOnlyDictionary<long, DrefValue>? Values, int? ReqId, bool Success, string? Error,
        IReadOnlyDictionary<long, bool>? Active = null);

    public static Message ParseMessage(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
        int? reqId = root.TryGetProperty("req_id", out var r) && r.TryGetInt32(out int rid) ? rid : null;
        bool success = root.TryGetProperty("success", out var s) && s.ValueKind == JsonValueKind.True;
        string? error = root.TryGetProperty("error_message", out var em) ? em.GetString()
            : root.TryGetProperty("error_code", out var ec) ? ec.GetString() : null;

        Dictionary<long, DrefValue>? values = null;
        if (type == "dataref_update_values" && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
        {
            values = new();
            foreach (var p in data.EnumerateObject())
                if (long.TryParse(p.Name, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && Value(p.Value) is { } v)
                    values[id] = v;
        }
        Dictionary<long, bool>? active = null;
        if (type == "command_update_is_active" && root.TryGetProperty("data", out var cdata) && cdata.ValueKind == JsonValueKind.Object)
        {
            active = new();
            foreach (var p in cdata.EnumerateObject())
                if (long.TryParse(p.Name, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    active[id] = p.Value.ValueKind == JsonValueKind.True;
        }
        return new Message(type, values, reqId, success, error, active);
    }

    /// <summary>A value as sent: number, array of numbers, or a base64 string ("data" datarefs, decoded, trailing NULs cut).</summary>
    public static DrefValue? Value(JsonElement e)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Number:
                return new DrefValue(new[] { e.GetDouble() }, null);
            case JsonValueKind.True or JsonValueKind.False:
                return new DrefValue(new[] { e.ValueKind == JsonValueKind.True ? 1.0 : 0.0 }, null);
            case JsonValueKind.Array:
                return new DrefValue(e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Number ? x.GetDouble() : 0).ToArray(), null);
            case JsonValueKind.String:
                string raw = e.GetString() ?? "";
                try { return new DrefValue(null, Encoding.UTF8.GetString(Convert.FromBase64String(raw)).TrimEnd('\0')); }
                catch (FormatException) { return new DrefValue(null, raw); }
            default:
                return null;
        }
    }

    /// <summary>"sim/foo[2]" → ("sim/foo", 2); "sim/foo" → ("sim/foo", -1).</summary>
    public static (string Name, int Index) SplitIndex(string name)
    {
        var n = name.Trim();
        if (n.Length > 2 && n.Length > 1 && (n[0] is 'L' or 'l') && n[1] == ':') n = n[2..];   // "L:" from MSFS-style requirements
        if (n.EndsWith(']'))
        {
            int open = n.LastIndexOf('[');
            if (open > 0 && int.TryParse(n[(open + 1)..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int i))
                return (n[..open], i);
        }
        return (n, -1);
    }
}

/// <summary>
/// Which datarefs learn mode watches. Watching all of X-Plane's (tens of thousands, many changing every frame) would
/// drown the cockpit change in noise and traffic, so: the cockpit-side "sim/" groups (switches, radios, autopilot,
/// controls, the knobs of gauges...), and every add-on dataref (an aircraft's own), except text blobs.
/// </summary>
public static class XPlaneLearn
{
    private static readonly string[] CockpitPrefixes =
    {
        "sim/cockpit2/switches/", "sim/cockpit2/radios/actuators/", "sim/cockpit2/autopilot/", "sim/cockpit2/controls/",
        "sim/cockpit2/engine/actuators/", "sim/cockpit2/gauges/actuators/", "sim/cockpit2/EFIS/", "sim/cockpit2/ice/",
        "sim/cockpit2/fuel/fuel_tank_selector", "sim/cockpit2/fuel/fuel_pump", "sim/cockpit2/pressurization/actuators/",
        "sim/cockpit2/annunciators/", "sim/cockpit2/clock_timer/", "sim/cockpit/switches/", "sim/cockpit/electrical/",
    };

    public static bool Watch(XpItem d) =>
        d.Type != "data"
        && (!d.Name.StartsWith("sim/", StringComparison.Ordinal)
            || CockpitPrefixes.Any(p => d.Name.StartsWith(p, StringComparison.Ordinal)));
}
