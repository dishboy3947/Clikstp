using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Clikstp.Core;

namespace Clikstp.Audio;

/// <summary>
/// Audio cues for the pad: a note per tool the moment the big encoder moves, then (after it settles) the tool's
/// name spoken aloud. <see cref="Options.SpeakActive"/> and <see cref="Options.SpeakStandby"/> also read out the
/// frequencies: with the tool's name when it's selected, then as they change (the new active one when a radio swaps,
/// the standby one as it's tuned).
/// All sound is made on one worker thread, so the callers (pad thread, sim thread) never wait on audio.
/// </summary>
public sealed class AudioFeedback : IFeedback, IDisposable
{
    public sealed class Options
    {
        /// <summary>A note per tool, chimes for connect / disconnect, the page click.</summary>
        public bool Tones { get; init; } = true;

        /// <summary>Speak the tool's name once the big encoder settles.</summary>
        public bool SpeakTool { get; init; } = true;

        /// <summary>Speak the active frequency when the tool is selected and when it changes (a swap). Off by default.</summary>
        public bool SpeakActive { get; init; } = false;

        /// <summary>
        /// Speak the standby frequency when the tool is selected and when it changes (tuning), and any readout that
        /// isn't an active / standby pair (squawk, altimeter). Off by default: the chattiest of the three.
        /// </summary>
        public bool SpeakStandby { get; init; } = false;

        /// <summary>How long the big encoder must rest before the tool is spoken, so rolling past tools stays quiet.</summary>
        public TimeSpan SelectDelay { get; init; } = TimeSpan.FromMilliseconds(400);

        /// <summary>How long a frequency must rest before it is read back.</summary>
        public TimeSpan ReadoutDelay { get; init; } = TimeSpan.FromMilliseconds(700);
    }

    private enum PendingKind { Select, Readout, Plain }

    private sealed record Pending(PendingKind Kind, Tool? Tool, string? Text, DateTime Due);

    private abstract record Command;
    private sealed record PlayTone(byte[] Wav) : Command;
    private sealed record Select(Tool Tool, string? Readout) : Command;
    private sealed record Readout(Tool Tool, string Text) : Command;
    private sealed record Say(string Text) : Command;
    private sealed record Hush : Command;

    private static readonly Regex PageMessage = new(@"page (\d+) of \d+", RegexOptions.Compiled);

    private readonly IAudioOutput _out;
    private readonly Options _options;
    private readonly BlockingCollection<Command> _queue = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<string, byte[]> _toolTones = new();
    private readonly Dictionary<string, string> _lastSpoken = new();   // worker thread only
    private readonly Thread _thread;

    private readonly byte[] _pageTone = ToneGenerator.Click(1100, 45);
    private readonly byte[] _errorTone = ToneGenerator.Sequence((220, 90), (0, 40), (220, 90));
    private readonly byte[] _upChime = ToneGenerator.Sequence((660, 80), (880, 110));
    private readonly byte[] _downChime = ToneGenerator.Sequence((880, 80), (440, 140));

    private Pending? _pending;   // worker thread only

    public AudioFeedback(ToolSet set, IAudioOutput output, Options? options = null)
    {
        _out = output;
        _options = options ?? new Options();

        for (int i = 0; i < set.Tools.Count; i++)
            _toolTones[set.Tools[i].Id] = ToneGenerator.Click(ToneGenerator.ToolPitch(i));

        _thread = new Thread(Loop) { IsBackground = true, Name = "ClikstpAudio" };
        _thread.Start();
    }

    // --- IFeedback (called from any thread; these only enqueue) ----------------------------------

    public void ToolSelected(Tool tool, string? readout) => Enqueue(new Select(tool, readout));

    public void ReadoutChanged(Tool tool, string text) => Enqueue(new Readout(tool, text));

    /// <summary>No sim: say nothing (the screen shows why), and drop a tool name still waiting to be spoken.</summary>
    public void Idle(string text) => Enqueue(new Hush());

