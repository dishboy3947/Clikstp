namespace Clikstp.Core;

/// <summary>
/// The heart of the service. Owns the state (which tool is selected, which page it is on),
/// turns pad events into sim actions, and tells the feedback layer what changed.
/// Thread-safe: the pad thread and the sim thread both call into it.
/// </summary>
public sealed class ToolController
{
    private const int MaxRepeat = 50;   // clamp for a burst of detents in one packet

    private volatile ToolSet _set;   // swapped by Reload
    private readonly ISimAdapter _sim;
    private readonly IFeedback _feedback;
    private readonly object _gate = new();
    private readonly Dictionary<string, int> _pages = new();
    private readonly Dictionary<string, string> _readouts = new();
    private readonly HashSet<string> _reportedNoPress = new();   // "toolId:side", reported once each

    private List<Tool> _available = new();
    private int _current;
    // What the user last picked in each layer; restored if it disappears and comes back, and when the pad comes back
    // to that layer.
    private readonly Dictionary<PadLayer, string> _wanted = new();
    private PadLayer _layer = PadLayer.Normal;
    private string _lastIds = "";
    private bool _started;
    private string? _idleShown;     // the idle text showing in place of a tool ("Awaiting sim connection"), if any
    private readonly HashSet<string> _reportedNoKey = new();   // "key:aircraft", reported once each

    /// <summary>What the pad, the page and the log show while no sim is connected (and no tool is offered).</summary>
    public const string IdleText = "Awaiting sim connection";

    /// <summary>What shows in the FD layer when this aircraft has none of its tools.</summary>
    public const string NoFdToolsText = "No FD tools here";

    private string? WantedId
    {
        get => _wanted.TryGetValue(_layer, out var id) ? id : null;
        set { if (value is null) _wanted.Remove(_layer); else _wanted[_layer] = value; }
    }

    /// <summary>Raised (outside the lock) whenever a tool becomes the selected one, by the big encoder or otherwise.</summary>
    public event Action<Tool>? Selected;

    public ToolController(ToolSet set, ISimAdapter sim, IFeedback feedback)
    {
        _set = set;
        _sim = sim;
        _feedback = feedback;

        _sim.ConnectionChanged += Refresh;
        _sim.InputEventsChanged += Refresh;
        _sim.ReadoutChanged += OnReadout;
        _sim.LVarChanged += (_, _) => Refresh();   // value requirements ("L:NAME!=1") can flip mid-flight

        Refresh();
        _started = true;
    }

    /// <summary>The tool set in use (changes on <see cref="Reload"/>).</summary>
    public ToolSet ToolSet => _set;

    /// <summary>
    /// Swap in a new tool set without restarting: the selected tool stays selected if it still exists, and pages
    /// are remembered per tool id. Used when tools.json is edited while the service runs.
    /// </summary>
    public void Reload(ToolSet set)
    {
        lock (_gate)
        {
            _set = set;
            _reportedNoPress.Clear();
            _reportedNoKey.Clear();
            var ids = set.Tools.Select(t => t.Id).ToHashSet();
            foreach (var stale in _pages.Keys.Where(k => !ids.Contains(k)).ToList()) _pages.Remove(stale);
        }
        Refresh();
    }

    public Tool? Current
    {
        get { lock (_gate) return _available.Count == 0 ? null : _available[_current]; }
    }

    public IReadOnlyList<Tool> Available
    {
        get { lock (_gate) return _available.ToList(); }
    }

    /// <summary>The pad's layer: the big encoder visits only that layer's tools.</summary>
    public PadLayer Layer
    {
        get { lock (_gate) return _layer; }
    }

    /// <summary>
    /// The pad changed layer (or told a newly connected app which one it's in): offer that layer's tools, back on the
    /// one last picked there. Also when the pad goes away (back to normal).
    /// </summary>
    public void SetLayer(PadLayer layer)
    {
        lock (_gate)
        {
            if (_layer == layer) return;
            _layer = layer;
        }
        _feedback.Message(layer == PadLayer.FlightDirector ? "Pad: flight director layer." : "Pad: normal layer.");
        Refresh();
    }

