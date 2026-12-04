using Clikstp.Core;

namespace Clikstp.XPlane;

/// <summary>
/// The Explorer and learn mode in X-Plane: browse X-Plane's commands (with its own descriptions) and datarefs, read
/// any dataref live, and, while learning, hear which commands ran and which cockpit datarefs moved.
/// </summary>
public sealed partial class XPlaneAdapter
{
    private static readonly TimeSpan ExploreKeep = TimeSpan.FromSeconds(20);

    // Guarded by _gate.
    private readonly Dictionary<string, DateTime> _explore = new(StringComparer.Ordinal);   // read by the Explorer, last asked
    private readonly HashSet<string> _learnSet = new(StringComparer.Ordinal);               // watched while learning
    private volatile bool _learning;

    /// <summary>While learning: a command started (true) or stopped (false), by name.</summary>
    public event Action<string, bool>? CommandActivity;

    /// <summary>
    /// While learning: a watched dataref moved: (name, or "name[i]" for an array element; the value before, when known;
    /// the new value).
    /// </summary>
    public event Action<string, double?, double>? LearnValueChanged;

    /// <summary>X-Plane's commands, with its descriptions; empty when not connected.</summary>
    public IReadOnlyList<XpItem> Commands()
    {
        if (!_connected) return Array.Empty<XpItem>();
        lock (_gate) return _commandsById.Values.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>X-Plane's datarefs (name and type); empty when not connected.</summary>
    public IReadOnlyList<XpItem> Datarefs()
    {
        if (!_connected) return Array.Empty<XpItem>();
        lock (_gate) return _datarefs.Values.OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// The latest values of these datarefs ("name" or "name[i]"). Ones not yet watched are subscribed now and read null
    /// until X-Plane's first report (a moment later); ones nobody asks for again are dropped after 20 seconds. Unknown
    /// names read null.
    /// </summary>
    public IReadOnlyList<(string Name, DrefValue? Value, bool Known)> Read(IReadOnlyList<string> names)
    {
        var result = new List<(string, DrefValue?, bool)>();
        bool subscribe = false;
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            foreach (var raw in names)
            {
                var (name, index) = XPlaneProtocol.SplitIndex(raw);
                if (!_datarefs.ContainsKey(name)) { result.Add((raw, null, false)); continue; }
                if (!_explore.ContainsKey(name) && !_watched.Contains(name) && !_learnSet.Contains(name)) subscribe = true;
                _explore[name] = now;
                var v = _values.GetValueOrDefault(name);
                if (v is not null && index >= 0) v = v.At(index) is { } x ? new DrefValue(new[] { x }, null) : null;
                result.Add((raw, v, true));
            }
        }
        if (subscribe && _connected) _ = SubscribeKnownAsync(_stop.Token);
        return result;
    }

    /// <summary>Start telling <see cref="CommandActivity"/> and <see cref="LearnValueChanged"/> what moves.</summary>
    public async Task BeginLearningAsync()
    {
        lock (_gate)
        {
            _learning = true;
            foreach (var d in _datarefs.Values) if (XPlaneLearn.Watch(d)) _learnSet.Add(d.Name);
        }
        if (!_connected) return;   // picked up when X-Plane connects
        await SubscribeKnownAsync(_stop.Token).ConfigureAwait(false);
        await SubscribeAllCommandsAsync(_stop.Token).ConfigureAwait(false);
    }

    public async Task EndLearningAsync()
    {
        List<string> drop;
        lock (_gate)
        {
            if (!_learning) return;
            _learning = false;
            drop = _learnSet.Where(n => !_watched.Contains(n) && !_explore.ContainsKey(n)).ToList();
            _learnSet.Clear();
        }
        if (!_connected) return;
        try
        {
            await SendAsync(id => XPlaneProtocol.UnsubscribeAllCommands(id), _stop.Token).ConfigureAwait(false);
            await UnsubscribeAsync(drop, _stop.Token).ConfigureAwait(false);
        }
        catch (Exception) { /* disconnected meanwhile: nothing to undo */ }
    }

    private async Task SubscribeAllCommandsAsync(CancellationToken stop)
    {
        List<long> ids;
        lock (_gate) ids = _commandsById.Keys.Where(id => id != 0).ToList();   // id 0 is a placeholder X-Plane refuses
        if (ids.Count > 0) await SendAsync(id => XPlaneProtocol.SubscribeCommands(id, ids), stop).ConfigureAwait(false);
    }

    private void OnCommandActivity(IReadOnlyDictionary<long, bool> active)
    {
        if (!_learning) return;
        var events = new List<(string, bool)>();
        lock (_gate)
            foreach (var (id, on) in active)
                if (_commandsById.TryGetValue(id, out var c)) events.Add((c.Name, on));
        foreach (var (name, on) in events) CommandActivity?.Invoke(name, on);
    }

    // Element by element: a switch in an array dataref (one per engine, per light...) is "name[i]".
    private static void LearnDiff(string name, DrefValue before, DrefValue now, List<(string, double?, double)> into)
    {
        if (before.Numbers is not { } a || now.Numbers is not { } b) return;
        if (b.Length == 1)
        {
            if (a.Length >= 1 && !a[0].Equals(b[0])) into.Add((name, a[0], b[0]));
            return;
        }
        for (int i = 0; i < b.Length && i < 64; i++)   // the first 64 elements: past that it's per-cell data, not a switch
            if (i < a.Length && !a[i].Equals(b[i])) into.Add(($"{name}[{i}]", a[i], b[i]));
    }

    private async Task PruneExploreAsync(CancellationToken stop)
    {
        List<string> drop;
        var cutoff = DateTime.UtcNow - ExploreKeep;
        lock (_gate)
        {
            drop = _explore.Where(e => e.Value < cutoff).Select(e => e.Key).ToList();
            foreach (var n in drop) _explore.Remove(n);
            drop.RemoveAll(n => _watched.Contains(n) || _learnSet.Contains(n));
        }
        await UnsubscribeAsync(drop, stop).ConfigureAwait(false);
    }

    private async Task UnsubscribeAsync(List<string> names, CancellationToken stop)
    {
        var ids = new List<long>();
        lock (_gate)
            foreach (var n in names)
                if (_datarefs.TryGetValue(n, out var d) && _subscribed.Remove(d.Id))
                {
                    _names.Remove(d.Id);
                    _values.Remove(n);
                    ids.Add(d.Id);
                }
        if (ids.Count > 0) await SendAsync(id => XPlaneProtocol.UnsubscribeDatarefs(id, ids), stop).ConfigureAwait(false);
    }
}
