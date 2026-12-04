using System.Text.Json;

namespace Clikstp.Core.Avionics;

/// <summary>A pad key that avionics tools use: its number (1..16), keycap legend, and the function it performs.</summary>
public sealed record KeySpec(int Key, string Legend, string Function);

/// <summary>How an "enabled" rule compares its L-var: a bit set (A2A's bitmask), equal, or not equal.</summary>
public enum EnabledOp { HasBit, Equals, NotEquals }

/// <summary>
/// One spelling of an avionics unit. Present when every <see cref="DetectAll"/> condition holds (an input event exists,
/// "!NAME" one doesn't, "L:NAME" an L-var exists). Switched off when its <see cref="Disabled"/> L-var reads 1, or when
/// its enabled rule (<see cref="EnabledLVar"/> <see cref="EnabledOp"/> <see cref="EnabledValue"/>) isn't met.
/// <see cref="Unit"/>, <see cref="Range"/> and <see cref="Vars"/> fill {unit} / {range} / {name} in the candidates and in
/// unit tools' actions; <see cref="Style"/> picks the candidates written for it.
/// </summary>
public sealed record UnitVariant(string Id, string Detect, string? Unit, string? Range, string? Disabled, string? Style)
{
    /// <summary>All the detect conditions; the first is <see cref="Detect"/>.</summary>
    public IReadOnlyList<string> DetectAll { get; init; } = new[] { Detect };

    public string? EnabledLVar { get; init; }
    public EnabledOp EnabledOp { get; init; }
    public double EnabledValue { get; init; }

    /// <summary>Extra {name} placeholders, e.g. the GTN 650's H-event prefix ("h": "GTN650_2").</summary>
    public IReadOnlyDictionary<string, string> Vars { get; init; } = new Dictionary<string, string>();
}

/// <summary>A way to perform one function: its actions and the input events that must exist for it to apply.</summary>
public sealed record Candidate(string Press, string? Release, IReadOnlyList<string> Requires, string? Style);

/// <summary>
/// An avionics unit (GNS 530, GTN 750, G5 #1...): its variants and, per pad-key function, candidates in order. A unit
/// with no key bindings (a G5) still has variants, for the tools that turn its knobs.
/// </summary>
public sealed record Family(
    string Id,
    string Label,
    IReadOnlyList<UnitVariant> Variants,
    IReadOnlyDictionary<string, IReadOnlyList<Candidate>> Bindings);

/// <summary>
/// The avionics naming schemes (data/avionics/msfs.json, shipped as defaults\avionics.json): which pad keys do what,
/// and how each family spells those functions in different aircraft.
/// </summary>
public sealed record AvionicsCatalog(IReadOnlyList<KeySpec> Keys, IReadOnlyList<Family> Families)
{
    public static AvionicsCatalog Empty { get; } = new(Array.Empty<KeySpec>(), Array.Empty<Family>());

    public Family? FindFamily(string id) =>
        Families.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public static AvionicsCatalog LoadFile(string path) => Parse(File.ReadAllText(path));

    /// <summary>
    /// The shipped catalog with the user's avionics.json on top: entries in its "keys", "families" and "bindings"
    /// replace or add to the shipped ones by name, so a user file only needs what it changes (a new spelling, a
    /// fix). Throws <see cref="FormatException"/> on bad JSON or an invalid result.
    /// </summary>
    public static AvionicsCatalog Merge(string libraryJson, string? overlayJson)
    {
        if (overlayJson is null) return Parse(libraryJson);
        var options = new System.Text.Json.Nodes.JsonNodeOptions { PropertyNameCaseInsensitive = false };
        var doc = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        System.Text.Json.Nodes.JsonObject Obj(string json, string what)
        {
            try { return System.Text.Json.Nodes.JsonNode.Parse(json, options, doc) as System.Text.Json.Nodes.JsonObject
                         ?? throw new FormatException($"{what} must be a JSON object."); }
            catch (JsonException ex) { throw new FormatException($"Invalid JSON in {what}: {ex.Message}", ex); }
        }

        var library = Obj(libraryJson, "the shipped avionics.json");
        var overlay = Obj(overlayJson, "avionics.json");
        foreach (var section in new[] { "keys", "families", "bindings" })
        {
            if (overlay[section] is not System.Text.Json.Nodes.JsonObject mine) continue;
            if (library[section] is not System.Text.Json.Nodes.JsonObject theirs) library[section] = theirs = new();
            foreach (var (name, value) in mine) theirs[name] = value?.DeepClone();
        }
        return Parse(library.ToJsonString());
    }

