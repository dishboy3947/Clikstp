namespace Clikstp.Core.Bridge;

/// <summary>One command for the WASM bridge: verb and arguments, as <see cref="BridgeClient.Fire"/> takes them.</summary>
public readonly record struct BridgeCommand(string Verb, string Args);

/// <summary>
/// Turns a burst of bridge actions into as few bridge commands as possible, keeping their order. Every command is one
/// write to the bridge's single 1 KB command area, which all clients share; fewer writes means fewer chances for two
/// to land in the same sim frame and one to be lost (a fast GTN spin sends one H-event per detent).
/// <list type="bullet">
/// <item>Adjacent H-events and calculator code join into one <c>calc</c>: "(>H:A) (>H:A) (>H:A)".</item>
/// <item>Adjacent steps of the same L-var and range add up into one <c>step</c> (the module clamps once).</item>
/// <item>Adjacent sets of the same L-var keep only the last.</item>
/// <item>B: events stay one command each, in order: a knob push is a Push then a Release.</item>
/// </list>
/// </summary>
public static class BridgeBatcher
{
    /// <summary>Longest arguments for one command; the area holds 1023 characters including the id and verb.</summary>
    public const int MaxArgs = 900;

    public static IReadOnlyList<BridgeCommand> Batch(IEnumerable<ActionSpec> actions, int maxArgs = MaxArgs)
    {
        var output = new List<BridgeCommand>();
        var calc = new System.Text.StringBuilder();
        ActionSpec? step = null;   // a step being added up
        double stepTotal = 0;
        ActionSpec? set = null;    // a set whose last value wins

        void FlushCalc()
        {
            if (calc.Length > 0) output.Add(new BridgeCommand("calc", calc.ToString()));
            calc.Clear();
        }
        void FlushStep()
        {
            if (step is not null)
                output.Add(new BridgeCommand("step", $"{step.Name} {N(Math.Round(stepTotal, 10))} {N(step.Min)} {N(step.Max)}"));
            step = null;
            stepTotal = 0;
        }
        void FlushSet()
        {
            if (set is not null) output.Add(new BridgeCommand("set", $"{set.Name} {N(set.Value)}"));
            set = null;
        }
        void FlushAll() { FlushCalc(); FlushStep(); FlushSet(); }

        foreach (var a in actions)
        {
            switch (a.Kind)
            {
                case ActionKind.HEvent or ActionKind.Calc:
                {
                    FlushStep(); FlushSet();
                    string code = a.Kind == ActionKind.HEvent ? $"(>H:{a.Name})" : a.Name;
                    if (calc.Length > 0 && calc.Length + 1 + code.Length > maxArgs) FlushCalc();
                    if (calc.Length > 0) calc.Append(' ');
                    calc.Append(code);
                    break;
                }
                case ActionKind.LVarStep:
                    FlushCalc(); FlushSet();
                    if (step is not null && !(Same(step.Name, a.Name) && step.Min == a.Min && step.Max == a.Max)) FlushStep();
                    step ??= a;
                    stepTotal += a.Value;
                    break;
                case ActionKind.LVarSet:
                    FlushCalc(); FlushStep();
                    if (set is not null && !Same(set.Name, a.Name)) FlushSet();
                    set = a;
                    break;
                case ActionKind.BEvent:
                    FlushAll();
                    output.Add(new BridgeCommand("bvar", a.Name));
                    break;
                default:
                    throw new ArgumentException($"{a} isn't a bridge action", nameof(actions));
            }
        }

        FlushAll();
        return output;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    private static string N(double v) => BridgeClient.N(v);
}
