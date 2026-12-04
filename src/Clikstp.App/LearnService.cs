using Clikstp.Core.Learn;
using Clikstp.Msfs;
using Clikstp.Web;
using Clikstp.XPlane;

namespace Clikstp.App;

/// <summary>
/// Learn mode. In X-Plane: every command that runs (X-Plane says so as it happens) and every cockpit or add-on dataref
/// that moves goes into the session; see <see cref="XPlaneLearn"/>. In MSFS: while it runs, every input event the aircraft reports a new value for, and (with the bridge)
/// every L-var that changed since the last look, goes into a <see cref="LearnSession"/>. The bridge is asked four times a
/// second. It stops on its own after ten quiet minutes, so a forgotten session doesn't keep the bridge busy.
/// </summary>
/// <remarks>
/// The bridge's "diff" remembers one previous snapshot for everyone, so learn mode and ClikstpRecon's watch would
/// confuse each other if run at the same time.
/// </remarks>
public sealed class LearnService : IDisposable
{
    public static readonly TimeSpan Settle = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan IdleStop = TimeSpan.FromMinutes(10);

    private readonly ControllerService _service;
    private readonly Action _changed;
    private readonly object _gate = new();
    private LearnSession? _session;
    private MsfsAdapter? _sim;
    private XPlaneAdapter? _xp;
    private CancellationTokenSource? _stop;
    private bool _lvars;
    private DateTimeOffset _lastActivity;

    /// <param name="changed">Called (on any thread) whenever there's something new to show.</param>
    public LearnService(ControllerService service, Action changed)
    {
        _service = service;
        _changed = changed;
    }

    public LearnStatus Status()
    {
        lock (_gate)
        {
            if (_session is not { } s) return LearnStatus.Off;
            return new LearnStatus(true, s.Settling(DateTimeOffset.Now), _lvars || _xp is not null, s.Started, s.MutedCount, s.Candidates,
                _xp is not null ? "xplane" : "msfs");
        }
    }

    public LearnStatus Start()
    {
        Stop(notify: false);
        if (_service.OnXPlane && _service.XPlane is { } xp) return StartXPlane(xp);
        var now = DateTimeOffset.Now;
        var sim = _service.Sim;
        var session = new LearnSession(now, Settle);
        if (sim is not null)
            foreach (var e in sim.SnapshotInputEvents())
                if (e.Value is { } v) session.Baseline(LearnSource.Input, e.Name, v);

        var stop = new CancellationTokenSource();
        lock (_gate)
        {
            _session = session;
            _sim = sim;
            _stop = stop;
            _lvars = sim?.Bridge is not null;
            _lastActivity = now;
        }
        if (sim is not null) sim.InputValueChanged += OnInput;
        _ = RunAsync(session, sim, stop.Token);
        _changed();
        return Status();
    }

    private LearnStatus StartXPlane(XPlaneAdapter xp)
    {
        var now = DateTimeOffset.Now;
        var session = new LearnSession(now, Settle) { CommandExists = xp.HasInputEvent };
        var stop = new CancellationTokenSource();
        lock (_gate)
        {
            _session = session;
            _xp = xp;
            _stop = stop;
            _lastActivity = now;
        }
        xp.CommandActivity += OnCommand;
        xp.LearnValueChanged += OnDataref;
        _ = xp.BeginLearningAsync();
        _ = RunAsync(session, null, stop.Token);   // the settle notice and the idle stop
        _changed();
        return Status();
    }

    private void OnCommand(string name, bool active) => Record(LearnSource.Command, name, active ? 0 : 1, active ? 1 : 0);
    private void OnDataref(string name, double? was, double now) => Record(LearnSource.Dataref, name, was, now);

    public void Stop() => Stop(notify: true);

    public void Mute(LearnSource source, string name)
    {
        lock (_gate) _session?.Mute(source, name);
        _changed();
    }

    public void Dispose() => Stop(notify: false);

    private void Stop(bool notify)
    {
        MsfsAdapter? sim;
        XPlaneAdapter? xp;
        lock (_gate)
        {
            if (_session is null) return;
            sim = _sim;
            xp = _xp;
            _xp = null;
            _stop?.Cancel();
            _stop?.Dispose();
            _stop = null;
            _session = null;
            _sim = null;
        }
        if (sim is not null) sim.InputValueChanged -= OnInput;
        if (xp is not null)
        {
            xp.CommandActivity -= OnCommand;
            xp.LearnValueChanged -= OnDataref;
            _ = xp.EndLearningAsync();
        }
        if (notify) _changed();
    }

    private void OnInput(string name, double value) => Record(LearnSource.Input, name, null, value);

    private void Record(LearnSource source, string name, double? was, double value)
    {
        var now = DateTimeOffset.Now;
        LearnCandidate? c;
        lock (_gate)
        {
            if (_session is not { } s) return;
            c = s.Observe(source, name, was, value, now);
            if (c is not null) _lastActivity = now;
        }
        if (c is not null) _changed();
    }

    private async Task RunAsync(LearnSession session, MsfsAdapter? sim, CancellationToken stop)
    {
        try
        {
            // Tell the page when the hands-off period is over.
            await Task.Delay(Settle, stop).ConfigureAwait(false);
            _changed();

            bool baseline = false;
            while (!stop.IsCancellationRequested)
            {
                if (sim?.Bridge is { } bridge)
                {
                    try
                    {
                        var changes = await bridge.DiffAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                        // The first answer is everything that moved since someone last asked: only a starting point.
                        if (baseline) foreach (var ch in changes) Record(LearnSource.LVar, ch.Name, ch.Was, ch.Now);
                        baseline = true;
                        lock (_gate) if (!_lvars) { _lvars = true; _changed(); }
                    }
                    catch (Exception) { /* busy or gone: next round */ }
                }

                bool idle;
                lock (_gate) idle = DateTimeOffset.Now - _lastActivity > IdleStop;
                if (idle) { Stop(); return; }
                await Task.Delay(Poll, stop).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
    }
}
