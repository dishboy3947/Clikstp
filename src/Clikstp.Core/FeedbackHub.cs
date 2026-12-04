namespace Clikstp.Core;

/// <summary>
/// The one IFeedback the controller talks to. Its outputs (log, audio, later RGB) can be swapped at any time,
/// e.g. when the audio settings change, without the controller noticing.
/// </summary>
public sealed class FeedbackHub : IFeedback
{
    private volatile IFeedback[] _outputs;

    public FeedbackHub(params IFeedback[] outputs) => _outputs = outputs;

    public void SetOutputs(params IFeedback[] outputs) => _outputs = outputs;

    public void ToolSelected(Tool tool, string? readout)
    {
        foreach (var o in _outputs) Safe(() => o.ToolSelected(tool, readout));
    }

    public void ReadoutChanged(Tool tool, string text)
    {
        foreach (var o in _outputs) Safe(() => o.ReadoutChanged(tool, text));
    }

    public void Message(string text)
    {
        foreach (var o in _outputs) Safe(() => o.Message(text));
    }

    public void Idle(string text)
    {
        foreach (var o in _outputs) Safe(() => o.Idle(text));
    }

    // One failing output (say, audio being torn down mid-call) must not stop the others or reach the pad thread.
    private static void Safe(Action a)
    {
        try { a(); } catch { }
    }
}
