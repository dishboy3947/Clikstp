namespace Clikstp.Core;

/// <summary>What one encoder does for a tool. Any slot may be empty.</summary>
public sealed record BoundControl(ActionSpec? Cw, ActionSpec? Ccw, ActionSpec? Press, ActionSpec? Release)
{
    public static BoundControl None { get; } = new(null, null, null, null);
}

/// <summary>One page of a tool: the small encoders' bindings. Most tools have one page.</summary>
public sealed record ToolPage(BoundControl Left, BoundControl Right);

/// <summary>
/// A thing the big encoder can select (COM1, NAV2, transponder, a GNS unit...).
/// <paramref name="Requires"/> lists MSFS input event names that must exist for the tool to be offered.
/// <paramref name="Readout"/> names the sim value shown while the tool is selected.
/// <paramref name="Speak"/> is how the tool's name is pronounced aloud, when the label would be read badly, use phonetics.
/// <paramref name="Display"/> is the short text for the pad's screen (21 characters at most).
/// <paramref name="Unit"/> names an avionics unit in the catalog (data/avionics: "gns430", "g5-1"...). Such a tool is
/// offered only while that unit is in the aircraft and switched on; its actions may use the unit's placeholders
/// ({unit}, {h}, {b}...), filled from whichever spelling the aircraft uses; and the pad's GPS keys drive that unit
/// while the tool is selected.
/// <paramref name="Aircraft"/>, when given, limits the tool to aircraft whose path matches one of these patterns
/// (see <see cref="AircraftMatch"/>): "Cessna_172SP_G1000.acf", "*Baron*", "!Kitfox".
/// <paramref name="Layer"/> is the pad layer the tool belongs to ("layer": "fd" in tools.json): the big encoder
/// only visits the tools of the layer the pad is in.
/// </summary>
public sealed record Tool(
    string Id,
    string Label,
    string? Readout,
    IReadOnlyList<string> Requires,
    IReadOnlyList<ToolPage> Pages,
    string? Speak = null,
    string? Display = null,
    string? Unit = null,
    IReadOnlyList<string>? Aircraft = null,
    PadLayer Layer = PadLayer.Normal)
{
    /// <summary>What the pad's screen shows for this tool.</summary>
    public string ScreenText => Display ?? Label;
}

/// <summary>
/// What one key does in the pad's FD (flight director) layer ("fdKeys" in tools.json). A key can have several
/// entries, one per sim or aircraft: the first one that can be offered right now is used, by the same rules as a
/// tool (its actions' sim, "requires", "aircraft"; in X-Plane its command or dataref must exist).
/// <paramref name="Select"/>: the FD tool to bring up when the key is pressed (HDG shows the heading tool).
/// </summary>
public sealed record FdKey(
    string Id,
    int Key,
    string Label,
    ActionSpec? Press,
    ActionSpec? Release = null,
    IReadOnlyList<string>? Requires = null,
    IReadOnlyList<string>? Aircraft = null,
    string? Select = null);

/// <summary>Which control number is which encoder.</summary>
public sealed record ControlMap(byte Left = 0, byte Right = 1, byte Big = 2);

public sealed record ToolSet(ControlMap Controls, IReadOnlyList<Tool> Tools, IReadOnlyList<FdKey>? FdKeys = null)
{
    /// <summary>The FD layer's key bindings (none when tools.json has no "fdKeys").</summary>
    public IReadOnlyList<FdKey> FdKeyList => FdKeys ?? Array.Empty<FdKey>();
}

/// <summary>
/// Which aircraft a tool is for ("aircraft" in tools.json), matched against the loaded aircraft's path: X-Plane's
/// .acf ("Aircraft/Laminar Research/Cessna 172 SP/Cessna_172SP_G1000.acf") or MSFS's aircraft folder. Case doesn't
/// matter, nor does / versus \. A pattern with * is a wildcard over the whole path; one without is found anywhere in
/// it ("Cessna_172SP_G1000.acf" matches that file and not "Cessna_172SP.acf"). "!pattern" excludes. The tool is for
/// the aircraft when it matches at least one plain pattern (if there are any) and no "!" one.
/// </summary>
public static class AircraftMatch
{
    public static bool Matches(IReadOnlyList<string>? patterns, string? aircraftPath)
    {
        if (patterns is not { Count: > 0 }) return true;
        if (string.IsNullOrWhiteSpace(aircraftPath)) return false;   // not known yet: wait for it
        string path = Norm(aircraftPath);
        bool anyInclude = false, included = false;
        foreach (var raw in patterns)
        {
            var p = raw.Trim();
            if (p.Length == 0) continue;
            bool exclude = p[0] == '!';
            if (exclude) p = p[1..].Trim();
            bool hit = One(Norm(p), path);
            if (exclude) { if (hit) return false; }
            else { anyInclude = true; included |= hit; }
        }
        return !anyInclude || included;
    }

    private static string Norm(string s) => s.Replace('\\', '/').ToLowerInvariant();

    private static bool One(string pattern, string path)
    {
        if (!pattern.Contains('*')) return path.Contains(pattern, StringComparison.Ordinal);
        var re = "^" + string.Join(".*", pattern.Split('*').Select(System.Text.RegularExpressions.Regex.Escape)) + "$";
        return System.Text.RegularExpressions.Regex.IsMatch(path, re);
    }
}
