using System.Text.Json;
using System.Text.RegularExpressions;

namespace Clikstp.Core;

/// <summary>Loads tools.json into runtime tool definitions. Fails early on any bad action string.</summary>
public static class ToolConfigLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static ToolSet LoadFile(string path) => Parse(File.ReadAllText(path));

    public static ToolSet Parse(string json)
    {
        ConfigDto dto;
        try { dto = JsonSerializer.Deserialize<ConfigDto>(json, Options) ?? throw new FormatException("The config is empty."); }
        catch (JsonException ex) { throw new FormatException($"Invalid JSON: {ex.Message}", ex); }

        var c = dto.Controls ?? new ControlsDto();
        if (c.Left == c.Right || c.Left == c.Big || c.Right == c.Big)
            throw new FormatException("controls: left, right and big must be three different control numbers.");

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tools = new List<Tool>();
        foreach (var t in dto.Tools ?? new List<ToolDto>())
        {
            if (string.IsNullOrWhiteSpace(t.Id)) throw new FormatException("A tool is missing its id.");
            if (!ids.Add(t.Id)) throw new FormatException($"Duplicate tool id \"{t.Id}\".");

            try { tools.Add(Build(t)); }
            catch (FormatException ex) { throw new FormatException($"Tool \"{t.Id}\": {ex.Message}", ex); }
        }

        var keyIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var fdKeys = new List<FdKey>();
        foreach (var k in dto.FdKeys ?? new List<FdKeyDto>())
        {
            if (string.IsNullOrWhiteSpace(k.Id)) throw new FormatException("An fdKeys entry is missing its id.");
            if (!keyIds.Add(k.Id)) throw new FormatException($"Duplicate fdKeys id \"{k.Id}\".");
            try { fdKeys.Add(BuildKey(k)); }
            catch (FormatException ex) { throw new FormatException($"fdKeys \"{k.Id}\": {ex.Message}", ex); }
        }

        return new ToolSet(new ControlMap(c.Left, c.Right, c.Big), tools, fdKeys);
    }

    private static FdKey BuildKey(FdKeyDto k)
    {
        // Keys 1 and 5 are the pad's layer keys (RGB, FD): they never report in the FD layer.
        if (k.Key is < 2 or > 16 || k.Key == 5) throw new FormatException("\"key\" must be 2..16, and not 5 (the FD layer key).");
        var vars = new Dictionary<string, string>();
        var press = Act(k.Press, vars, false);
        var release = Act(k.Release, vars, false);
        if (press is null && release is null) throw new FormatException("needs a \"press\" (or \"release\") action.");
        if (press?.Kind == ActionKind.PageNext || release?.Kind == ActionKind.PageNext)
            throw new FormatException("page:next only works on an encoder.");
        return new FdKey(k.Id, k.Key, string.IsNullOrWhiteSpace(k.Label) ? k.Id : k.Label.Trim(), press, release,
            k.Requires is { Count: > 0 } r ? r.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() : null,
            k.Aircraft is { Count: > 0 } a ? a.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() : null,
            string.IsNullOrWhiteSpace(k.Select) ? null : k.Select.Trim());
    }

    // "layer": "fd" (also "flightdirector" / "flight-director") or "normal"; missing is normal.
    private static PadLayer ParseLayer(string? text) => text?.Trim().ToLowerInvariant() switch
    {
        null or "" or "normal" => PadLayer.Normal,
        "fd" or "flightdirector" or "flight-director" => PadLayer.FlightDirector,
        _ => throw new FormatException($"\"layer\" must be \"normal\" or \"fd\", not \"{text}\"."),
    };

    private static Tool Build(ToolDto t)
    {
        var vars = t.Vars ?? new Dictionary<string, string>();

        // "unit" names a catalog unit; "keys" is its older name. A unit tool's actions may keep placeholders the tool
        // doesn't define ({unit}, {h}...): the unit's active spelling fills them when the tool is used.
        string? unit = !string.IsNullOrWhiteSpace(t.Unit) ? t.Unit.Trim() : !string.IsNullOrWhiteSpace(t.Keys) ? t.Keys.Trim() : null;
        bool open = unit is not null;

        var pages = new List<ToolPage>();
        if (t.Pages is { Count: > 0 })
        {
            foreach (var p in t.Pages) pages.Add(new ToolPage(Bind(p.Left, vars, open), Bind(p.Right, vars, open)));
        }
        else if (t.Left is not null || t.Right is not null)
        {
            pages.Add(new ToolPage(Bind(t.Left, vars, open), Bind(t.Right, vars, open)));
        }
        else
        {
            throw new FormatException("needs \"left\"/\"right\" bindings or a \"pages\" list.");
        }

        var requires = (t.Requires ?? new List<string>()).Select(r => Subst(r, vars)).ToList();
        return new Tool(t.Id, string.IsNullOrWhiteSpace(t.Label) ? t.Id : t.Label, t.Readout, requires, pages,
            string.IsNullOrWhiteSpace(t.Speak) ? null : t.Speak,
            string.IsNullOrWhiteSpace(t.Display) ? null : t.Display.Trim(),
            unit,
            t.Aircraft is { Count: > 0 } a ? a.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).ToList() : null,
            ParseLayer(t.Layer));
    }

    private static BoundControl Bind(BindingDto? b, Dictionary<string, string> vars, bool open)
    {
        if (b is null) return BoundControl.None;
        return new BoundControl(Act(b.Cw, vars, open), Act(b.Ccw, vars, open), Act(b.Press, vars, open), Act(b.Release, vars, open));
    }

    private static ActionSpec? Act(string? text, Dictionary<string, string> vars, bool open) =>
        string.IsNullOrWhiteSpace(text) ? null : ActionSpec.Parse(Subst(text, vars, open));

    /// <summary>
    /// Replaces {name} with the tool's variables, e.g. {k} -> L. With <paramref name="open"/> (unit tools), unknown
    /// placeholders stay for the unit's spelling to fill; otherwise they're an error.
    /// </summary>
    private static string Subst(string text, Dictionary<string, string> vars, bool open = false) =>
        Regex.Replace(text, @"\{(\w+)\}", m =>
            vars.TryGetValue(m.Groups[1].Value, out var v) ? v
            : open ? m.Value
            : throw new FormatException($"unknown variable {m.Value} in \"{text}\""));

    /// <summary>The placeholders still left in a text, e.g. ["unit", "h"].</summary>
    public static IEnumerable<string> Placeholders(string text) =>
        Regex.Matches(text, @"\{(\w+)\}").Select(m => m.Groups[1].Value);

    // --- JSON shapes -------------------------------------------------------------------------

    private sealed class ConfigDto
    {
        public ControlsDto? Controls { get; set; }
        public List<ToolDto>? Tools { get; set; }
        public List<FdKeyDto>? FdKeys { get; set; }
    }

    private sealed class FdKeyDto
    {
        public string Id { get; set; } = "";
        public int Key { get; set; }
        public string? Label { get; set; }
        public string? Press { get; set; }
        public string? Release { get; set; }
        public List<string>? Requires { get; set; }
        public List<string>? Aircraft { get; set; }
        public string? Select { get; set; }
    }

    private sealed class ControlsDto
    {
        public byte Left { get; set; } = 0;
        public byte Right { get; set; } = 1;
        public byte Big { get; set; } = 2;
    }

    private sealed class ToolDto
    {
        public string Id { get; set; } = "";
        public string? Label { get; set; }
        public string? Readout { get; set; }
        public string? Speak { get; set; }
        public string? Display { get; set; }
        public string? Unit { get; set; }
        public string? Keys { get; set; }   // the older name for "unit"
        public Dictionary<string, string>? Vars { get; set; }
        public List<string>? Requires { get; set; }
        public List<string>? Aircraft { get; set; }
        public string? Layer { get; set; }
        public BindingDto? Left { get; set; }
        public BindingDto? Right { get; set; }
        public List<PageDto>? Pages { get; set; }
    }

    private sealed class PageDto
    {
        public BindingDto? Left { get; set; }
        public BindingDto? Right { get; set; }
    }

    private sealed class BindingDto
    {
        public string? Cw { get; set; }
        public string? Ccw { get; set; }
        public string? Press { get; set; }
        public string? Release { get; set; }
    }
}
