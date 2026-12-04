using Clikstp.Core;

namespace Clikstp.App;

/// <summary>
/// Shows the selected tool and its readout on the pad's OLED, and sends a heartbeat every second so the firmware knows
/// the app is there (without one for 3 s it falls back to its own layer display). Line 0 is the tool, line 1 the
/// readout. Sends only when the text changes, plus once more whenever the pad reconnects.
/// </summary>
public sealed class PadDisplayFeedback : IFeedback, IDisposable
{
    private readonly Func<byte[], bool> _send;
    private readonly Timer _heartbeat;
    private readonly object _gate = new();
    private string _line0 = "", _line1 = "";
    private bool _resend = true;

    /// <param name="send">Writes one packet to the pad; returns false when it isn't connected.</param>
    public PadDisplayFeedback(Func<byte[], bool> send)
    {
        _send = send;
        _heartbeat = new Timer(_ => Beat(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public void ToolSelected(Tool tool, string? readout) => Show(tool.ScreenText, readout ?? "");

    public void ReadoutChanged(Tool tool, string text) => Show(null, text);

    public void Message(string text) { }   // log lines don't belong on a 21-character screen

    /// <summary>No sim: "Awaiting sim" / "connection" (the phrase is too long for one 21-character line).</summary>
    public void Idle(string text) => Show(IdleLines(text).Line0, IdleLines(text).Line1);

    /// <summary>A phrase over two 21-character lines, split at the last space that fits.</summary>
    internal static (string Line0, string Line1) IdleLines(string text)
    {
        const int Width = 21;
        if (text.Length <= Width) return (text, "");
        int cut = text.LastIndexOf(' ', Width);
        return cut <= 0 ? (text[..Width], text[Width..]) : (text[..cut], text[(cut + 1)..]);
    }

    /// <summary>The pad (re)connected: send the current text again.</summary>
    public void PadConnected()
    {
        lock (_gate) _resend = true;
        Beat();
    }

    private void Show(string? line0, string line1)
    {
        lock (_gate)
        {
            bool changed0 = line0 is not null && line0 != _line0;
            bool changed1 = line1 != _line1;
            if (line0 is not null) _line0 = line0;
            _line1 = line1;
            if (changed0 || _resend) Send(0, _line0);
            if (changed1 || _resend) Send(1, _line1);
            _resend = false;
        }
    }

    private void Beat()
    {
        bool alive = _send(HidProtocol.BuildHeartbeat());
        if (!alive)
        {
            lock (_gate) _resend = true;   // nothing reached the pad; repeat the text once it's back
            return;
        }

        lock (_gate)
        {
            if (!_resend) return;
            Send(0, _line0);
            Send(1, _line1);
            _resend = false;
        }
    }

    private void Send(int line, string text)
    {
        if (!_send(HidProtocol.BuildDisplay(line, text))) _resend = true;
    }

    public void Dispose() => _heartbeat.Dispose();
}
