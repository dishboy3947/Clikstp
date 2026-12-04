using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Clikstp.Core;

/// <summary>
/// Editing one tool in your tools.json without disturbing the rest of it: the edits are made to the text, so comments,
/// spacing and the other tools stay exactly as they were. Written tools are laid out like the shipped file: the plain
/// fields on one line, then one line per encoder.
/// </summary>
public static partial class ToolLibrary
{
    /// <summary>A tool as JSON, from your tools.json if it's there (Source "changed" or "yours"), else the shipped one.</summary>
    public sealed record ToolSource(JsonObject Json, string Source, bool Shipped);

    /// <summary>The definition of one tool, or null when no tool has that id.</summary>
    public static ToolSource? FindTool(string libraryJson, string? overlayJson, string id)
    {
        var shipped = FindIn(ParseObject(libraryJson, "the shipped tools.json"), id);
        var mine = overlayJson is null ? null : FindIn(ParseObject(overlayJson, "tools.json"), id);
        if (mine is not null) return new ToolSource(mine, shipped is null ? "yours" : "changed", shipped is not null);
        return shipped is null ? null : new ToolSource(shipped, "shipped", true);
    }

    /// <summary>The shipped version of a tool, or null.</summary>
    public static JsonObject? ShippedTool(string libraryJson, string id) => FindIn(ParseObject(libraryJson, "the shipped tools.json"), id);

    private static JsonObject? FindIn(JsonObject root, string id) =>
        Array(root, "tools").OfType<JsonObject>().FirstOrDefault(t => Same((string?)t["id"] ?? "", id)) is { } t
            ? (JsonObject)t.DeepClone() : null;

    /// <summary>
    /// Your tools.json with this tool in its "tools" list: replacing the one with the same id, or added at the end.
    /// Throws <see cref="FormatException"/> when the text or the tool can't be read, or the tool has no id.
    /// </summary>
    public static string WithTool(string overlayJson, JsonObject tool)
    {
        string id = (string?)tool["id"] ?? "";
        if (string.IsNullOrWhiteSpace(id)) throw new FormatException("The tool needs an id.");

        var map = MapTools(overlayJson);
        string text = FormatTool(tool, "    ");
        var bytes = map.Bytes;

        var existing = map.Tools.FindIndex(t => Same(t.Id ?? "", id));
        if (existing >= 0)
            return Splice(bytes, map.Tools[existing].Start, map.Tools[existing].End, text);
        if (map.Tools.Count > 0)
            return Splice(bytes, map.Tools[^1].End, map.Tools[^1].End, ",\n    " + text);
        if (map.ArrayStart >= 0)
            return Splice(bytes, map.ArrayStart, map.ArrayEnd, "[\n    " + text + "\n  ]");
        return Splice(bytes, map.RootOpen + 1, map.RootOpen + 1, "\n  \"tools\": [\n    " + text + "\n  ],");
    }

    /// <summary>Your tools.json without the tool of this id in its "tools" list (unchanged when it isn't there).</summary>
    public static string WithoutTool(string overlayJson, string id)
    {
        var map = MapTools(overlayJson);
        int i = map.Tools.FindIndex(t => Same(t.Id ?? "", id));
        if (i < 0) return overlayJson;
        var tools = map.Tools;
        // Take a separating comma with it: the one before (from the previous tool's end), or the one after.
        if (i > 0) return Splice(map.Bytes, tools[i - 1].End, tools[i].End, "");
        if (tools.Count > 1) return Splice(map.Bytes, tools[0].Start, tools[1].Start, "");
        return Splice(map.Bytes, tools[0].Start, tools[0].End, "");
    }

    private sealed record ToolSpan(string? Id, int Start, int End);

    private sealed record ToolMap(byte[] Bytes, int RootOpen, int ArrayStart, int ArrayEnd, List<ToolSpan> Tools);

