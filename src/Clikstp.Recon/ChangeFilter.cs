namespace Clikstp.Recon;

/// <summary>
/// Decides which changes are worth printing while you click around. Lots of variables move on their own
/// (timers, animations, sensors), so: anything that moves during the hands-off period is muted, and anything
/// that later changes too often on its own gets muted then.
/// </summary>
public sealed class ChangeFilter
{
    private readonly Dictionary<string, Queue<DateTime>> _recent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _muted = new(StringComparer.OrdinalIgnoreCase);
    private DateTime? _calibrateUntil;

    /// <summary>Changes allowed inside <see cref="BurstWindow"/> before a name counts as noise.</summary>
    public int BurstLimit { get; init; } = 8;
    public TimeSpan BurstWindow { get; init; } = TimeSpan.FromSeconds(3);

    public bool Calibrating(DateTime now) => _calibrateUntil is { } t && now < t;
    public IReadOnlyCollection<string> Muted => _muted;

    public void StartCalibration(DateTime now, TimeSpan length)
    {
        _calibrateUntil = now + length;
        _recent.Clear();
    }

    public bool Unmute(string name) => _muted.Remove(name);

    public enum Verdict { Show, Ignore, JustMuted }

    public Verdict Judge(string name, DateTime now)
    {
        if (_muted.Contains(name)) return Verdict.Ignore;

        if (Calibrating(now))
        {
            _muted.Add(name);
            return Verdict.Ignore;
        }

        if (!_recent.TryGetValue(name, out var times)) _recent[name] = times = new Queue<DateTime>();
        times.Enqueue(now);
        while (times.Count > 0 && now - times.Peek() > BurstWindow) times.Dequeue();

        // Turning a knob fast is a legitimate burst, so the limit is generous. A timer trips it within seconds.
        if (times.Count > BurstLimit)
        {
            _muted.Add(name);
            _recent.Remove(name);
            return Verdict.JustMuted;
        }
        return Verdict.Show;
    }
}
