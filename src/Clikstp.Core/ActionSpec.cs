using System.Globalization;

namespace Clikstp.Core;

public enum ActionKind
{
    /// <summary>A SimConnect client event (K: event), optionally with a data value.</summary>
    ClientEvent,
    /// <summary>A write to an MSFS input event (B: variable) by name.</summary>
    InputEvent,
    /// <summary>
    /// Nudge a level-style input event (a dimmer, 0..1) up or down: read where it is, add the step, clamp, write.
    /// </summary>
    InputStep,
    /// <summary>Switch the current tool to its next page (handled by the controller, not the sim).</summary>
    PageNext,
    /// <summary>Set an L-var (needs the WASM bridge).</summary>
    LVarSet,
    /// <summary>Nudge an L-var within a range; the bridge reads, adds and clamps in one frame.</summary>
    LVarStep,
    /// <summary>Fire an H-event (needs the WASM bridge).</summary>
    HEvent,
    /// <summary>Call a B: event, including bindings input events don't expose (needs the WASM bridge).</summary>
    BEvent,
    /// <summary>Run calculator code (RPN) in the sim (needs the WASM bridge). Name holds the code.</summary>
    Calc,

    // --- X-Plane ---

    /// <summary>X-Plane: run a command once (press and release).</summary>
    Command,
    /// <summary>X-Plane: hold a command down (until <see cref="CommandEnd"/>), for buttons that act while held.</summary>
    CommandBegin,
    /// <summary>X-Plane: let go of a held command.</summary>
    CommandEnd,
    /// <summary>X-Plane: write a dataref (an array element when <see cref="ActionSpec.Index"/> is set).</summary>
    DrefSet,
    /// <summary>X-Plane: nudge a dataref within a range (read, add, clamp, write).</summary>
    DrefStep,
    /// <summary>X-Plane: flip a dataref between 0 and 1 (anything not 0 counts as on).</summary>
    DrefToggle,
}

/// <summary>Which simulator an action is for.</summary>
public enum SimFamily
{
    /// <summary>Works anywhere (page:next).</summary>
    Any,
    Msfs,
    XPlane,
}

/// <summary>
/// What a control does. In tools.json these are strings:
///   event:NAME           fire a client event            event:XPNDR_IDENT_TOGGLE
///   event:NAME@123       ...with a data value           event:SOME_EVENT@1
///   input:NAME=value     write an input event           input:AS530_GPS_INNER=1
///   step:NAME=0.05       nudge a 0..1 level by +5%         step:LIGHTING_CABIN_LIGHT_INTENSITY=-0.05
///   step:NAME=5:0:100    ...with its own range (min:max)    step:SOME_LEVEL=5:0:100
///   page:next            next page of the current tool
///   event:NAME*10        ...any event:, hvar: or cmd: action sent several times (2..100) per click: a coarse step
///                        from a fine one, like ten HEADING_BUG_INCs for 10 degrees
/// X-Plane 12 (names are X-Plane's own, "sim/..." or an add-on's; [n] picks an array element):
///   cmd:NAME             run a command once            cmd:sim/radios/com1_standy_flip
///   cmd-begin:NAME       hold it down (pair with cmd-end: on release)
///   cmd-end:NAME         let it go
///   dref:NAME=value      write a dataref                dref:sim/cockpit2/switches/panel_brightness_ratio[0]=0.5
///   dref-step:NAME=0.05  nudge a dataref (0..1, or amount:min:max)
///   dref-toggle:NAME     flip a dataref between 0 and 1
/// These need the ClikstpBridge WASM module:
///   lvar:NAME=value      set an L-var                      lvar:A2A_G5_1_BRIGHTNESS=0.5
///   lvar-step:NAME=0.05  nudge an L-var (0..1, or amount:min:max)
///   hvar:NAME            fire an H-event                   hvar:AS530_CLR_Push
///   bvar:NAME            call a B: event                   bvar:AS5_a2amod_1_Knob_Button_Push
///   calc:CODE            run calculator code               calc:1 (>L:SOME_SWITCH)
/// </summary>
/// <param name="Index">The array element a dataref action writes, or -1 for a plain dataref.</param>
/// <param name="Repeat">How many times the action is sent per click ("*10"): 1 unless it's a coarse step.</param>
public sealed record ActionSpec(ActionKind Kind, string Name = "", double Value = 0, uint Data = 0, double Min = 0, double Max = 1, int Index = -1, int Repeat = 1)
{
    public static ActionSpec PageNextAction { get; } = new(ActionKind.PageNext);

    /// <summary>The most "*N" can ask for.</summary>
    public const int MaxRepeat = 100;

