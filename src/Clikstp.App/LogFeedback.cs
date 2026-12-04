using Clikstp.Core;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>Feedback written to the log (console and file). Replaces the old console-only output.</summary>
public sealed class LogFeedback : IFeedback
{
    private readonly ILogger _log;

    public LogFeedback(ILogger log) => _log = log;

    public void ToolSelected(Tool tool, string? readout) =>
        _log.LogInformation(">> {Tool}{Readout}", tool.Label, readout is null ? "" : "    " + readout);

    public void ReadoutChanged(Tool tool, string text) => _log.LogInformation("   {Tool}: {Text}", tool.Label, text);

    public void Idle(string text) => _log.LogInformation(">> {Text}", text);

    public void Message(string text)
    {
        if (text.Contains("ERROR", StringComparison.Ordinal) || text.Contains("exception", StringComparison.OrdinalIgnoreCase))
            _log.LogWarning("{Message}", text);
        else
            _log.LogInformation("{Message}", text);
    }
}
