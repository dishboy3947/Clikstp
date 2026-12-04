using System.Collections.Concurrent;
using Clikstp.Core;
using Clikstp.XPlane;
using Xunit;

namespace Clikstp.Core.Tests;

/// <summary>
/// The X-Plane adapter against FakeXPlane: a small local server that answers like X-Plane's web API (REST and
/// WebSocket). Real sockets and real time, so these run in the "Timing" collection, and each waits for a condition
/// rather than for a fixed time where it can.
/// </summary>
[Collection("Timing")]
public class XplaneAdapterTests : IDisposable
{
    private readonly FakeXPlane _fake = new();
    private readonly XPlaneAdapter _xp;
    private readonly ConcurrentQueue<string> _logs = new();
    private readonly ConcurrentDictionary<string, string> _readouts = new();
    private string? _aircraft;

    public XplaneAdapterTests()
    {
        _xp = new XPlaneAdapter(() => _fake.Port);
        _xp.LogMessage += _logs.Enqueue;
        _xp.ReadoutChanged += (key, text) => _readouts[key] = text;
        _xp.AircraftChanged += a => _aircraft = a;
        _xp.Start();
    }

    public void Dispose()
    {
        _xp.Dispose();
        _fake.Dispose();
    }

    /// <summary>Polls until <paramref name="ok"/> is true or the time runs out; returns the last answer.</summary>
    internal static async Task<bool> Eventually(Func<bool> ok, int ms = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            if (ok()) return true;
            await Task.Delay(20);
        }
        return ok();
    }

    private async Task Connected() => Assert.True(await Eventually(() => _xp.IsConnected), "the adapter didn't connect to the fake X-Plane");

    private bool Subscribed(long id) { lock (_fake) return _fake.Subscribed.Contains(id); }

    [Fact]
    public async Task connects_and_knows_xplanes_commands_and_datarefs()
    {
        await Connected();

        Assert.Equal("12.1.4", _xp.Version);
        Assert.True(_xp.HasInputEvent("sim/radios/com1_standy_flip"));
        Assert.True(_xp.HasInputEvent("sim/light[0]"));        // an element counts by its dataref
        Assert.False(_xp.HasInputEvent("sim/nope"));
    }

    [Fact]
    public async Task subscribes_to_the_readouts_and_the_aircraft()
    {
        await Connected();
        Assert.True(await Eventually(() => Subscribed(FakeXPlane.Com1) && Subscribed(FakeXPlane.Aircraft)));

        string acf = Convert.ToBase64String("Aircraft/C172/c172.acf"u8.ToArray());
        _fake.Push($$$"""{"type":"dataref_update_values","data":{"{{{FakeXPlane.Com1}}}":121500,"{{{FakeXPlane.Com1Stby}}}":118000,"{{{FakeXPlane.Aircraft}}}":"{{{acf}}}"}}""");

        Assert.True(await Eventually(() => _readouts.TryGetValue("com1", out var t) && t == "121.500 / 118.000"));
        Assert.True(await Eventually(() => _aircraft == "Aircraft/C172/c172.acf"));
        Assert.Equal("Aircraft/C172/c172.acf", _xp.AircraftPath);
    }

    [Fact]
    public async Task cmd_runs_over_rest_and_cmd_begin_end_hold_over_the_websocket()
    {
        await Connected();

        _xp.Execute(ActionSpec.Parse("cmd:sim/radios/com1_standy_flip"));
        Assert.True(await Eventually(() => { lock (_fake) return _fake.Activated.Contains(FakeXPlane.Flip); }));

        _xp.Execute(ActionSpec.Parse("cmd-begin:sim/radios/com1_standy_flip"));
        _xp.Execute(ActionSpec.Parse("cmd-end:sim/radios/com1_standy_flip"));
        Assert.True(await Eventually(() => { lock (_fake) return _fake.Held.Count >= 2; }));
        lock (_fake)
        {
            Assert.Equal((FakeXPlane.Flip, true), _fake.Held[0]);
            Assert.Equal((FakeXPlane.Flip, false), _fake.Held[1]);
        }
    }

    [Fact]
    public async Task dref_steps_add_up_from_the_current_value_and_stop_at_the_top()
    {
        await Connected();
        (long Id, int Index, double Value) Last() { lock (_fake) return _fake.Writes.Last(); }
        int Writes() { lock (_fake) return _fake.Writes.Count; }

        // A fast spin: five steps before X-Plane echoes anything, starting from the 0.2 read over REST.
        for (int i = 0; i < 5; i++) _xp.Execute(ActionSpec.Parse("dref-step:sim/light[0]=0.1"));
        Assert.True(await Eventually(() => Writes() >= 5));
        Assert.Equal(FakeXPlane.Light, Last().Id);
        Assert.Equal(0, Last().Index);
        Assert.Equal(0.7, Last().Value, 9);

        for (int i = 0; i < 6; i++) _xp.Execute(ActionSpec.Parse("dref-step:sim/light[0]=0.1"));
        Assert.True(await Eventually(() => Writes() >= 11));
        Assert.Equal(1, Last().Value);

        _xp.Execute(ActionSpec.Parse("dref-toggle:sim/light[0]"));
        Assert.True(await Eventually(() => Writes() >= 12));
        Assert.Equal(0, Last().Value);                         // on flips to off
    }

    [Fact]
    public async Task an_unknown_command_is_reported_and_an_msfs_action_ignored()
    {
        await Connected();

        _xp.Execute(ActionSpec.Parse("event:COM_STBY_RADIO_SWAP"));   // MSFS: nothing to do here, and no crash
        _xp.Execute(ActionSpec.Parse("cmd:sim/nope"));

        Assert.True(await Eventually(() => _logs.Any(l => l.Contains("no command \"sim/nope\""))));
    }

    [Fact]
    public async Task the_explorer_gets_descriptions_and_types_and_reads_on_demand()
    {
        await Connected();

        Assert.Contains(_xp.Commands(), c => c.Name == "sim/radios/obs1_up" && c.Description == "OBS 1 up");
        Assert.Contains(_xp.Datarefs(), d => d.Name == "addon/knob" && d.Type == "float_array");

        var first = _xp.Read(new[] { "addon/knob[1]", "sim/nope" });
        Assert.True(first[0].Known);
        Assert.Null(first[0].Value);                           // known, its value on its way
        Assert.False(first[1].Known);
        Assert.True(await Eventually(() => Subscribed(FakeXPlane.Knob)));   // reading subscribes it
    }

    [Fact]
    public async Task learn_mode_hears_commands_and_moving_datarefs_then_unsubscribes()
    {
        await Connected();
        _xp.Read(new[] { "addon/knob[1]" });                   // the Explorer is reading this one
        var commands = new ConcurrentQueue<(string, bool)>();
        var moved = new ConcurrentQueue<(string, double?, double)>();
        _xp.CommandActivity += (name, active) => commands.Enqueue((name, active));
        _xp.LearnValueChanged += (name, was, now) => moved.Enqueue((name, was, now));

        await _xp.BeginLearningAsync();
        Assert.True(await Eventually(() => { lock (_fake) return _fake.CommandSubs.Contains(FakeXPlane.ObsUp) && _fake.Subscribed.Contains(FakeXPlane.Landing); }),
            "learning subscribes to every command and the cockpit datarefs");

        // The first values are only a baseline; the second push is what moved.
        _fake.Push($$$"""{"type":"dataref_update_values","data":{"{{{FakeXPlane.Landing}}}":0,"{{{FakeXPlane.Knob}}}":[0,0]}}""");
        await Task.Delay(150);
        _fake.Push($$$"""{"type":"dataref_update_values","data":{"{{{FakeXPlane.Landing}}}":1,"{{{FakeXPlane.Knob}}}":[0,0.5]}}""");
        _fake.Push($$$"""{"type":"command_update_is_active","data":{"{{{FakeXPlane.ObsUp}}}":true}}""");

        Assert.True(await Eventually(() => moved.Count >= 2 && commands.Count >= 1));
        Assert.Equal(2, moved.Count);
        Assert.Contains(("sim/cockpit2/switches/landing_lights_on", (double?)0, 1.0), moved);   // a switch
        Assert.Contains(("addon/knob[1]", (double?)0, 0.5), moved);                             // one array element
        Assert.True(commands.TryPeek(out var ran));
        Assert.Equal(("sim/radios/obs1_up", true), ran);
        Assert.Equal(0.5, _xp.Read(new[] { "addon/knob[1]" })[0].Value?.At(-1));

        await _xp.EndLearningAsync();
        Assert.True(await Eventually(() => { lock (_fake) return _fake.CommandsUnsubscribedAll && _fake.Unsubscribed.Contains(FakeXPlane.Landing); }),
            "learning stops: commands and learn-only datarefs unsubscribed");
        lock (_fake) Assert.DoesNotContain(FakeXPlane.Knob, _fake.Unsubscribed);   // the Explorer still reads it
    }

    [Fact]
    public async Task notices_xplane_going_away_and_reconnects()
    {
        await Connected();

        _fake.DropClients();

        Assert.True(await Eventually(() => !_xp.IsConnected, 3000));
        Assert.True(await Eventually(() => _xp.IsConnected, 8000));
    }
}

