namespace Clikstp.Core;

/// <summary>The simulator side. One implementation per sim (MSFS now, X-Plane someday).</summary>
public interface ISimAdapter
{
    bool IsConnected { get; }

    /// <summary>Which simulator this is: tools whose actions are for another one aren't offered.</summary>
    SimFamily Family => SimFamily.Msfs;

    /// <summary>The loaded aircraft's path (X-Plane's .acf, MSFS's aircraft folder), or null; for tools' "aircraft".</summary>
    string? AircraftPath => null;

    /// <summary>
    /// True when the loaded aircraft exposes an input event (B: variable) with this name, or, for "L:NAME",
    /// an L-var (MSFS with the WASM bridge).
    /// </summary>
    bool HasInputEvent(string name);

    /// <summary>
    /// True when some input event (X-Plane: command or dataref) matches a pattern with * in it (see
    /// <see cref="Requirement.Matches"/>). For requirements like "*FLC*". Adapters that can't list names say false.
    /// </summary>
    bool HasInputEventMatching(string pattern) => false;

    /// <summary>Queue an action for the sim. Must not block the caller. Never receives PageNext.</summary>
    void Execute(ActionSpec action);

    /// <summary>Raised when the connection to the sim goes up or down.</summary>
    event Action? ConnectionChanged;

    /// <summary>Raised when the list of input events changes (aircraft loaded, enumeration finished).</summary>
    event Action? InputEventsChanged;

    /// <summary>Raised with (key, text) when a sim value used for feedback changes, e.g. ("com1", "121.500 / 118.000").</summary>
    event Action<string, string>? ReadoutChanged;

    /// <summary>
    /// Start reporting an L-var's value (MSFS: plain SimConnect, no bridge needed). Safe to call again; reading an L-var
    /// the aircraft doesn't have reports 0.
    /// </summary>
    void WatchLVar(string name);

    /// <summary>The latest value of a watched L-var, or null before its first report.</summary>
    double? LVarValue(string name);

    /// <summary>Raised with (name, value) when a watched L-var changes.</summary>
    event Action<string, double>? LVarChanged;
}

/// <summary>What the user sees or hears. Console now; audio cues and RGB later.</summary>
public interface IFeedback
{
    void ToolSelected(Tool tool, string? readout);
    void ReadoutChanged(Tool tool, string text);
    void Message(string text);

    /// <summary>
    /// No sim is connected, so no tool is offered: show <paramref name="text"/> ("Awaiting sim connection") where the
    /// tool would be, and drop anything still waiting to be said. Outputs that have nothing to show can ignore it.
    /// </summary>
    void Idle(string text) { }
}
