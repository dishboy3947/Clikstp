namespace Clikstp.Core.Avionics;

/// <summary>
/// Sends pad key presses to the right avionics unit, and tells unit tools which spelling of their unit is fitted. The
/// keys go to the selected tool's unit when that tool names one ("unit": "gns430"). Otherwise they go to the aircraft's primary unit: the first that's present and switched on, in
/// catalog order (530, 430, G1000). In that case a key press first selects the primary unit's tool, since the next
/// interactions are likely on that GPS too; a selected secondary unit (the 430 under a 530) is left selected.
/// Re-resolves whenever the aircraft's input events or a unit's disabled L-var change, so swapping avionics on the
/// tablet moves the keys within a second. Thread-safe.
/// </summary>
public sealed class KeyRouter
{
    private AvionicsCatalog _catalog;
    private readonly ISimAdapter _sim;
    private readonly Func<Tool?> _currentTool;
    private readonly Action<string> _log;
    private readonly Func<ResolvedFamily, bool>? _selectTool;
    private readonly object _gate = new();
    private readonly HashSet<string> _reportedMissing = new();
    private IReadOnlyList<ResolvedFamily> _families = Array.Empty<ResolvedFamily>();
    private string _lastSummary = "";
    private string? _lastUnit;   // X-Plane: the unit whose tool was selected last (see PickTarget)

    /// <param name="selectTool">Selects the tool for a unit, e.g. <c>f => controller.SelectTool(t => KeyRouter.ToolMatches(t, f))</c>.</param>
    public KeyRouter(AvionicsCatalog catalog, ISimAdapter sim, Func<Tool?> currentTool, Action<string> log,
        Func<ResolvedFamily, bool>? selectTool = null)
    {
        _catalog = catalog;
        _sim = sim;
        _currentTool = currentTool;
        _log = log;
        _selectTool = selectTool;

        _sim.ConnectionChanged += () => { lock (_gate) _lastUnit = null; };
        _sim.ConnectionChanged += Resolve;
        _sim.InputEventsChanged += Resolve;
        _sim.LVarChanged += (name, _) =>
        {
            if (KeyResolver.DisabledVariables(_catalog).Contains(name, StringComparer.OrdinalIgnoreCase)) Resolve();
        };
        Resolve();
    }

    /// <summary>The families found on the loaded aircraft (present, switched on or off).</summary>
    public IReadOnlyList<ResolvedFamily> Families
    {
        get { lock (_gate) return _families; }
    }

    /// <summary>The unit the keys would go to right now, or null.</summary>
    public ResolvedFamily? Target
    {
        get
        {
            var tool = _currentTool();
            lock (_gate) return PickTarget(tool);
        }
    }

    /// <summary>
    /// True when this tool belongs to this unit: it names it ("unit": "gns430"), or, in an older tools.json without
    /// "unit", it requires the unit's own detect event (AS430_GNS430_GPS_INNER).
    /// </summary>
    public static bool ToolMatches(Tool tool, ResolvedFamily family) =>
        tool.Unit is not null
            ? tool.Unit.Equals(family.Family.Id, StringComparison.OrdinalIgnoreCase)
            : tool.Requires.Any(r => r.Equals(family.Variant.Detect, StringComparison.OrdinalIgnoreCase));

    /// <summary>A tool was selected: if it belongs to a unit with keys, that unit keeps the keys in X-Plane (see PickTarget).</summary>
    public void NoteTool(Tool tool)
    {
        lock (_gate)
            if (_families.FirstOrDefault(f => f.Active && HasKeys(f) && ToolMatches(tool, f)) is { } match)
                _lastUnit = match.Family.Id;
    }

    /// <summary>Swap in an edited catalog (avionics.json saved) and re-resolve the loaded aircraft.</summary>
    public void Reload(AvionicsCatalog catalog)
    {
        lock (_gate)
        {
            _catalog = catalog;
            _lastSummary = "";   // log the new resolution even if it reads the same
        }
        Resolve();
    }

    /// <summary>Raised (outside any lock) when the units found or their on/off state change.</summary>
    public event Action? Changed;

