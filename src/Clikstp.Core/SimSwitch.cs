namespace Clikstp.Core;

/// <summary>
/// Several sims behind one interface: the controller talks to whichever is connected.  
/// Since it's unlikely someone would ever run MSFS AND X-Plane at the same time, the
/// first one connected is the winner of the session.  However, if someone does fire up
/// one sim and then switch over to the other, the interface should gracefully hand off the
/// connection.
/// </summary>
public sealed class SimSwitch : ISimAdapter
{
    private readonly IReadOnlyList<ISimAdapter> _sims;
    private ISimAdapter _active;

    public SimSwitch(params ISimAdapter[] sims)
    {
        if (sims.Length == 0) throw new ArgumentException("At least one sim is needed.", nameof(sims));
        _sims = sims;
        _active = sims[0];

        foreach (var sim in sims)
        {
            var s = sim;
            s.ConnectionChanged += () =>
            {
                _active = Pick();
                ConnectionChanged?.Invoke();
            };
            s.InputEventsChanged += () => { if (s == _active) InputEventsChanged?.Invoke(); };
            s.ReadoutChanged += (k, v) => { if (s == _active) ReadoutChanged?.Invoke(k, v); };
            s.LVarChanged += (n, v) => { if (s == _active) LVarChanged?.Invoke(n, v); };
        }
    }

    /// <summary>Singleton: The sim the controller is talking to: the connected one, or the first when none is.</summary>
    public ISimAdapter Active => _active;

    // Sticky: the active sim stays active while it's connected, even if another one connects too.
    private ISimAdapter Pick() =>
        _active.IsConnected ? _active : _sims.FirstOrDefault(s => s.IsConnected) ?? _sims[0];

    /// <summary>A sim that's connected but ignored, because another one had the pad first; null normally.</summary>
    public ISimAdapter? Ignored => _sims.FirstOrDefault(s => s != _active && s.IsConnected);

    public bool IsConnected => _active.IsConnected;
    public SimFamily Family => _active.Family;
    public string? AircraftPath => _active.AircraftPath;
    public bool HasInputEvent(string name) => _active.HasInputEvent(name);
    public bool HasInputEventMatching(string pattern) => _active.HasInputEventMatching(pattern);

    /// <summary>Sent to the active sim, if it can run it; otherwise dropped (a stale tool after a sim switch).</summary>
    public void Execute(ActionSpec action)
    {
        var sim = _active;
        if (action.Family == SimFamily.Any || action.Family == sim.Family) sim.Execute(action);
    }

    public void WatchLVar(string name) => _active.WatchLVar(name);
    public double? LVarValue(string name) => _active.LVarValue(name);

    public event Action? ConnectionChanged;
    public event Action? InputEventsChanged;
    public event Action<string, string>? ReadoutChanged;
    public event Action<string, double>? LVarChanged;
}