    // --- Pad input -------------------------------------------------------------------------

    public void Handle(DeviceInput input)
    {
        var controls = _set.Controls;
        if (input.Control == controls.Big)
        {
            HandleBig(input);
            return;
        }

        ActionSpec? action;
        string? message = null;
        Tool? unitTool;

        lock (_gate)
        {
            if (_available.Count == 0) return;
            var tool = _available[_current];
            unitTool = tool.Unit is null ? null : tool;
            var page = tool.Pages[PageOf(tool)];

            BoundControl? bound =
                input.Control == controls.Left ? page.Left :
                input.Control == controls.Right ? page.Right : null;
            if (bound is null) return;

            action = input.Kind switch
            {
                InputKind.Cw => bound.Cw,
                InputKind.Ccw => bound.Ccw,
                InputKind.Press => bound.Press,
                InputKind.Release => bound.Release,
                _ => null,
            };
            if (action is null)
            {
                // Say once why a press did nothing, so a tools.json without "press" isn't a silent mystery.
                if (input.Kind == InputKind.Press)
                {
                    string side = input.Control == controls.Left ? "left" : "right";
                    if (_reportedNoPress.Add($"{tool.Id}:{side}"))
                        message = $"{tool.Label}: the {side} encoder press does nothing in this tool (no \"press\" in tools.json).";
                }
                if (message is null) return;
            }
            else if (action.Kind == ActionKind.PageNext)
            {
                int next = (PageOf(tool) + 1) % tool.Pages.Count;
                _pages[tool.Id] = next;
                message = $"{tool.Label}: page {next + 1} of {tool.Pages.Count}";
                action = null;
            }
        }

        if (message is not null) _feedback.Message(message);
        if (action is null) return;

        // A unit tool's action is a template: fill it with the spelling of the unit this aircraft has.
        if (unitTool is { Unit: { } unit })
        {
            if (ActiveUnit?.Invoke(unit) is not { } variant)
            {
                _feedback.Message($"{unitTool.Label}: the unit isn't switched on.");
                return;
            }
            action = ActionSpec.Parse(Avionics.AvionicsCatalog.Fill(action.ToString(), variant));
        }

        if (!_sim.IsConnected)
        {
            _feedback.Message("Sim not connected.");
            return;
        }

        int times = input.Kind is InputKind.Cw or InputKind.Ccw ? Math.Clamp(input.Count, 1, MaxRepeat) : 1;
        for (int i = 0; i < times * action.Repeat; i++) _sim.Execute(action);
    }

    // --- FD layer keys ------------------------------------------------------------------------

