using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Clikstp.Core;

namespace Clikstp.Core.Tests;

public sealed class FakeSim : ISimAdapter
{
    private HashSet<string> _inputs = new(StringComparer.OrdinalIgnoreCase);

    public bool IsConnected { get; private set; }
    public SimFamily Family { get; set; } = SimFamily.Msfs;
    public string? Aircraft { get; set; }
    public string? AircraftPath => Aircraft;
    public List<ActionSpec> Executed { get; } = new();

    public bool HasInputEvent(string name) => _inputs.Contains(name);
    public bool HasInputEventMatching(string pattern) => _inputs.Any(n => Requirement.Matches(pattern, n));
    public void Execute(ActionSpec action) => Executed.Add(action);

    public event Action? ConnectionChanged;
    public event Action? InputEventsChanged;
    public event Action<string, string>? ReadoutChanged;
    public event Action<string, double>? LVarChanged;

    private readonly Dictionary<string, double> _lvars = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> Watched { get; } = new(StringComparer.OrdinalIgnoreCase);
    public void WatchLVar(string name) => Watched.Add(name);
    public double? LVarValue(string name) => _lvars.TryGetValue(name, out var v) ? v : null;
    public void SetLVar(string name, double value)
    {
        _lvars[name] = value;
        LVarChanged?.Invoke(name, value);
    }

    public void Connect(params string[] inputs)
    {
        IsConnected = true;
        _inputs = new HashSet<string>(inputs, StringComparer.OrdinalIgnoreCase);
        ConnectionChanged?.Invoke();
        InputEventsChanged?.Invoke();
    }

    public void SetInputs(params string[] inputs)
    {
        _inputs = new HashSet<string>(inputs, StringComparer.OrdinalIgnoreCase);
        InputEventsChanged?.Invoke();
    }

    public void Disconnect()
    {
        IsConnected = false;
        _inputs.Clear();
        ConnectionChanged?.Invoke();
        InputEventsChanged?.Invoke();
    }

    public void Raise(string key, string text) => ReadoutChanged?.Invoke(key, text);
}

public sealed class FakeFeedback : IFeedback
{
    public List<string> Selected { get; } = new();
    public List<string> Readouts { get; } = new();
    public List<string> Messages { get; } = new();
    public List<string> Idles { get; } = new();
    public void Idle(string text) => Idles.Add(text);

    public void ToolSelected(Tool tool, string? readout) => Selected.Add($"{tool.Label} {readout}");
    public void ReadoutChanged(Tool tool, string text) => Readouts.Add($"{tool.Label}: {text}");
    public void Message(string text) => Messages.Add(text);
}

/// <summary>An audio output that records what it was asked to play and say.</summary>
public sealed class FakeOutput : Clikstp.Audio.IAudioOutput
{
    private readonly object _lock = new();
    private int _tones, _stops;
    private readonly List<string> _spoken = new();

    public int Tones { get { lock (_lock) return _tones; } }
    public int Stops { get { lock (_lock) return _stops; } }
    public List<string> Spoken { get { lock (_lock) return _spoken.ToList(); } }   // a snapshot

    public void ClearSpoken() { lock (_lock) _spoken.Clear(); }
    public void Play(byte[] wav) { lock (_lock) _tones++; }
    public void Speak(string text) { lock (_lock) _spoken.Add(text); }
    public void StopSpeech() { lock (_lock) _stops++; }
}

/// <summary>An output that fails every call: the hub must carry on without it.</summary>
public sealed class ThrowingFeedback : IFeedback
{
    public void ToolSelected(Tool tool, string? readout) => throw new InvalidOperationException();
    public void ReadoutChanged(Tool tool, string text) => throw new InvalidOperationException();
    public void Message(string text) => throw new InvalidOperationException();
}

/// <summary>A small tool set shaped like the real one: COM 1 (one page), XPDR (two pages), a GNS 530 that needs its events.</summary>
public static class SampleTools
{
    public const string Json = """
        {
          "controls": { "left": 0, "right": 1, "big": 2 },
          "tools": [
            { "id": "com1", "label": "COM 1", "readout": "com1",
              "left":  { "cw": "event:COM_RADIO_WHOLE_INC", "ccw": "event:COM_RADIO_WHOLE_DEC", "press": "event:COM_STBY_RADIO_SWAP" },
              "right": { "cw": "event:COM_RADIO_FRACT_INC", "ccw": "event:COM_RADIO_FRACT_DEC" } },
            { "id": "xpdr", "label": "XPDR",
              "pages": [
                { "left": { "cw": "event:XPNDR_1000_INC", "press": "page:next" } },
                { "left": { "cw": "event:XPNDR_10_INC",   "press": "page:next" } }
              ] },
            { "id": "gns530", "label": "GNS 530", "vars": { "unit": "AS530" },
              "requires": [ "{unit}_GPS_INNER" ],
              "right": { "cw": "input:{unit}_GPS_INNER=1", "ccw": "input:{unit}_GPS_INNER=-1",
                         "press": "input:{unit}_CRSR=1", "release": "input:{unit}_CRSR=0" } }
          ]
        }
        """;

    public static ToolSet Load() => ToolConfigLoader.Parse(Json);
}

/// <summary>Files in the repository, found by walking up from the test's build folder to CLIKSTP.sln.</summary>
public static class Repo
{
    public static string Root { get; } = FindRoot();

    public static string File(params string[] parts) => Path.Combine(new[] { Root }.Concat(parts).ToArray());

    private static string FindRoot()
    {
        for (string? dir = AppContext.BaseDirectory; dir is not null; dir = Path.GetDirectoryName(dir))
            if (System.IO.File.Exists(Path.Combine(dir, "CLIKSTP.sln"))) return dir;
        throw new InvalidOperationException("CLIKSTP.sln not found above " + AppContext.BaseDirectory + ": run the tests from inside the repository.");
    }
}

/// <summary>
/// Tests that wait on real time (the audio worker's delays, file watchers, a local web server). xUnit runs test
/// classes in parallel; classes in this collection run one at a time, and never alongside the others, so a busy
/// machine doesn't make their waits flaky.
/// </summary>
[Xunit.CollectionDefinition("Timing", DisableParallelization = true)]
public sealed class TimingCollection { }