    /// <summary>
    /// The spelling this unit uses on the loaded aircraft, if it's there and switched on; else null. Unit tools are
    /// offered only while this returns a variant, and their placeholders are filled from it.
    /// </summary>
    public UnitVariant? ActiveVariant(string unitId)
    {
        lock (_gate)
            return _families.FirstOrDefault(f => f.Active && f.Family.Id.Equals(unitId, StringComparison.OrdinalIgnoreCase))?.Variant;
    }

    public void Resolve()
    {
        if (_sim.IsConnected)
            foreach (var v in KeyResolver.DisabledVariables(_catalog)) _sim.WatchLVar(v);

        var families = _sim.IsConnected
            ? KeyResolver.Resolve(_catalog, _sim.HasInputEvent, _sim.LVarValue)
            : Array.Empty<ResolvedFamily>();

        string summary = families.Count == 0
            ? "Keys: no GPS unit found."
            : "Keys: " + string.Join(", ", families.Select(f =>
                $"{f.Label} ({(!f.Active ? "switched off" : f.Family.Bindings.Count == 0 ? "on" : $"{f.Keys.Count} keys")}, {f.Variant.Id}{DisabledNote(f)})"));

        bool changed;
        lock (_gate)
        {
            _families = families;
            changed = summary != _lastSummary;
            _lastSummary = summary;
            if (changed) _reportedMissing.Clear();
        }
        if (changed && _sim.IsConnected) _log(summary);
        if (changed) Changed?.Invoke();
    }

    // For an active unit with a disabled L-var: what that L-var read, so "on" can be told apart from "not read yet".
    private string DisabledNote(ResolvedFamily f)
    {
        if (!f.Active) return "";
        var note = "";
        foreach (var name in new[] { f.Variant.Disabled, f.Variant.EnabledLVar }.OfType<string>())
        {
            double? v = _sim.LVarValue(name);
            note += v is null ? $", {name} not read yet" : $", {name}={v.Value.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        }
        return note;
    }

    /// <summary>A key went down (pressed = true) or up.</summary>
    public void Handle(int key, bool pressed)
    {
        ResolvedFamily? target;
        KeyBinding? binding = null;
        bool onGpsTool;
        var tool = _currentTool();
        lock (_gate)
        {
            onGpsTool = tool is not null && _families.Any(f => HasKeys(f) && ToolMatches(tool, f));
            target = PickTarget(tool);
            target?.Keys.TryGetValue(key, out binding);
        }

        if (target is null)
        {
            if (pressed) _log($"Key {key}: no GPS unit is switched on.");
            return;
        }

        // Not on a GPS tool: bring up the primary GPS first (the screen and knobs follow). Only on the press, and
        // only for a key that does something, so a stray unmapped key doesn't change the selection.
        if (pressed && binding is not null && !onGpsTool)
            _selectTool?.Invoke(target);

        if (binding is null)
        {
            bool first;
            lock (_gate) first = _reportedMissing.Add($"{target.Family.Id}:{key}");
            if (pressed && first) _log($"Key {key}: nothing mapped for the {target.Label} in this aircraft.");
            return;
        }

        var action = pressed ? binding.Press : binding.Release;
        if (action is not null) for (int i = 0; i < action.Repeat; i++) _sim.Execute(action);
    }

    // The selected tool's unit if it's switched on and has keys, else the primary unit: the first switched-on one with
    // keys. A G5 has knobs but no keys, so on a G5 tool the keys still go to the GPS. Call with the lock held.
    // X-Plane registers every built-in unit's commands in every aircraft, so "the first one present" means nothing
    // there: the keys stay with the unit whose tool was selected last (GNS 1 until one is), until the sim reconnects.
    private ResolvedFamily? PickTarget(Tool? tool)
    {
        if (tool is not null)
        {
            var match = _families.FirstOrDefault(f => f.Active && HasKeys(f) && ToolMatches(tool, f));
            if (match is not null)
            {
                _lastUnit = match.Family.Id;
                return match;
            }
        }
        if (_sim.Family == SimFamily.XPlane && _lastUnit is { } last
            && _families.FirstOrDefault(f => f.Active && HasKeys(f) && f.Family.Id == last) is { } kept)
            return kept;
        return _families.FirstOrDefault(f => f.Active && HasKeys(f));
    }

    private static bool HasKeys(ResolvedFamily f) => f.Family.Bindings.Count > 0;
}