/// <summary>The adapter with an X-Plane that isn't ready yet, or that only gives its lists in pages.</summary>
[Collection("Timing")]
public class XplaneAdapterStartupTests
{
    [Fact]
    public async Task started_before_xplane_empty_lists_arent_a_connection_yet()
    {
        using var fake = new FakeXPlane { Starting = true };
        using var xp = new XPlaneAdapter(() => fake.Port);
        var logs = new ConcurrentQueue<string>();
        xp.LogMessage += logs.Enqueue;
        int inputChanges = 0;
        xp.InputEventsChanged += () => Interlocked.Increment(ref inputChanges);
        xp.Start();

        await Task.Delay(4000);
        Assert.False(xp.IsConnected);
        Assert.Contains(logs, l => l.Contains("starting up"));

        fake.Starting = false;
        Assert.True(await XplaneAdapterTests.Eventually(() => xp.IsConnected, 8000), "connects once X-Plane has its names");
        Assert.True(xp.HasInputEvent("sim/radios/com1_standy_flip"));

        // A command an aircraft's plugin registers later is picked up, and the tools re-check.
        int before = inputChanges;
        fake.LateCommand = true;
        // The adapter re-reads the lists every 5 s; 15 s leaves room for a slow machine.
        Assert.True(await XplaneAdapterTests.Eventually(() => xp.HasInputEvent("addon/late"), 15000), "a late command is picked up");
        Assert.True(inputChanges > before);
    }

    [Fact]
    public async Task pages_through_lists_and_uses_the_newest_api_version()
    {
        using var fake = new FakeXPlane { Paged = true, Versions = "\"v1\",\"v2\",\"v3\"" };
        using var xp = new XPlaneAdapter(() => fake.Port);
        xp.Start();

        Assert.True(await XplaneAdapterTests.Eventually(() => xp.IsConnected, 8000));
        Assert.True(xp.HasInputEvent("sim/radios/com1_standy_flip"));
        Assert.True(xp.HasInputEvent("sim/light"));
        lock (fake.Paths) Assert.Contains(fake.Paths, p => p.StartsWith("/api/v3/datarefs"));
    }
}
