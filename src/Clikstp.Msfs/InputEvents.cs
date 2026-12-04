using System.Collections.Concurrent;
using System.Globalization;
using Clikstp.Core;
using Microsoft.FlightSimulator.SimConnect;

namespace Clikstp.Msfs;

/// <summary>
/// The loaded aircraft's input events (B: variables) and the actions that go straight through SimConnect: listing
/// and refreshing the events, their values, input-event writes, level steps (dimmers), and client (K:) events.
/// Also writes inputevents.txt. Lookups are thread-safe; everything that touches SimConnect runs on the worker thread.
/// </summary>
internal sealed class InputEvents
{
    private readonly ISimSession _session;
    private readonly object _gate = new();
    private readonly Dictionary<string, ulong> _byName = new(StringComparer.OrdinalIgnoreCase);   // guarded by _gate
    private readonly Dictionary<ulong, string> _byHash = new();                                   // guarded by _gate
    private readonly Dictionary<string, string> _types = new(StringComparer.OrdinalIgnoreCase);   // guarded by _gate
    private bool _enumPending;                                                                    // guarded by _gate

    private readonly ConcurrentDictionary<ulong, double> _values = new();   // written by the worker
    private readonly HashSet<ulong> _subscribed = new();                   // worker thread only
    private readonly LevelStepper _levels = new();                         // worker thread only
    private readonly Dictionary<ulong, string> _stepNames = new();         // worker thread only, for the log
    private readonly Dictionary<string, Ev> _events = new();               // worker thread only: client event ids

    public InputEvents(ISimSession session) => _session = session;

    /// <summary>Raised when the list changes (aircraft loaded, enumeration finished). On the worker thread.</summary>
    public event Action? Changed;

    /// <summary>Raised with (name, value) when an input event's value changes. On the worker thread.</summary>
    public event Action<string, double>? ValueChanged;

    /// <summary>Raised a couple of seconds after an enumeration, when the values have had time to arrive.</summary>
    public event Action? Settled;

    public bool Has(string name)
    {
        lock (_gate) return _byName.ContainsKey(name);
    }

    /// <summary>True when some input event's name matches the pattern (* = anything).</summary>
    public bool HasMatching(string pattern)
    {
        lock (_gate) return _byName.Keys.Any(n => Requirement.Matches(pattern, n));
    }

