namespace Clikstp.Core;

/// <summary>What <see cref="LevelStepper"/> wants done: write a value, and/or go and find out the current level.</summary>
public readonly record struct StepOutcome(double? Write, bool NeedsLevel);

/// <summary>
/// The arithmetic behind "step:" actions (dimmers and other 0..1 level inputs). Remembers each level, applies
/// +/- steps with clamping, holds steps that arrive before the first reading and applies them together, and
/// ignores the sim echoing our own writes back (a late echo would knock a fast run of clicks back to an old value).
/// No sim code in here, so it is fully testable. Not thread-safe: use it from one thread.
/// </summary>
public sealed class LevelStepper
{
    public static readonly TimeSpan EchoWindow = TimeSpan.FromMilliseconds(400);

    private sealed class Pending
    {
        public double Delta;
        public ActionSpec Spec = null!;
    }

    private readonly Dictionary<ulong, double> _levels = new();
    private readonly Dictionary<ulong, DateTime> _writtenAt = new();
    private readonly Dictionary<ulong, Pending> _pending = new();
    private readonly HashSet<ulong> _requested = new();

    /// <summary>True once a level is known for this input (reported by the sim or written by us).</summary>
    public bool HasLevel(ulong key) => _levels.ContainsKey(key);

    /// <summary>Apply one click. <see cref="StepOutcome.NeedsLevel"/> is true once per input, when its level is unknown.</summary>
    public StepOutcome Step(ulong key, ActionSpec action, DateTime now)
    {
        if (_levels.TryGetValue(key, out var level))
            return new StepOutcome(Commit(key, action, level + action.Value, now), false);

        if (!_pending.TryGetValue(key, out var p)) _pending[key] = p = new Pending();
        p.Delta += action.Value;
        p.Spec = action;

        return new StepOutcome(null, _requested.Add(key));
    }

    /// <summary>The sim reported a level. Returns a value to write if clicks were waiting for it.</summary>
    public double? OnReported(ulong key, double level, DateTime now)
    {
        if (_writtenAt.TryGetValue(key, out var at) && now - at < EchoWindow)
            return null;   // our own write coming back

        _levels[key] = level;

        if (_pending.Remove(key, out var p))
            return Commit(key, p.Spec, level + p.Delta, now);

        return null;
    }

    /// <summary>Forget everything (aircraft changed or the sim reconnected).</summary>
    public void Reset()
    {
        _levels.Clear();
        _writtenAt.Clear();
        _pending.Clear();
        _requested.Clear();
    }

    private double Commit(ulong key, ActionSpec action, double target, DateTime now)
    {
        double value = Math.Round(Math.Clamp(target, action.Min, action.Max), 4);
        _levels[key] = value;
        _writtenAt[key] = now;
        return value;
    }
}
