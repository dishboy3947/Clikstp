using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clikstp.Core;

/// <summary>
/// The shipped tools are a library, read fresh from the app's defaults folder on every start, so app updates reach
/// everyone. The user's tools.json only holds changes on top of it:
/// <code>
/// {
///   "extends": "shipped",          // marks this as an overlay (an older full copy doesn't have it)
///   "hide":  [ "nav2" ],           // library tools to leave out
///   "order": [ "gns530", "com1" ], // these first, in this order; the rest follow in library order
///   "tools": [ ... ],              // a tool with a library id replaces it; a new id adds a tool
///   "controls": { ... }            // optional, replaces the library's
/// }
/// </code>
/// Everything is merged into one tools.json document and parsed by <see cref="ToolConfigLoader"/>, so the same
/// validation applies to both.
/// </summary>
public static partial class ToolLibrary
{
    public const string OverlayMarker = "shipped";

    /// <summary>What a new config folder starts with: no changes, and how to make them.</summary>
    public const string StarterOverlay = """
        {
          // Your changes to the tools that ship with the app. The shipped list itself lives beside the app
          // (defaults\tools.json) and is read fresh on every start, so updates reach you automatically.
          // Saved edits here apply within a second.
          "extends": "shipped",

          // Tool ids to leave out, e.g. [ "nav2", "xpdr" ].
          "hide": [],

          // Tool ids to put first, in this order; the rest follow in the shipped order, e.g. [ "gns530", "com1" ].
          "order": [],

          // Your own tools, written like the shipped ones. Using a shipped tool's id replaces that tool; a new id adds
          // one. Copy a tool from defaults\tools.json as a starting point.
          "tools": []
        }
        """;

    private static readonly JsonDocumentOptions Doc = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly JsonNodeOptions Node = new() { PropertyNameCaseInsensitive = true };

    /// <summary>True when this text is an overlay (has "extends"), false for an older full tools.json.</summary>
    public static bool IsOverlay(string userJson)
    {
        try { return JsonNode.Parse(userJson, Node, Doc) is JsonObject o && o.ContainsKey("extends"); }
        catch (JsonException) { return false; }
    }

    /// <summary>
    /// Library + overlay, parsed. <paramref name="warnings"/> gets ids in "hide" or "order" that match no tool
    /// (probably renamed in an update). Throws <see cref="FormatException"/> on bad JSON or bad tools.
    /// </summary>
    public static ToolSet Merge(string libraryJson, string? overlayJson, out IReadOnlyList<string> warnings)
    {
        var notes = new List<string>();
        warnings = notes;

        var library = ParseObject(libraryJson, "the shipped tools.json");
        var tools = (library["tools"] as JsonArray ?? new JsonArray()).Select(n => n?.DeepClone()).OfType<JsonObject>().ToList();
        var fdKeys = (library["fdKeys"] as JsonArray ?? new JsonArray()).Select(n => n?.DeepClone()).OfType<JsonObject>().ToList();

        if (overlayJson is not null)
        {
            var overlay = ParseObject(overlayJson, "tools.json");

            foreach (var t in Array(overlay, "tools").OfType<JsonObject>())
            {
                string id = (string?)t["id"] ?? throw new FormatException("tools.json: a tool is missing its id.");
                int at = tools.FindIndex(x => Same((string?)x["id"], id));
                if (at >= 0) tools[at] = (JsonObject)t.DeepClone();
                else tools.Add((JsonObject)t.DeepClone());
            }

            // FD keys work like tools: the same id replaces a shipped entry, a new id is added. Yours come first, so
            // for a key with several entries (one per sim or aircraft) yours is tried before the shipped one.
            var yourKeys = new List<JsonObject>();
            foreach (var k in Array(overlay, "fdKeys").OfType<JsonObject>())
            {
                string id = (string?)k["id"] ?? throw new FormatException("tools.json: an fdKeys entry is missing its id.");
                fdKeys.RemoveAll(x => Same((string?)x["id"], id));
                yourKeys.Add((JsonObject)k.DeepClone());
            }
            fdKeys.InsertRange(0, yourKeys);

            // Checked before hiding: a hidden tool keeps its place in "order" (the page saves the full list, so it comes
            // back where it was when shown again), and that's not a stale id.
            var known = tools.Select(x => (string?)x["id"]).OfType<string>().ToList();

            foreach (var id in Strings(overlay, "hide"))
            {
                int removed = tools.RemoveAll(x => Same((string?)x["id"], id));
                if (removed == 0) notes.Add($"tools.json hides \"{id}\", but there's no tool with that id.");
            }

            var order = Strings(overlay, "order").ToList();
            foreach (var id in order.Where(id => !known.Any(k => Same(k, id))))
                notes.Add($"tools.json orders \"{id}\", but there's no tool with that id.");
            if (order.Count > 0)
            {
                int Rank(JsonObject x)
                {
                    int i = order.FindIndex(id => Same((string?)x["id"], id));
                    return i >= 0 ? i : int.MaxValue;
                }
                tools = tools.Select((t, i) => (t, i)).OrderBy(p => Rank(p.t)).ThenBy(p => p.i).Select(p => p.t).ToList();
            }

            if (overlay["controls"] is JsonObject controls) library["controls"] = controls.DeepClone();
        }

        var merged = new JsonObject
        {
            ["controls"] = library["controls"]?.DeepClone(),
            ["tools"] = new JsonArray(tools.Select(t => (JsonNode)t).ToArray()),
            ["fdKeys"] = new JsonArray(fdKeys.Select(k => (JsonNode)k).ToArray()),
        };
        return ToolConfigLoader.Parse(merged.ToJsonString());
    }

