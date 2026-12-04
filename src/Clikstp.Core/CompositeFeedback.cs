namespace Clikstp.Core;

/// <summary>Sends every feedback call to several outputs (console, audio, later RGB).</summary>
public sealed class CompositeFeedback : IFeedback
{
    private readonly IFeedback[] _outputs;

    public CompositeFeedback(params IFeedback[] outputs) => _outputs = outputs;

    public void ToolSelected(Tool tool, string? readout)
    {
        foreach (var o in _outputs) o.ToolSelected(tool, readout);
    }

    public void ReadoutChanged(Tool tool, string text)
    {
        foreach (var o in _outputs) o.ReadoutChanged(tool, text);
    }

    public void Message(string text)
    {
        foreach (var o in _outputs) o.Message(text);
    }

    public void Idle(string text)
    {
        foreach (var o in _outputs) o.Idle(text);
    }
}