    // The controller and the sim adapter report events as plain text, so the few worth a sound are matched here.
    public void Message(string text)
    {
        if (text == "Sim not connected.") { Enqueue(new PlayTone(_errorTone)); return; }
        if (text.StartsWith("Pad connected") || text.StartsWith("[msfs] Connected to") || text.StartsWith("[xplane] Connected to"))
        { Enqueue(new PlayTone(_upChime)); return; }
        if (text.StartsWith("Pad disconnected") || text.StartsWith("[msfs] Sim closed") || text.StartsWith("[xplane] X-Plane disconnected"))
        { Enqueue(new PlayTone(_downChime)); return; }

        var page = PageMessage.Match(text);
        if (page.Success) Enqueue(new PlayTone(_pageTone));
    }

    // Calls can still arrive while the audio is being replaced or shut down; those are simply dropped.
    private void Enqueue(Command command)
    {
        try { _queue.Add(command); }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    /// <summary>Say something now, e.g. a start-up phrase that proves the speech works.</summary>
    public void Announce(string text) => Enqueue(new Say(text));

    public void Dispose()
    {
        _cts.Cancel();
        _thread.Join(1500);
        _queue.Dispose();
        _cts.Dispose();
    }

    // --- Worker thread ----------------------------------------------------------------------------

    private void Loop()
    {
        try
        {
            while (!_cts.IsCancellationRequested)
            {
                int wait = _pending is null
                    ? Timeout.Infinite
                    : (int)Math.Max(0, (_pending.Due - DateTime.UtcNow).TotalMilliseconds);

                if (_queue.TryTake(out var command, wait, _cts.Token))
                    Handle(command);

                if (_pending is { } p && DateTime.UtcNow >= p.Due)
                {
                    _pending = null;
                    SpeakNow(p);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Handle(Command command)
    {
        switch (command)
        {
            case PlayTone t:
                PlayWav(t.Wav);
                break;

            case Select s:
                _out.StopSpeech();
                if (_toolTones.TryGetValue(s.Tool.Id, out var tone)) PlayWav(tone);
                // Waits for the big encoder to settle, then says the name and/or the frequencies (whichever are on).
                _pending = new Pending(PendingKind.Select, s.Tool, s.Readout, DateTime.UtcNow + _options.SelectDelay);
                break;

            case Readout r:
                // A value that arrives while the selection is still waiting joins that announcement.
                if (_pending is { Kind: PendingKind.Select } sel && sel.Tool?.Id == r.Tool.Id)
                    _pending = sel with { Text = r.Text };
                else if (_options.SpeakActive || _options.SpeakStandby)
                    _pending = new Pending(PendingKind.Readout, r.Tool, r.Text, DateTime.UtcNow + _options.ReadoutDelay);
                else
                    _lastSpoken[r.Tool.Id] = r.Text;   // silent, but still the value the next change is compared with
                break;

            case Hush:
                _pending = null;
                _out.StopSpeech();
                break;

            case Say say:
                _pending = new Pending(PendingKind.Plain, null, say.Text, DateTime.UtcNow + TimeSpan.FromMilliseconds(120));
                break;
        }
    }

    private void SpeakNow(Pending p)
    {
        string phrase;
        switch (p.Kind)
        {
            case PendingKind.Select when p.Tool is not null:
                {
                    var parts = new List<string>(2);
                    if (_options.SpeakTool) parts.Add(SpeechText.Name(p.Tool));
                    if (p.Text is not null)
                    {
                        string said = SpeechText.Readout(p.Tool, p.Text, previous: null, _options.SpeakActive, _options.SpeakStandby);
                        if (said.Length > 0) parts.Add(said);
                        _lastSpoken[p.Tool.Id] = p.Text;   // later changes are compared with this, said or not
                    }
                    phrase = string.Join(". ", parts);
                    break;
                }
            case PendingKind.Readout when p.Tool is not null && p.Text is not null:
                {
                    phrase = SpeechText.Readout(p.Tool, p.Text, _lastSpoken.GetValueOrDefault(p.Tool.Id),
                        _options.SpeakActive, _options.SpeakStandby);
                    _lastSpoken[p.Tool.Id] = p.Text;
                    break;
                }
            default:
                // Announce(): said unless every kind of speech is off.
                phrase = _options.SpeakTool || _options.SpeakActive || _options.SpeakStandby ? p.Text ?? "" : "";
                break;
        }

        if (phrase.Length > 0) _out.Speak(phrase);
    }

    private void PlayWav(byte[] wav)
    {
        if (_options.Tones) _out.Play(wav);
    }
}
