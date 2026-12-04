using System.Globalization;

namespace Clikstp.Core.Learn;

/// <summary>Where a learned change came from.</summary>
public enum LearnSource
{
    /// <summary>An input event (B: variable) the aircraft exposes; works without the bridge.</summary>
    Input,
    /// <summary>An L-var (needs the WASM bridge).</summary>
    LVar,
    /// <summary>X-Plane: a command that ran (its values are 1 while it runs, 0 after).</summary>
    Command,
    /// <summary>X-Plane: a dataref ("name[i]" for one element of an array).</summary>
    Dataref,
}

/// <summary>An action learn mode offers for one encoder slot ("cw", "ccw", "press" or "release").</summary>
/// <param name="Why">One line on what it does, for the person choosing.</param>
public sealed record LearnSuggestion(string Slot, string Action, string Why);

/// <summary>
/// One variable that changed while learning: its values in order (the first is where it started), and what it could
/// be used for.
/// </summary>
public sealed record LearnCandidate(
    LearnSource Source,
    string Name,
    IReadOnlyList<double> Values,
    int Changes,
    DateTimeOffset Last,
    IReadOnlyList<LearnSuggestion> Suggestions);

/// <summary>
/// Learn mode's memory: you click, turn or flip something in the cockpit, and it records which variables moved and
/// how, then suggests actions that would do the same from the pad. Anything that moves during the first moments
/// (the settle period, hands off) is treated as noise and ignored for the rest of the session, as is anything you mute.
/// Thread-safe.
/// </summary>
public sealed class LearnSession
{
    /// <summary>Values kept per variable (the first, and the latest ones).</summary>
    public const int KeepValues = 40;

    private readonly object _gate = new();
    private readonly DateTimeOffset _settleUntil;
    private readonly Dictionary<string, double> _baseline = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _muted = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Entry
    {
        public LearnSource Source;
        public string Name = "";
        public readonly List<double> Values = new();
        public int Changes;
        public DateTimeOffset Last;
    }

    public LearnSession(DateTimeOffset started, TimeSpan settle)
    {
        Started = started;
        _settleUntil = started + settle;
    }

    public DateTimeOffset Started { get; }

    public bool Settling(DateTimeOffset now) => now < _settleUntil;

    /// <summary>How many variables have been muted as noise (or by you).</summary>
    public int MutedCount { get { lock (_gate) return _muted.Count; } }

    /// <summary>Values known before learning began, so the first change has a "from".</summary>
    public void Baseline(LearnSource source, string name, double value)
    {
        lock (_gate) _baseline[Key(source, name)] = value;
    }

    /// <summary>
    /// A variable now reads <paramref name="value"/> (<paramref name="was"/>, when the source knows it). Returns the
    /// updated candidate, or null when it's ignored: muted, settling, or not actually a change.
    /// </summary>
    public LearnCandidate? Observe(LearnSource source, string name, double? was, double value, DateTimeOffset now)
    {
        if (!double.IsFinite(value)) return null;
        string key = Key(source, name);
        lock (_gate)
        {
            if (_muted.Contains(key)) return null;
            if (Settling(now))
            {
                _muted.Add(key);       // it moves on its own
                _entries.Remove(key);
                return null;
            }

            if (!_entries.TryGetValue(key, out var e))
            {
                double? from = was ?? (_baseline.TryGetValue(key, out var b) ? b : null);
                if (from is { } f && f.Equals(value)) return null;
                e = new Entry { Source = source, Name = name };
                if (from is { } start) e.Values.Add(start);
                _entries[key] = e;
            }
            else if (e.Values.Count > 0 && e.Values[^1].Equals(value)) return null;

            e.Values.Add(value);
            if (e.Values.Count > KeepValues) e.Values.RemoveAt(1);   // keep the first: where it started
            e.Changes++;
            e.Last = now;
            _baseline[key] = value;
            return Snapshot(e);
        }
    }

    /// <summary>Ignore this variable from now on (it isn't what you touched).</summary>
    public void Mute(LearnSource source, string name)
    {
        lock (_gate)
        {
            string key = Key(source, name);
            _muted.Add(key);
            _entries.Remove(key);
        }
    }

    /// <summary>Everything that changed, most recent first.</summary>
    public IReadOnlyList<LearnCandidate> Candidates
    {
        get { lock (_gate) return _entries.Values.OrderByDescending(e => e.Last).Select(Snapshot).ToList(); }
    }