    public IReadOnlyList<InputEventInfo> Snapshot()
    {
        var work = new List<(string Name, ulong Hash, string Type)>();
        lock (_gate)
            foreach (var (name, hash) in _byName) work.Add((name, hash, _types.GetValueOrDefault(name, "?")));
        return work.OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase)
            .Select(w => new InputEventInfo(w.Name, w.Type, _values.TryGetValue(w.Hash, out var v) ? v : null))
            .ToList();
    }

    public string[] Names()
    {
        lock (_gate) return _byName.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    // --- Connection lifecycle (worker thread) ----------------------------------------------------

    /// <summary>A new connection: subscriptions and event ids belong to the old one.</summary>
    public void OnConnecting()
    {
        _events.Clear();
        _values.Clear();
        _subscribed.Clear();
        ResetLevels();
    }

    public void Clear()
    {
        lock (_gate)
        {
            _byName.Clear();
            _byHash.Clear();
            _types.Clear();
        }
        _values.Clear();
        _subscribed.Clear();
        ResetLevels();
    }

    public void Attach(SimConnect sc)
    {
        sc.OnRecvEnumerateInputEvents += OnEnumerated;
        sc.OnRecvSubscribeInputEvent += OnValue;
    }

    public void RequestList()
    {
        if (_session.Sc is not { } sc) return;
        lock (_gate) _enumPending = true;
        sc.EnumerateInputEvents(InReq.Enumerate);
    }

    private DateTime? _settleAt;   // worker thread only

    /// <summary>Called by the worker loop: raises <see cref="Settled"/> once the values have had time to arrive.</summary>
    public void Tick()
    {
        if (_settleAt is { } at && DateTime.UtcNow >= at)
        {
            _settleAt = null;
            Settled?.Invoke();
        }
    }

    private void OnEnumerated(SimConnect sender, SIMCONNECT_RECV_ENUMERATE_INPUT_EVENTS data)
    {
        lock (_gate)
        {
            // The first packet of a fresh enumeration replaces the old list in one step, so listeners never see a
            // half-empty list in between.
            if (_enumPending) { _byName.Clear(); _types.Clear(); _byHash.Clear(); ResetLevels(); _enumPending = false; }

            foreach (var o in data.rgData)
            {
                var d = (SIMCONNECT_INPUT_EVENT_DESCRIPTOR)o;
                _byName[d.Name] = d.Hash;
                _byHash[d.Hash] = d.Name;
                _types[d.Name] = d.eType.ToString();
            }
        }

        // Subscribing makes the sim report each input event's current value (and later changes). The value is what
        // tells a click knob (always 0) from a level (0..1) or a setting (e.g. 29.92) in inputevents.txt.
        foreach (var o in data.rgData)
        {
            var d = (SIMCONNECT_INPUT_EVENT_DESCRIPTOR)o;
            if (_subscribed.Add(d.Hash)) sender.SubscribeInputEvent(d.Hash);
        }

        _settleAt = DateTime.UtcNow.AddSeconds(2);   // enumeration may span several packets, and values need a moment
        Changed?.Invoke();
    }

    private void OnValue(SimConnect sender, SIMCONNECT_RECV_SUBSCRIBE_INPUT_EVENT data)
    {
        double? level = DecodeDouble(data.Value);
        if (level is null) return;
        _values[data.Hash] = level.Value;

        string? name;
        lock (_gate) _byHash.TryGetValue(data.Hash, out name);
        if (name is not null) ValueChanged?.Invoke(name, level.Value);

        if (_session.Sc is { } sc && _levels.OnReported(data.Hash, level.Value, DateTime.UtcNow) is { } write)
            WriteLevel(sc, data.Hash, write);
    }

    // --- Actions (worker thread) ------------------------------------------------------------------

    public void Write(SimConnect sc, ActionSpec action)
    {
        if (!TryHash(action.Name, out var hash)) return;
        sc.SetInputEvent(hash, action.Value);
        _session.Note(sc, $"set input event {action.Name} = {action.Value}");
    }

    public void Step(SimConnect sc, ActionSpec action)
    {
        if (!TryHash(action.Name, out var hash)) return;
        _stepNames[hash] = action.Name;
        var now = DateTime.UtcNow;

        // Every input event is already subscribed, so the current level is usually known before the first click.
        if (!_levels.HasLevel(hash) && _values.TryGetValue(hash, out var known))
            _levels.OnReported(hash, known, now);

        var outcome = _levels.Step(hash, action, now);

        // Not reported yet: make sure it is subscribed (once); the clicks wait for the first report.
        if (outcome.NeedsLevel && _subscribed.Add(hash)) sc.SubscribeInputEvent(hash);
        if (outcome.Write is { } value) WriteLevel(sc, hash, value);
    }

    public void FireClientEvent(SimConnect sc, ActionSpec action)
    {
        sc.TransmitClientEvent(SimConnect.SIMCONNECT_OBJECT_ID_USER, EventId(sc, action.Name), action.Data,
            Grp.Pad, SIMCONNECT_EVENT_FLAG.GROUPID_IS_PRIORITY);
        _session.Note(sc, $"transmit event {action.Name} data={action.Data}");
    }

    private bool TryHash(string name, out ulong hash)
    {
        lock (_gate)
            if (_byName.TryGetValue(name, out hash)) return true;
        _session.Log($"No input event named {name} in this aircraft.");
        return false;
    }

    private void WriteLevel(SimConnect sc, ulong hash, double value)
    {
        sc.SetInputEvent(hash, value);
        _session.Note(sc, $"step input event {_stepNames.GetValueOrDefault(hash, hash.ToString("X"))} -> {value}");
    }

    private void ResetLevels()
    {
        _levels.Reset();
        _stepNames.Clear();
    }

    private Ev EventId(SimConnect sc, string name)
    {
        if (_events.TryGetValue(name, out var id)) return id;

        // Client events and system-event subscriptions share one id space in SimConnect, so start well clear of
        // Sys.AircraftLoaded (1) rather than at 1.
        id = (Ev)(1000 + _events.Count);
        _events[name] = id;
        sc.MapClientEventToSimEvent(id, name);
        _session.Note(sc, $"map event {name}");
        sc.AddClientEventToNotificationGroup(Grp.Pad, id, false);
        _session.Note(sc, $"add event {name} to group");
        sc.SetNotificationGroupPriority(Grp.Pad, SimConnect.SIMCONNECT_GROUP_PRIORITY_HIGHEST);
        _session.Note(sc, $"set group priority (after {name})");
        return id;
    }

    // The value arrives either as the eight bytes of a double or as an array holding a number.
    private static double? DecodeDouble(object? raw)
    {
        if (raw is Array arr && arr.Length > 0)
        {
            if (arr.Length >= 8 && arr.Cast<object?>().All(x => x is byte))
                return BitConverter.ToDouble(arr.Cast<byte>().ToArray(), 0);
            raw = arr.GetValue(0);
        }

        try { return raw is null ? null : Convert.ToDouble(raw, CultureInfo.InvariantCulture); }
        catch { return null; }
    }

    // --- inputevents.txt ----------------------------------------------------------------------------

    /// <summary>
    /// Writes every input event of the loaded aircraft, with its type and last value, to inputevents.txt, and logs
    /// which avionics names it has. This is how to find out why a tool isn't offered.
    /// </summary>
    public void Dump(string directory, string? aircraftPath)
    {
        string[] names;
        var rows = new List<(string Name, string Type, string Value)>();
        lock (_gate)
        {
            names = _byName.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            foreach (var n in names)
            {
                string value = _values.TryGetValue(_byName[n], out var v) ? v.ToString("G6", CultureInfo.InvariantCulture) : "-";
                rows.Add((n, _types.GetValueOrDefault(n, "?"), value));
            }
        }

        static string YesNo(string[] all, Func<string, bool> match) => all.Any(match) ? "yes" : "no";
        bool Starts(string n, string p) => n.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        bool Has(string n, string p) => n.Contains(p, StringComparison.OrdinalIgnoreCase);

        string path = Path.Combine(directory, "inputevents.txt");
        string where = path;
        try
        {
            int width = rows.Count == 0 ? 10 : rows.Max(r => r.Name.Length) + 2;
            var lines = new List<string>
            {
                $"# Input events of {aircraftPath ?? "the loaded aircraft"}",
                "# The value is what the sim reported when this was written. How to read it:",
                "#   always 0           a click knob or button: write +1 / -1 (or 1 for a button) with input:",
                "#   between 0 and 1    a level such as a dimmer: use step:NAME=0.1",
                "#   another number     a setting (e.g. a baro of 29.92): use step:NAME=amount:min:max",
                "#   -                  no value reported (yet)",
                "#",
                $"# {"name".PadRight(width - 2)}  {"type",-7} value",
            };
            lines.AddRange(rows.Select(r => $"{r.Name.PadRight(width)}{r.Type,-8}{r.Value}"));
            File.WriteAllLines(path, lines);
        }
        catch (Exception ex) { where = $"(could not write {path}: {ex.Message})"; }

        // Events exist for every unit an aircraft can be fitted with, so this says nothing about what's installed;
        // the "Keys:" line (KeyRouter) reports which units are switched on.
        _session.Log($"Aircraft has {names.Length} input events, with names for GNS 530: {YesNo(names, n => Starts(n, "AS530_"))}, " +
            $"GNS 430: {YesNo(names, n => Starts(n, "AS430_"))}, G1000: {YesNo(names, n => Starts(n, "AS1000_"))}, " +
            $"GTN: {YesNo(names, n => Has(n, "GTN"))} (not necessarily installed). Full list: {where}");
    }
}