    // Where the "tools" array and each tool in it sit in the text (byte offsets).
    private static ToolMap MapTools(string overlayJson)
    {
        var bytes = Encoding.UTF8.GetBytes(overlayJson);
        var tools = new List<ToolSpan>();
        int rootOpen, arrayStart = -1, arrayEnd = -1;
        try
        {
            var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) throw new FormatException("tools.json must be a JSON object.");
            rootOpen = (int)reader.TokenStartIndex;
            while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
            {
                string name = reader.GetString() ?? "";
                reader.Read();
                if (!name.Equals("tools", StringComparison.OrdinalIgnoreCase) || reader.TokenType != JsonTokenType.StartArray)
                {
                    reader.Skip();
                    continue;
                }
                arrayStart = (int)reader.TokenStartIndex;
                while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                {
                    int start = (int)reader.TokenStartIndex;
                    bool isObject = reader.TokenType == JsonTokenType.StartObject;
                    reader.Skip();
                    int end = (int)reader.BytesConsumed;
                    string? id = null;
                    if (isObject)
                    {
                        var node = JsonNode.Parse(bytes.AsSpan(start, end - start), Node, Doc) as JsonObject;
                        id = node?["id"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                    }
                    tools.Add(new ToolSpan(id, start, end));
                }
                arrayEnd = (int)reader.BytesConsumed;
            }
        }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }
        return new ToolMap(bytes, rootOpen, arrayStart, arrayEnd, tools);
    }

    private static string Splice(byte[] bytes, int start, int end, string text) =>
        Encoding.UTF8.GetString(bytes, 0, start) + text + Encoding.UTF8.GetString(bytes, end, bytes.Length - end);

    // --- Layout of a written tool -------------------------------------------------------------------

    private static readonly JsonSerializerOptions Compact = new()
    {
        WriteIndented = false,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly string[] ControlOrder = { "cw", "ccw", "press", "release" };

    /// <summary>
    /// A tool laid out like the shipped tools.json:
    /// <code>
    /// {
    ///   "id": "x", "label": "X", "readout": "com1",
    ///   "left":  { "cw": "...", "ccw": "..." },
    ///   "right": { "cw": "...", "ccw": "..." }
    /// }
    /// </code>
    /// <paramref name="indent"/> is the indentation of the opening brace's line.
    /// </summary>
    public static string FormatTool(JsonObject tool, string indent = "")
    {
        string inner = indent + "  ";
        var lines = new List<string>();
        var plain = new List<string>();
        foreach (var (key, value) in tool)
        {
            if (key is "left" or "right" or "pages") continue;
            plain.Add($"{Json(key)}: {Inline(value)}");
        }
        if (plain.Count > 0) lines.Add(inner + string.Join(", ", plain));

        foreach (var side in new[] { "left", "right" })
            if (tool[side] is JsonObject b) lines.Add($"{inner}{Json(side)}:{(side == "left" ? "  " : " ")}{Binding(b)}");

        if (tool["pages"] is JsonArray pages)
        {
            var pageTexts = pages.Select(p =>
            {
                if (p is not JsonObject page) return inner + "  " + Inline(p);
                var parts = new List<string>();
                foreach (var side in new[] { "left", "right" })
                    if (page[side] is JsonObject b) parts.Add($"{inner}    {Json(side)}:{(side == "left" ? "  " : " ")}{Binding(b)}");
                foreach (var (key, value) in page)
                    if (key is not ("left" or "right")) parts.Add($"{inner}    {Json(key)}: {Inline(value)}");
                return $"{inner}  {{\n{string.Join(",\n", parts)}\n{inner}  }}";
            });
            lines.Add($"{inner}\"pages\": [\n{string.Join(",\n", pageTexts)}\n{inner}]");
        }

        return "{\n" + string.Join(",\n", lines) + "\n" + indent + "}";
    }

    // { "cw": "...", "ccw": "...", "press": "...", "release": "..." } in that order, others after.
    private static string Binding(JsonObject b)
    {
        var parts = ControlOrder.Where(k => b[k] is not null).Select(k => $"{Json(k)}: {Inline(b[k])}")
            .Concat(b.Where(p => !ControlOrder.Contains(p.Key)).Select(p => $"{Json(p.Key)}: {Inline(p.Value)}"));
        return "{ " + string.Join(", ", parts) + " }";
    }

    private static string Inline(JsonNode? node)
    {
        string compact = node is null ? "null" : node.ToJsonString(Compact);
        // A little air inside short arrays and objects, as in the shipped file: [ "a", "b" ] and { "k": "v" }.
        return node switch
        {
            JsonArray a when a.Count > 0 => "[ " + string.Join(", ", a.Select(Inline)) + " ]",
            JsonObject o when o.Count > 0 => "{ " + string.Join(", ", o.Select(p => $"{Json(p.Key)}: {Inline(p.Value)}")) + " }",
            _ => compact,
        };
    }

    private static string Json(string s) => JsonSerializer.Serialize(s, Compact);
}