    private static string Key(LearnSource source, string name) => source switch
    {
        LearnSource.LVar => "L:",
        LearnSource.Command => "C:",
        LearnSource.Dataref => "D:",
        _ => "B:",
    } + name;

    /// <summary>X-Plane: tells the suggestions which commands exist (to pair "_up" with "_down"). Null = assume they all do.</summary>
    public Func<string, bool>? CommandExists { get; init; }

    private LearnCandidate Snapshot(Entry e) =>
        new(e.Source, e.Name, e.Values.ToList(), e.Changes, e.Last, LearnSuggestions.For(e.Source, e.Name, e.Values, CommandExists));
}

/// <summary>
/// Turns how a variable moved into actions for the pad:
/// <list type="bullet">
/// <item>Two states (0 and 1, a switch): set each state from the knob, and toggle on press (L-vars) or a momentary
/// press/release (input events).</item>
/// <item>Several values (a knob, a dimmer, a selector): step by the typical change, within the range it covers
/// (0..1 and 0..100 are recognised; otherwise what was seen).</item>
/// <item>Always: press sets the last value seen.</item>
/// </list>
/// </summary>
public static class LearnSuggestions
{
    public static IReadOnlyList<LearnSuggestion> For(LearnSource source, string name, IReadOnlyList<double> values,
        Func<string, bool>? commandExists = null)
    {
        var list = new List<LearnSuggestion>();
        if (source == LearnSource.Command) return ForCommand(name, commandExists ?? (_ => true));
        if (values.Count == 0) return list;
        if (source == LearnSource.Dataref) return ForDataref(name, values);
        bool lvar = source == LearnSource.LVar;
        string set = lvar ? "lvar" : "input";
        double last = values[^1];
        var distinct = values.Distinct().ToList();

        if (distinct.Count <= 2 && distinct.All(v => v is 0 or 1))
        {
            list.Add(new("cw", $"{set}:{name}=1", "Turn right: on"));
            list.Add(new("ccw", $"{set}:{name}=0", "Turn left: off"));
            if (lvar) list.Add(new("press", $"calc:(L:{name}) ! (>L:{name})", "Press: toggle on/off"));
            else
            {
                list.Add(new("press", $"input:{name}=1", "Press: on (a momentary button)"));
                list.Add(new("release", $"input:{name}=0", "Release: off"));
            }
            return list;
        }

        if (Step(values) is { } step)
        {
            var (lo, hi) = Range(values);
            string prefix = lvar ? "lvar-step" : "step";
            list.Add(new("cw", $"{prefix}:{name}={N(step)}:{N(lo)}:{N(hi)}", $"Turn right: up by {N(step)}, at most {N(hi)}"));
            list.Add(new("ccw", $"{prefix}:{name}={N(-step)}:{N(lo)}:{N(hi)}", $"Turn left: down by {N(step)}, at least {N(lo)}"));
        }
        list.Add(new("press", $"{set}:{name}={N(last)}", $"Press: set it to {N(last)}"));
        return list;
    }

    // X-Plane command: it's what the cockpit ran, so run it. A direction in its name ("_up") finds the other way of
    // the knob ("_down"), when X-Plane has it.
    private static IReadOnlyList<LearnSuggestion> ForCommand(string name, Func<string, bool> exists)
    {
        var list = new List<LearnSuggestion>();
        string? other = Opposites(name).FirstOrDefault(exists);
        if (other is not null)
        {
            bool up = IsIncrease(name);
            string cw = up ? name : other, ccw = up ? other : name;
            list.Add(new("cw", $"cmd:{cw}", "Turn right: " + Last(cw)));
            list.Add(new("ccw", $"cmd:{ccw}", "Turn left: " + Last(ccw)));
        }
        else
        {
            list.Add(new("cw", $"cmd:{name}", "Turn right: run it once per click"));
            list.Add(new("ccw", $"cmd:{name}", "Turn left: run it once per click"));
        }
        list.Add(new("press", $"cmd:{name}", "Press: run it once"));
        list.Add(new("press", $"cmd-begin:{name}", "Press: hold it down (for buttons that act while held)"));
        list.Add(new("release", $"cmd-end:{name}", "Release: let it go"));
        return list;
    }