    /// <summary>
    /// A key in the FD layer (2..16, not 5) went down or up: run the first of its "fdKeys" entries that this sim and
    /// aircraft can use, then bring up its tool ("select"), if it has one and it's offered. A key with nothing mapped
    /// here says so once per aircraft.
    /// </summary>
    public void HandleFdKey(int key, bool pressed)
    {
        if (!_sim.IsConnected) return;
        var binding = FdKeyFor(key);
        if (binding is null)
        {
            bool first;
            lock (_gate) first = _reportedNoKey.Add($"{key}:{_sim.AircraftPath}");
            if (pressed && first) _feedback.Message($"FD key {key}: nothing mapped for this aircraft (fdKeys in tools.json).");
            return;
        }

        var action = pressed ? binding.Press : binding.Release;
        if (action is not null) for (int i = 0; i < action.Repeat; i++) _sim.Execute(action);
        if (pressed && binding.Select is { } select) SelectTool(t => t.Id.Equals(select, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>What an FD key does right now: its first entry this sim and aircraft can use, or null.</summary>
    public FdKey? FdKeyFor(int key) =>
        _set.FdKeyList.FirstOrDefault(k => k.Key == key && IsOffered(k));

    /// <summary>The FD keys that do something right now, one per key, in key order.</summary>
    public IReadOnlyList<FdKey> OfferedFdKeys =>
        _set.FdKeyList.Where(IsOffered).GroupBy(k => k.Key).Select(g => g.First()).OrderBy(k => k.Key).ToList();

    private bool IsOffered(FdKey k) =>
        _sim.IsConnected
        && ForThisSim(new[] { k.Press, k.Release }.OfType<ActionSpec>())
        && AircraftMatch.Matches(k.Aircraft, _sim.AircraftPath)
        && (k.Requires is not { Count: > 0 } r || r.All(MeetsRequirement));

    private void HandleBig(DeviceInput input)
    {
        Tool tool;
        string? readout;

        lock (_gate)
        {
            if (_available.Count == 0) return;

            if (input.Kind is InputKind.Cw or InputKind.Ccw)
            {
                int n = _available.Count;
                int steps = Math.Clamp(input.Count, 1, 100);
                int dir = input.Kind == InputKind.Cw ? 1 : -1;
                _current = (((_current + dir * steps) % n) + n) % n;
                WantedId = _available[_current].Id;
            }
            else if (input.Kind != InputKind.Press)
            {
                return;   // a release does nothing; a press just re-announces the current tool
            }

            tool = _available[_current];
            readout = ReadoutFor(tool);
        }

        _feedback.ToolSelected(tool, readout);
        Selected?.Invoke(tool);
    }

    /// <summary>
    /// Selects the first offered tool whose keys drive this avionics family (as if the big encoder had been turned to
    /// it), with the usual feedback. Returns false when no such tool is offered.
    /// </summary>
    public bool SelectToolForKeys(string family) =>
        SelectTool(t => family.Equals(t.Unit, StringComparison.OrdinalIgnoreCase));

    /// <summary>Selects the first offered tool that matches, with the usual feedback. False when none matches.</summary>
    public bool SelectTool(Func<Tool, bool> match)
    {
        Tool tool;
        string? readout;
        lock (_gate)
        {
            int idx = _available.FindIndex(t => match(t));
            if (idx < 0) return false;
            if (idx == _current) return true;
            _current = idx;
            tool = _available[idx];
            WantedId = tool.Id;
            readout = ReadoutFor(tool);
        }
        _feedback.ToolSelected(tool, readout);
        Selected?.Invoke(tool);
        return true;
    }

    /// <summary>
    /// The active spelling of a catalog unit, or null when it isn't fitted or is switched off (the key router supplies
    /// it). Unit tools ("unit": "gns430") are offered only while it returns one, and their placeholders ({unit}, {h},
    /// {b}...) are filled from it. Without it, unit tools are never offered. Call <see cref="RefreshAvailability"/>
    /// when it changes.
    /// </summary>
    public Func<string, Avionics.UnitVariant?>? ActiveUnit { get; set; }

    /// <summary>Re-check which tools can be offered, e.g. after a GPS unit was switched on or off.</summary>
    public void RefreshAvailability() => Refresh();

    // --- Sim events -----------------------------------------------------------------------

    /// <summary>Recompute which tools can be offered (some need input events the aircraft has).</summary>
    private void Refresh()
    {
        Tool? announce = null;
        string? readout = null;
        string? listMessage = null;
        string? goIdle = null;

        lock (_gate)
        {
            string? before = _available.Count > 0 ? _available[_current].Id : null;
            string? keep = WantedId ?? before;

            _available = _set.Tools.Where(IsAvailable).ToList();
            int idx = keep is null ? -1 : _available.FindIndex(t => t.Id == keep);
            _current = idx >= 0 ? idx : 0;

            string? after = _available.Count > 0 ? _available[_current].Id : null;
            if (after is not null && after != before)
            {
                announce = _available[_current];
                readout = ReadoutFor(announce);
            }

            // No sim: nothing is offered, and the outputs show why instead of a tool (and stay quiet). The same in the
            // FD layer of an aircraft without its tools, so the screen doesn't keep showing the last normal tool.
            string? idle = after is not null ? null
                : !_sim.IsConnected ? IdleText
                : _layer == PadLayer.FlightDirector ? NoFdToolsText
                : null;
            if (idle is not null && idle != _idleShown) goIdle = idle;
            if (after is not null || idle is not null) _idleShown = idle;

            string ids = string.Join(",", _available.Select(t => t.Id));
            if (_started && ids != _lastIds && _available.Count > 0)
                listMessage = "Tools: " + string.Join(", ", _available.Select(t => t.Label));
            _lastIds = ids;
        }

        if (goIdle is not null) _feedback.Idle(goIdle);
        if (listMessage is not null) _feedback.Message(listMessage);
        if (announce is not null) { _feedback.ToolSelected(announce, readout); Selected?.Invoke(announce); }
    }

    private void OnReadout(string key, string text)
    {
        Tool? tool = null;

        lock (_gate)
        {
            _readouts[key] = text;
            if (_available.Count > 0 && _available[_current].Readout == key)
                tool = _available[_current];
        }

        if (tool is not null) _feedback.ReadoutChanged(tool, text);
    }

    // --- Helpers (call with the lock held, except IsAvailable which only reads the sim) -----

    // Nothing is offered without a sim: a tool picked then would only be a name with nothing behind it.
    private bool IsAvailable(Tool t) =>
        _sim.IsConnected
        && t.Layer == _layer
        && ForThisSim(ToolActions(t))
        && AircraftMatch.Matches(t.Aircraft, _sim.AircraftPath)
        && (t.Requires.Count == 0 || t.Requires.All(MeetsRequirement))
        && (t.Unit is null || ActiveUnit?.Invoke(t.Unit) is not null);

    // A tool with actions for another sim isn't offered (an X-Plane COM 1 next to the MSFS one). In X-Plane every
    // command and dataref a tool names must exist too: X-Plane lists them all, so they are its requirements.
    private bool ForThisSim(IEnumerable<ActionSpec> actions)
    {
        var family = _sim.Family;
        foreach (var a in actions)
        {
            if (a.Family == SimFamily.Any) continue;
            if (a.Family != family) return false;
            // A unit tool's names are templates ({unit}); the unit being there is its test.
            if (a.Family == SimFamily.XPlane && !a.Name.Contains('{') && !_sim.HasInputEvent(a.Name)) return false;
        }
        return true;
    }

    /// <summary>Every action a tool can send, on all its pages.</summary>
    public static IEnumerable<ActionSpec> ToolActions(Tool t)
    {
        foreach (var page in t.Pages)
            foreach (var c in new[] { page.Left, page.Right })
                foreach (var a in new[] { c.Cw, c.Ccw, c.Press, c.Release })
                    if (a is not null) yield return a;
    }

    // "NAME" needs that input event to exist; "!NAME" needs it to be absent (for fallback tools).
    // "L:NAME" needs that L-var to exist (bridge). "L:NAME!=1" / "L:NAME==1" compare its value, watched over plain
    // SimConnect; an unknown value counts as 0. Used to hide a GPS tool while its unit is switched off.
    private bool MeetsRequirement(string r)
    {
        if (Requirement.TryParseValue(r, out var name, out var equals, out var value))
        {
            _sim.WatchLVar(name);
            bool same = (_sim.LVarValue(name) ?? 0) == value;
            return equals ? same : !same;
        }
        bool not = r.StartsWith('!');
        string wanted = not ? r[1..] : r;
        bool has = Requirement.IsPattern(wanted) ? _sim.HasInputEventMatching(wanted) : _sim.HasInputEvent(wanted);
        return not ? !has : has;
    }

    private int PageOf(Tool t) => _pages.GetValueOrDefault(t.Id) % t.Pages.Count;

    private string? ReadoutFor(Tool t) =>
        t.Readout is { } key && _readouts.TryGetValue(key, out var v) ? v : null;
}