    /// <summary>One tool as the layout editor sees it: shown or hidden, and where it comes from.</summary>
    /// <param name="Source">"shipped" (as the app ships it), "changed" (a shipped tool your tools.json replaces) or
    /// "yours" (only in your tools.json).</param>
    public sealed record LayoutEntry(Tool Tool, bool Hidden, string Source);

    /// <summary>
    /// Every tool, hidden ones included, in the order the big encoder visits them (hidden ones where they'd be if shown).
    /// Throws <see cref="FormatException"/> like <see cref="Merge"/>.
    /// </summary>
    public static IReadOnlyList<LayoutEntry> Layout(string libraryJson, string? overlayJson)
    {
        var overlay = overlayJson is null ? new JsonObject() : ParseObject(overlayJson, "tools.json");
        var hidden = Strings(overlay, "hide").ToList();
        var mine = Array(overlay, "tools").OfType<JsonObject>().Select(t => (string?)t["id"]).OfType<string>().ToList();
        var shipped = (ParseObject(libraryJson, "the shipped tools.json")["tools"] as JsonArray ?? new JsonArray())
            .OfType<JsonObject>().Select(t => (string?)t["id"]).OfType<string>().ToList();

        overlay.Remove("hide");
        var all = Merge(libraryJson, overlay.ToJsonString(), out _);
        return all.Tools.Select(t => new LayoutEntry(t,
            hidden.Any(h => Same(h, t.Id)),
            !mine.Any(m => Same(m, t.Id)) ? "shipped" : shipped.Any(x => Same(x, t.Id)) ? "changed" : "yours")).ToList();
    }

    /// <summary>The ids your tools.json pins in "order" (empty: the shipped order).</summary>
    public static IReadOnlyList<string> Order(string? overlayJson) =>
        overlayJson is null ? System.Array.Empty<string>() : Strings(ParseObject(overlayJson, "tools.json"), "order").ToList();

    /// <summary>
    /// Your tools.json with new "hide" and "order" lists, everything else (comments, your own tools, spacing) kept as
    /// it is. A list that isn't there yet is added at the top. Throws <see cref="FormatException"/> on JSON it can't
    /// read. An empty order means "the shipped order".
    /// </summary>
    public static string WithLayout(string overlayJson, IEnumerable<string> hide, IEnumerable<string> order)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(overlayJson);
        var found = new Dictionary<string, (int Start, int End)>(StringComparer.OrdinalIgnoreCase);
        int rootOpen = -1;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                throw new FormatException("tools.json must be a JSON object.");
            rootOpen = (int)reader.TokenStartIndex;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string name = reader.GetString() ?? "";   // a property name at the top level
                reader.Read();
                int start = (int)reader.TokenStartIndex;
                reader.Skip();
                int end = (int)reader.BytesConsumed;
                if (name.Equals("hide", StringComparison.OrdinalIgnoreCase) || name.Equals("order", StringComparison.OrdinalIgnoreCase))
                    found[name] = (start, end);
            }
        }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }

        static string List(IEnumerable<string> ids)
        {
            var items = ids.Select(id => JsonSerializer.Serialize(id)).ToList();
            return items.Count == 0 ? "[]" : "[ " + string.Join(", ", items) + " ]";
        }

        var edits = new List<(int Start, int End, string Text)>();
        var inserts = new List<string>();
        foreach (var (name, ids) in new[] { ("hide", hide), ("order", order) })
        {
            if (found.TryGetValue(name, out var span)) edits.Add((span.Start, span.End, List(ids)));
            else inserts.Add($"\n  \"{name}\": {List(ids)},");
        }
        if (inserts.Count > 0) edits.Add((rootOpen + 1, rootOpen + 1, string.Concat(inserts)));

        var result = new System.Text.StringBuilder();
        int at = 0;
        foreach (var (start, end, text) in edits.OrderBy(e => e.Start))
        {
            result.Append(System.Text.Encoding.UTF8.GetString(bytes, at, start - at)).Append(text);
            at = end;
        }
        result.Append(System.Text.Encoding.UTF8.GetString(bytes, at, bytes.Length - at));
        return result.ToString();
    }

    private static JsonObject ParseObject(string json, string what)
    {
        try
        {
            return JsonNode.Parse(json, Node, Doc) as JsonObject ?? throw new FormatException($"{what} must be a JSON object.");
        }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }
    }

    private static IEnumerable<JsonNode?> Array(JsonObject o, string name) => o[name] as JsonArray ?? new JsonArray();

    private static IEnumerable<string> Strings(JsonObject o, string name) =>
        Array(o, name).Select(n => n?.GetValueKind() == JsonValueKind.String ? (string?)n : null).OfType<string>();

    private static bool Same(string? a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}