    // X-Plane dataref: like an L-var, with X-Plane's own toggle and step.
    private static IReadOnlyList<LearnSuggestion> ForDataref(string name, IReadOnlyList<double> values)
    {
        var list = new List<LearnSuggestion>();
        double last = values[^1];
        var distinct = values.Distinct().ToList();
        if (distinct.Count <= 2 && distinct.All(v => v is 0 or 1))
        {
            list.Add(new("cw", $"dref:{name}=1", "Turn right: on"));
            list.Add(new("ccw", $"dref:{name}=0", "Turn left: off"));
            list.Add(new("press", $"dref-toggle:{name}", "Press: toggle on/off"));
            return list;
        }
        if (Step(values) is { } step)
        {
            var (lo, hi) = Range(values);
            list.Add(new("cw", $"dref-step:{name}={N(step)}:{N(lo)}:{N(hi)}", $"Turn right: up by {N(step)}, at most {N(hi)}"));
            list.Add(new("ccw", $"dref-step:{name}={N(-step)}:{N(lo)}:{N(hi)}", $"Turn left: down by {N(step)}, at least {N(lo)}"));
        }
        list.Add(new("press", $"dref:{name}={N(last)}", $"Press: set it to {N(last)}"));
        return list;
    }

    private static string Last(string command) => command[(command.LastIndexOf('/') + 1)..].Replace('_', ' ');

    // --- Command directions (X-Plane names say which way: "_up"/"_down", "_inc"/"_dec"...) ---

    private static readonly (string Up, string Down)[] Pairs =
    {
        ("up", "down"), ("up", "dn"), ("inc", "dec"), ("increase", "decrease"), ("right", "left"), ("cw", "ccw"),
        ("fwd", "back"), ("forward", "backward"), ("next", "prev"), ("plus", "minus"), ("open", "close"),
    };

    /// <summary>The other way of a command ("..._up" → "..._down", or "..._dn"), most likely first.</summary>
    public static IEnumerable<string> Opposites(string command)
    {
        foreach (var (up, down) in Pairs)
        {
            if (ReplaceWord(command, up, down) is { } x) yield return x;
            if (ReplaceWord(command, down, up) is { } y) yield return y;
        }
    }

    /// <summary>True when the command's name says it's the "more" way (up, inc, right, cw...).</summary>
    public static bool IsIncrease(string command) => Pairs.Any(p => ReplaceWord(command, p.Up, p.Down) is not null);

    // Swap the last whole word (between "_" or "/" and "_", "/", a digit or the end) equal to "from"; null if none.
    private static string? ReplaceWord(string name, string from, string to)
    {
        int i = name.Length;
        while (i > 0 && (i = name.LastIndexOf(from, i - 1, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            bool startOk = i == 0 || name[i - 1] is '_' or '/';
            int end = i + from.Length;
            bool endOk = end == name.Length || name[end] is '_' or '/' || char.IsDigit(name[end]);
            if (startOk && endOk) return name[..i] + to + name[end..];
        }
        return null;
    }

    /// <summary>The typical size of one change (the median), rounded to a tidy figure; null when nothing moved.</summary>
    public static double? Step(IReadOnlyList<double> values)
    {
        var diffs = new List<double>();
        for (int i = 1; i < values.Count; i++)
        {
            double d = Math.Abs(values[i] - values[i - 1]);
            if (d > 1e-9) diffs.Add(d);
        }
        if (diffs.Count == 0) return null;
        diffs.Sort();
        double median = diffs[diffs.Count / 2];
        return Tidy(median);
    }

    /// <summary>The range to clamp a step to: 0..1 or 0..100 when the values fit, else what was seen.</summary>
    public static (double Lo, double Hi) Range(IReadOnlyList<double> values)
    {
        double lo = values.Min(), hi = values.Max();
        if (lo >= 0 && hi <= 1) return (0, 1);
        if (lo >= 0 && hi <= 100 && hi > 1) return (0, 100);
        if (lo >= hi) return (lo - 1, hi + 1);
        return (lo, hi);
    }

    // Round to 3 significant figures, so 0.0499999 reads 0.05.
    private static double Tidy(double v)
    {
        if (v == 0) return 0;
        double scale = Math.Pow(10, 2 - Math.Floor(Math.Log10(Math.Abs(v))));
        return Math.Round(v * scale) / scale;
    }

    private static string N(double v) => Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture);
}
