namespace Clikstp.Core;

/// <summary>
/// Decides which reading of a watched L-var counts when two sources report it: plain SimConnect data requests, and
/// the WASM bridge's poll. Plain SimConnect reads didn't always arrive on the bench (3rd party aircraft with switchable
/// avionics configurations), so once the bridge has read an L-var its reading wins; SimConnect's only counts for
/// L-vars the bridge hasn't read (no bridge, or not polled yet). Two sources that disagree would otherwise flip a
/// unit on and off every second. This is not thread-safe: the adapter calls it from its worker thread.
/// </summary>
public sealed class LVarReadings
{
    private readonly Dictionary<string, double> _simConnect = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _bridge = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _noted = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A SimConnect report. Returns the value to publish, or null when the bridge's reading wins.</summary>
    public double? FromSimConnect(string name, double value)
    {
        _simConnect[name] = value;
        return _bridge.ContainsKey(name) ? null : value;
    }

    /// <summary>
    /// A bridge reading: always published. The first time per L-var, if SimConnect said something else or nothing,
    /// <paramref name="note"/> explains it for the log (it shows whether plain SimConnect reads can be trusted).
    /// </summary>
    public double FromBridge(string name, double value, out string? note)
    {
        note = null;
        _bridge[name] = value;
        if (_noted.Add(name))
        {
            bool scHas = _simConnect.TryGetValue(name, out var sc);
            if (!scHas || sc != value)
                note = $"L:{name}: the bridge reads {Bridge.BridgeClient.N(value)}, SimConnect " +
                       (scHas ? $"reported {Bridge.BridgeClient.N(sc)}" : "reported nothing") + "; using the bridge.";
        }
        return value;
    }

    /// <summary>Forget everything (disconnected).</summary>
    public void Clear()
    {
        _simConnect.Clear();
        _bridge.Clear();
    }
}