    public static AvionicsCatalog Parse(string json)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });
        var root = doc.RootElement;

        var keys = new List<KeySpec>();
        if (root.TryGetProperty("keys", out var keysEl))
            foreach (var k in keysEl.EnumerateObject())
            {
                if (!int.TryParse(k.Name, out int n) || n is < 1 or > 16)
                    throw new FormatException($"Key \"{k.Name}\" must be a number from 1 to 16");
                keys.Add(new KeySpec(n, Str(k.Value, "legend") ?? "", Str(k.Value, "function")
                    ?? throw new FormatException($"Key {n} has no \"function\"")));
            }

        var sets = new Dictionary<string, Dictionary<string, IReadOnlyList<Candidate>>>(StringComparer.OrdinalIgnoreCase);
        if (root.TryGetProperty("bindings", out var bindingsEl))
            foreach (var set in bindingsEl.EnumerateObject())
            {
                var functions = new Dictionary<string, IReadOnlyList<Candidate>>(StringComparer.OrdinalIgnoreCase);
                foreach (var fn in set.Value.EnumerateObject())
                    if (!fn.Name.StartsWith('_'))   // "_about" and other notes
                        functions[fn.Name] = fn.Value.EnumerateArray().Select(c => ParseCandidate(c, $"{set.Name}.{fn.Name}")).ToList();
                sets[set.Name] = functions;
            }

        var families = new List<Family>();
        if (root.TryGetProperty("families", out var famEl))
            foreach (var f in famEl.EnumerateObject())
            {
                var variants = f.Value.GetProperty("variants").EnumerateArray().Select(v => ParseVariant(v, f.Name)).ToList();
                string? setName = Str(f.Value, "bindings");
                IReadOnlyDictionary<string, IReadOnlyList<Candidate>> bindings = new Dictionary<string, IReadOnlyList<Candidate>>();
                if (setName is not null)
                {
                    if (!sets.TryGetValue(setName, out var found))
                        throw new FormatException($"Family {f.Name} uses bindings \"{setName}\", which don't exist");
                    bindings = found;
                }
                families.Add(new Family(f.Name, Str(f.Value, "label") ?? f.Name, variants, bindings));
            }

        var catalog = new AvionicsCatalog(keys, families);
        catalog.Validate();
        return catalog;
    }

    // Every action string must parse, so a typo fails at load instead of on a key press mid-flight.
    private void Validate()
    {
        foreach (var family in Families)
            foreach (var (fn, candidates) in family.Bindings)
                foreach (var c in candidates)
                    foreach (var variant in family.Variants)
                    {
                        if (c.Style is not null && c.Style != variant.Style) continue;
                        try
                        {
                            ActionSpec.Parse(Fill(c.Press, variant));
                            if (c.Release is not null) ActionSpec.Parse(Fill(c.Release, variant));
                        }
                        catch (FormatException ex)
                        {
                            throw new FormatException($"{family.Id}.{fn}: {ex.Message}");
                        }
                    }
    }

    /// <summary>Replaces {unit}, {range} and the variant's own vars with its values.</summary>
    public static string Fill(string template, UnitVariant v)
    {
        var s = template;
        if (v.Unit is not null) s = s.Replace("{unit}", v.Unit, StringComparison.Ordinal);
        if (v.Range is not null) s = s.Replace("{range}", v.Range, StringComparison.Ordinal);
        foreach (var (name, value) in v.Vars) s = s.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return s;
    }

    // "detect" is one input event or a list that must all exist; "enabled": { "lvar": "AvionicsConfiguration", "bit": 8 }.
    private static UnitVariant ParseVariant(JsonElement v, string family)
    {
        var detect = v.TryGetProperty("detect", out var d) && d.ValueKind == JsonValueKind.Array
            ? d.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList()
            : Str(v, "detect") is { } one ? new List<string> { one } : new List<string>();
        if (detect.Count == 0) throw new FormatException($"A {family} variant has no \"detect\"");

        string? enabledLVar = null;
        var enabledOp = EnabledOp.HasBit;
        double enabledValue = 0;
        if (v.TryGetProperty("enabled", out var en))
        {
            string where = $"{family} variant {Str(v, "id")}";
            if (en.ValueKind == JsonValueKind.String)
                (enabledLVar, enabledOp, enabledValue) = ParseRule(en.GetString() ?? "", where);
            else
            {
                enabledLVar = Str(en, "lvar") ?? throw new FormatException($"{where}: \"enabled\" needs \"lvar\"");
                if (!en.TryGetProperty("bit", out var b) || !b.TryGetInt64(out var bit) || bit <= 0)
                    throw new FormatException($"{where}: \"enabled\" needs a positive \"bit\"");
                enabledValue = bit;
            }
        }

        var vars = new Dictionary<string, string>(StringComparer.Ordinal);
        if (v.TryGetProperty("vars", out var vs) && vs.ValueKind == JsonValueKind.Object)
            foreach (var p in vs.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.String) vars[p.Name] = p.Value.GetString() ?? "";

        return new UnitVariant(Str(v, "id") ?? "", detect[0], Str(v, "unit"), Str(v, "range"), Str(v, "disabled"), Str(v, "style"))
        {
            DetectAll = detect,
            EnabledLVar = enabledLVar,
            EnabledOp = enabledOp,
            EnabledValue = enabledValue,
            Vars = vars,
        };
    }

    /// <summary>
    /// An "enabled" rule as text: "L:AvionicsConfiguration &amp; 8" (bit set), "L:G5 == 1", "L:SOME_FLAG != 0".
    /// The L: prefix is optional.
    /// </summary>
    public static (string LVar, EnabledOp Op, double Value) ParseRule(string text, string where)
    {
        var m = System.Text.RegularExpressions.Regex.Match(text.Trim(), @"^(?:L:)?([^\s&=!]+)\s*(&|==|!=)\s*(-?[0-9.]+)$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success || !double.TryParse(m.Groups[3].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var value))
            throw new FormatException($"{where}: bad \"enabled\" rule \"{text}\" (expected NAME & bit, NAME == value or NAME != value)");
        var op = m.Groups[2].Value switch { "&" => EnabledOp.HasBit, "==" => EnabledOp.Equals, _ => EnabledOp.NotEquals };
        if (op == EnabledOp.HasBit && (value <= 0 || value != Math.Floor(value)))
            throw new FormatException($"{where}: the bit in \"{text}\" must be a positive whole number");
        return (m.Groups[1].Value, op, value);
    }

    private static Candidate ParseCandidate(JsonElement c, string where)
    {
        string press = Str(c, "press") ?? throw new FormatException($"A candidate in {where} has no \"press\"");
        var requires = c.TryGetProperty("requires", out var r) ? r.EnumerateArray().Select(x => x.GetString() ?? "").ToList() : new List<string>();
        return new Candidate(press, Str(c, "release"), requires, Str(c, "style"));
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()
            : null;
}
