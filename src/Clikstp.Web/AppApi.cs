using Clikstp.Config;
using Clikstp.Core;
using Clikstp.Core.Learn;

namespace Clikstp.Web;

/// <summary>
/// What the web API needs from the app. Sim-neutral: nothing here is MSFS-specific, so an X-Plane adapter fills in the
/// same shapes. The app implements it over the controller, the sim and the pad; the tests implement it with a fake.
/// </summary>
public interface IAppApi
{
    /// <summary>The config files: read, check and save (saving applies the change live).</summary>
    ConfigStore Config { get; }

    /// <summary>A snapshot of everything the status page shows. Cheap; called on every status request and change.</summary>
    AppStatus GetStatus();

    /// <summary>The latest log lines, oldest first.</summary>
    IReadOnlyList<LogLine> RecentLog();

    /// <summary>
    /// Raised (on any thread) when something changed. <see cref="AppEvent.Status"/> carries no data and means "the
    /// status is worth fetching again"; the API coalesces bursts of them.
    /// </summary>
    event Action<AppEvent>? Changed;

    /// <summary>Select an offered tool by id, as if the big encoder had landed on it. False when it isn't offered.</summary>
    bool SelectTool(string id);

    /// <summary>A virtual encoder event, handled exactly like the pad's.</summary>
    void Input(PadControl control, InputKind kind, int count);

    /// <summary>A virtual key (1..16) press or release, handled exactly like the pad's.</summary>
    void Key(int key, bool pressed);

    /// <summary>Puts the pad (or, without one, the app) in a layer: "normal" or "fd".</summary>
    void SetLayer(PadLayer layer);

    /// <summary>
    /// Stop (let go of the pad and the sim; the app, its config and this API keep running) or start again.
    /// False when it was already in that state.
    /// </summary>
    bool SetRunning(bool running);

    // --- For the tool editor ---

    /// <summary>The readouts a tool can show ("com1", "altimeter2"...).</summary>
    IReadOnlyList<string> ReadoutNames { get; }

    /// <summary>
    /// Runs one action in the sim right now, to try it. <paramref name="unit"/>: the unit tool it belongs to, whose
    /// placeholders ({unit}, {h}...) are filled from the aircraft's spelling. Null when it was sent, else why not.
    /// </summary>
    string? TryAction(string action, string? unit);

    /// <summary>Learn mode as it stands (inactive until started).</summary>
    LearnStatus GetLearn();

    /// <summary>Starts (or restarts) learn mode: hands off while it settles, then click things in the cockpit.</summary>
    LearnStatus StartLearning();

    void StopLearning();

    /// <summary>Ignore a learned variable for the rest of the session.</summary>
    void MuteLearned(LearnSource source, string name);

    // --- For the Explorer ---

    /// <summary>The loaded aircraft's input events with their latest values; empty when the sim isn't connected.</summary>
    IReadOnlyList<SimInput> Inputs();

    /// <summary>The loaded aircraft's L-vars and values, or null when they can't be read (no bridge); <paramref name="why"/> says.</summary>
    Task<(IReadOnlyList<SimLVar>? LVars, string? Why)> LVarsAsync();

    /// <summary>
    /// Reads sim values by expression, e.g. "A:INDICATED ALTITUDE, feet", "L:NAME" or calculator code in parentheses.
    /// One result per expression, in order, each with its value or why it couldn't be read.
    /// </summary>
    Task<IReadOnlyList<ReadResult>> ReadAsync(IReadOnlyList<string> expressions);

    // --- For the Explorer in X-Plane (empty while X-Plane isn't the connected sim) ---

    /// <summary>X-Plane's commands, with X-Plane's own description of each.</summary>
    IReadOnlyList<SimCommand> Commands();

    /// <summary>X-Plane's datarefs: names and types (values come from <see cref="ReadDatarefs"/>).</summary>
    IReadOnlyList<SimDataref> Datarefs();

    /// <summary>
    /// The latest values of these datarefs ("name" or "name[i]"). A dataref read for the first time has no value yet
    /// (it arrives within a moment); ones nobody reads for a while stop being watched.
    /// </summary>
    IReadOnlyList<DatarefReading> ReadDatarefs(IReadOnlyList<string> names);
}

public sealed record SimCommand(string Name, string? Description);

/// <param name="Type">X-Plane's value type: float, double, int, int_array, float_array or data (text).</param>
public sealed record SimDataref(string Name, string? Type);

/// <param name="Values">The number, or the array's numbers; null for text or before the first report.</param>
/// <param name="Text">A text ("data") dataref's value.</param>
/// <param name="Known">False when X-Plane has no dataref by that name.</param>
public sealed record DatarefReading(string Name, IReadOnlyList<double>? Values, string? Text, bool Known);

/// <param name="Type">How the sim describes it ("DOUBLE", "STRING"...).</param>
/// <param name="Value">The latest value the sim reported, or null before the first report.</param>
public sealed record SimInput(string Name, string Type, double? Value);