    public static ActionSpec Parse(string text)
    {
        text ??= "";
        var s = text.Trim();

        if (s.Equals("page:next", StringComparison.OrdinalIgnoreCase))
            return PageNextAction;

        // "*N" at the end repeats an event:, hvar: or cmd: action. (Not calc:, where * is multiplication.)
        if (StartsWithAny(s, "event:", "hvar:", "cmd:") && SplitRepeat(s, text) is (var bare, var times) && bare != s)
            return times > 1 ? Parse(bare) with { Repeat = times } : Parse(bare);

        if (s.StartsWith("event:", StringComparison.OrdinalIgnoreCase))
        {
            var body = s[6..].Trim();
            uint data = 0;

            int at = body.IndexOf('@');
            if (at >= 0)
            {
                if (!uint.TryParse(body[(at + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out data))
                    throw new FormatException($"Bad event data in \"{text}\" (expected a non-negative whole number after @)");
                body = body[..at].Trim();
            }

            if (body.Length == 0) throw new FormatException($"Missing event name in \"{text}\"");
            return new ActionSpec(ActionKind.ClientEvent, body, 0, data);
        }

        if (s.StartsWith("input:", StringComparison.OrdinalIgnoreCase))
        {
            var body = s[6..];
            int eq = body.LastIndexOf('=');
            if (eq <= 0 ||
                !double.TryParse(body[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new FormatException($"Bad input action \"{text}\" (expected input:NAME=value)");

            return new ActionSpec(ActionKind.InputEvent, body[..eq].Trim(), value);
        }

        if (s.StartsWith("step:", StringComparison.OrdinalIgnoreCase))
            return ParseStep(text, s[5..], ActionKind.InputStep, "step");

        // lvar-step: before lvar:, since one prefix starts the other.
        if (s.StartsWith("lvar-step:", StringComparison.OrdinalIgnoreCase))
            return ParseStep(text, s[10..], ActionKind.LVarStep, "lvar-step");

        if (s.StartsWith("lvar:", StringComparison.OrdinalIgnoreCase))
        {
            var body = s[5..];
            int eq = body.LastIndexOf('=');
            if (eq <= 0 ||
                !double.TryParse(body[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new FormatException($"Bad lvar action \"{text}\" (expected lvar:NAME=value)");
            return new ActionSpec(ActionKind.LVarSet, BareName(body[..eq], 'L', text), value);
        }

        if (s.StartsWith("hvar:", StringComparison.OrdinalIgnoreCase))
            return new ActionSpec(ActionKind.HEvent, BareName(s[5..], 'H', text));

        if (s.StartsWith("bvar:", StringComparison.OrdinalIgnoreCase))
            return new ActionSpec(ActionKind.BEvent, BareName(s[5..], 'B', text));

        // X-Plane.
        if (s.StartsWith("cmd-begin:", StringComparison.OrdinalIgnoreCase))
            return new ActionSpec(ActionKind.CommandBegin, XpName(s[10..], text));
        if (s.StartsWith("cmd-end:", StringComparison.OrdinalIgnoreCase))
            return new ActionSpec(ActionKind.CommandEnd, XpName(s[8..], text));
        if (s.StartsWith("cmd:", StringComparison.OrdinalIgnoreCase))
            return new ActionSpec(ActionKind.Command, XpName(s[4..], text));
        if (s.StartsWith("dref-toggle:", StringComparison.OrdinalIgnoreCase))
        {
            var (name, index) = XpDataref(s[12..], text);
            return new ActionSpec(ActionKind.DrefToggle, name, Index: index);
        }
        if (s.StartsWith("dref-step:", StringComparison.OrdinalIgnoreCase))
        {
            var step = ParseStep(text, s[10..], ActionKind.DrefStep, "dref-step");
            var (name, index) = XpDataref(step.Name, text);
            return step with { Name = name, Index = index };
        }
        if (s.StartsWith("dref:", StringComparison.OrdinalIgnoreCase))
        {
            var body = s[5..];
            int eq = body.LastIndexOf('=');
            if (eq <= 0 ||
                !double.TryParse(body[(eq + 1)..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                throw new FormatException($"Bad dref action \"{text}\" (expected dref:NAME=value)");
            var (name, index) = XpDataref(body[..eq], text);
            return new ActionSpec(ActionKind.DrefSet, name, value, Index: index);
        }

        if (s.StartsWith("calc:", StringComparison.OrdinalIgnoreCase))
        {
            var code = s[5..].Trim();
            if (code.Length == 0) throw new FormatException($"Missing calculator code in \"{text}\"");
            return new ActionSpec(ActionKind.Calc, code);
        }

        throw new FormatException($"Unknown action \"{text}\" (expected event:, input:, step:, lvar:, lvar-step:, hvar:, bvar:, calc:, cmd:, cmd-begin:, cmd-end:, dref:, dref-step:, dref-toggle: or page:next)");
    }

    private static bool StartsWithAny(string s, params string[] prefixes) =>
        prefixes.Any(p => s.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    // "event:X*10" -> ("event:X", 10); without a "*N" the count is 1.
    private static (string Bare, int Times) SplitRepeat(string s, string text)
    {
        int star = s.LastIndexOf('*');
        if (star < 0) return (s, 1);
        if (!int.TryParse(s[(star + 1)..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int times) || times < 1 || times > MaxRepeat)
            throw new FormatException($"Bad repeat in \"{text}\" (expected *2 to *{MaxRepeat} at the end)");
        return (s[..star].TrimEnd(), times);
    }

    // A variable name without spaces; an "L:" / "H:" prefix is accepted and dropped.
    private static string BareName(string raw, char letter, string text)
    {
        var name = raw.Trim();
        if (name.Length > 2 && char.ToUpperInvariant(name[0]) == letter && name[1] == ':') name = name[2..].Trim();
        if (name.Length == 0 || name.Any(char.IsWhiteSpace))
            throw new FormatException($"Bad variable name in \"{text}\"");
        return name;
    }

    // An X-Plane command or dataref name: "sim/radios/com1_standy_flip". No spaces.
    private static string XpName(string raw, string text)
    {
        var name = raw.Trim();
        if (name.Length == 0 || name.Any(char.IsWhiteSpace))
            throw new FormatException($"Bad X-Plane name in \"{text}\"");
        return name;
    }

    // A dataref with an optional array element: "sim/.../panel_brightness_ratio[2]".
    private static (string Name, int Index) XpDataref(string raw, string text)
    {
        var name = XpName(raw, text);
        if (!name.EndsWith(']')) return (name, -1);
        int open = name.LastIndexOf('[');
        if (open <= 0 || !int.TryParse(name[(open + 1)..^1], NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            throw new FormatException($"Bad array element in \"{text}\" (expected NAME[0], NAME[1]...)");
        return (name[..open], index);
    }

    private static ActionSpec ParseStep(string text, string body, ActionKind kind, string prefix)
    {
        string usage = $"expected {prefix}:NAME=amount or {prefix}:NAME=amount:min:max";
        int eq = body.IndexOf('=');
        if (eq <= 0) throw new FormatException($"Bad {prefix} action \"{text}\" ({usage})");

        var parts = body[(eq + 1)..].Split(':');
        double Num(string t) => double.TryParse(t.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v
            : throw new FormatException($"Bad number \"{t}\" in \"{text}\"");

        if (parts.Length is not (1 or 3)) throw new FormatException($"Bad {prefix} action \"{text}\" ({usage})");

        double amount = Num(parts[0]);
        double min = parts.Length == 3 ? Num(parts[1]) : 0;
        double max = parts.Length == 3 ? Num(parts[2]) : 1;
        if (amount == 0) throw new FormatException($"A step of 0 does nothing in \"{text}\"");
        if (min >= max) throw new FormatException($"The range must have min below max in \"{text}\"");

        string name = kind == ActionKind.LVarStep ? BareName(body[..eq], 'L', text) : body[..eq].Trim();
        return new ActionSpec(kind, name, amount, 0, min, max);
    }

    /// <summary>True for actions that only work with the ClikstpBridge WASM module installed.</summary>
    /// <summary>Which simulator can run this action.</summary>
    public SimFamily Family => Kind switch
    {
        ActionKind.PageNext => SimFamily.Any,
        ActionKind.Command or ActionKind.CommandBegin or ActionKind.CommandEnd
            or ActionKind.DrefSet or ActionKind.DrefStep or ActionKind.DrefToggle => SimFamily.XPlane,
        _ => SimFamily.Msfs,
    };

    public bool NeedsBridge => Kind is ActionKind.LVarSet or ActionKind.LVarStep or ActionKind.HEvent or ActionKind.BEvent or ActionKind.Calc;

    private string Element => Index >= 0 ? $"{Name}[{Index}]" : Name;

    public override string ToString() => Repeat > 1 ? $"{Once()}*{Repeat}" : Once();

    private string Once() => Kind switch
    {
        ActionKind.ClientEvent => Data == 0 ? $"event:{Name}" : $"event:{Name}@{Data}",
        ActionKind.InputEvent => $"input:{Name}={Value.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.InputStep => $"step:{Name}={Value.ToString(CultureInfo.InvariantCulture)}:{Min.ToString(CultureInfo.InvariantCulture)}:{Max.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.LVarSet => $"lvar:{Name}={Value.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.LVarStep => $"lvar-step:{Name}={Value.ToString(CultureInfo.InvariantCulture)}:{Min.ToString(CultureInfo.InvariantCulture)}:{Max.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.HEvent => $"hvar:{Name}",
        ActionKind.BEvent => $"bvar:{Name}",
        ActionKind.Calc => $"calc:{Name}",
        ActionKind.Command => $"cmd:{Name}",
        ActionKind.CommandBegin => $"cmd-begin:{Name}",
        ActionKind.CommandEnd => $"cmd-end:{Name}",
        ActionKind.DrefSet => $"dref:{Element}={Value.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.DrefStep => $"dref-step:{Element}={Value.ToString(CultureInfo.InvariantCulture)}:{Min.ToString(CultureInfo.InvariantCulture)}:{Max.ToString(CultureInfo.InvariantCulture)}",
        ActionKind.DrefToggle => $"dref-toggle:{Element}",
        _ => "page:next",
    };
}