public sealed record SimLVar(string Name, double Value);

/// <param name="Text">A text value (an X-Plane "data" dataref), when it isn't a number.</param>
public sealed record ReadResult(string Expression, double? Value, string? Error, string? Text = null);

/// <param name="Settling">Hands off: anything that moves now is noise.</param>
/// <param name="LVars">L-vars are being watched too (the bridge is answering).</param>
/// <param name="Candidates">What changed, most recent first.</param>
/// <param name="Sim">"msfs" or "xplane": which sim's controls are being watched.</param>
public sealed record LearnStatus(bool Active, bool Settling, bool LVars, DateTimeOffset? Started, int Muted,
    IReadOnlyList<LearnCandidate> Candidates, string Sim = "msfs")
{
    public static LearnStatus Off { get; } = new(false, false, false, null, 0, Array.Empty<LearnCandidate>());
}

public enum PadControl { Left, Right, Big }

/// <summary>
/// A change worth telling live clients about. Types: "status" (no data: the status is worth fetching again), "learn"
/// (no data: learn mode changed), "tool" (<see cref="CurrentTool"/>: the selected tool changed), "readout"
/// (<see cref="ReadoutEvent"/>: the selected tool's value changed), "log" (<see cref="LogLine"/>). The API coalesces
/// bursts of the no-data kinds and sends the fresh state.
/// </summary>
public sealed record AppEvent(string Type, object? Data)
{
    public const string StatusType = "status", LearnType = "learn", ToolType = "tool", ReadoutType = "readout", LogType = "log";

    public static AppEvent Status { get; } = new(StatusType, null);
    public static AppEvent Learn { get; } = new(LearnType, null);
}

public sealed record AppStatus(
    AppInfo App,
    SimStatus Sim,
    PadStatus Pad,
    CurrentTool? Tool,
    IReadOnlyList<ToolStatus> Tools,
    IReadOnlyList<UnitStatus> Units,
    IReadOnlyList<FdKeyStatus>? FdKeys = null);

/// <summary>An FD-layer key that does something in this sim and aircraft: its number and what it's labelled.</summary>
public sealed record FdKeyStatus(int Key, string Label);

/// <param name="ConfigDir">Where settings.json, tools.json and avionics.json live.</param>
/// <param name="Running">False after a Stop (tray or API): the pad and the sim are let go until it's started again.</param>
/// <param name="Msfs">False in a build without MSFS support (macOS, Linux): only X-Plane can connect.</param>
/// <param name="Sims">The sims it looks for, "msfs" and / or "xplane": the page's "Sims you fly" (settings.json's
/// msfs.enabled and xplane.enabled), less MSFS in a build without it. The page shows only these sims' tools.</param>
/// <param name="SimConnectMissing">MSFS is on, but SimConnect (shipped next to the app, from the MSFS 2024 SDK)
/// wasn't found, so MSFS can't be reached until it's put back or an SDK is installed.</param>
public sealed record AppInfo(string Name, string Version, string ConfigDir, DateTimeOffset Started, bool Running = true, bool Msfs = true,
    IReadOnlyList<string>? Sims = null, bool SimConnectMissing = false);

/// <param name="Name">"MSFS 2024" (X-Plane later).</param>
/// <param name="Aircraft">The loaded aircraft, as the sim names it, or null.</param>
/// <param name="Bridge">The sim-side helper's version ("clikstp-bridge 6"), or null when it isn't answering.</param>
public sealed record SimStatus(string Name, bool Connected, string? Aircraft, string? Bridge);

/// <param name="Layer">"normal", or "fd" while the pad is in its flight director layer (key 5).</param>
public sealed record PadStatus(bool Connected, string Layer = "normal");

/// <param name="Screen">What the pad's screen shows for it.</param>
/// <param name="Readout">Its value right now ("29.92 inHg 1013 mbar"), or null.</param>
public sealed record CurrentTool(string Id, string Label, string Screen, string? Readout, string? Unit);

/// <param name="Available">Offered in the loaded aircraft right now (the big encoder visits only these).</param>
/// <param name="Sim">"msfs" or "xplane" for a tool made for one sim, null for one that works in either.</param>
/// <param name="Layer">"fd" for a tool of the pad's FD layer, else null.</param>
public sealed record ToolStatus(string Id, string Label, string? Unit, bool Available, string? Sim = null, string? Layer = null);

/// <param name="Variant">Which spelling of the unit the aircraft uses ("a2a", "wt"...).</param>
/// <param name="Active">Fitted and switched on.</param>
/// <param name="Keys">The pad's keys would go to this unit right now.</param>
public sealed record UnitStatus(string Id, string Label, string Variant, bool Active, bool Keys);

public sealed record ReadoutEvent(string Tool, string Text);

public sealed record LogLine(DateTimeOffset Time, string Level, string Text);
