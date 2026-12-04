namespace Clikstp.App.Tray;

/// <summary>What the tray shows: everything it needs from the app, gathered at one moment.</summary>
/// <param name="Running">Connected to (or looking for) the pad and the sim; false after Stop.</param>
/// <param name="Tool">The selected tool's name, or null.</param>
/// <param name="WebPort">The web page's port, or null when the web API is off (the Open items then can't work).</param>
public sealed record TrayState(
    bool Running,
    bool SimConnected,
    bool PadConnected,
    bool BridgeAnswering,
    string? Tool,
    int? WebPort,
    bool StartsWithWindows);

/// <summary>What a tray menu item does.</summary>
public enum TrayCommand
{
    Open = 1,
    Explorer,
    StartStop,
    StartWithWindows,
    ConfigFolder,
    Quit,
}

/// <summary>One line of the tray menu; a null <see cref="Command"/> is a separator.</summary>
public sealed record TrayItem(TrayCommand? Command, string Text = "", bool Enabled = true, bool Checked = false, bool Bold = false)
{
    public static TrayItem Separator { get; } = new((TrayCommand?)null);
}

/// <summary>
/// The tray's words and menu, worked out from <see cref="TrayState"/>. Kept apart from the Windows plumbing
/// (NativeTray) so it can be tested anywhere.
/// </summary>
public static class TrayModel
{
    /// <summary>Windows cuts a tray tooltip at 127 characters.</summary>
    public const int MaxTooltip = 127;

    public static string Tooltip(TrayState s)
    {
        string text;
        if (!s.Running) text = "CLIKSTP: stopped";
        else
        {
            var parts = new List<string>
            {
                s.SimConnected ? (s.BridgeAnswering ? "sim connected" : "sim connected, no bridge") : "waiting for the sim",
                s.PadConnected ? "pad connected" : "pad not found",
            };
            if (s.SimConnected && !string.IsNullOrWhiteSpace(s.Tool)) parts.Add(s.Tool!);
            text = "CLIKSTP: " + string.Join(", ", parts);
        }
        return text.Length <= MaxTooltip ? text : text[..(MaxTooltip - 1)] + "…";
    }

    public static IReadOnlyList<TrayItem> Menu(TrayState s)
    {
        bool web = s.WebPort is not null;
        return new[]
        {
            new TrayItem(TrayCommand.Open, web ? "Open CLIKSTP" : "Open CLIKSTP (the web page is off in settings.json)", web, Bold: true),
            new TrayItem(TrayCommand.Explorer, "Open Explorer", web),
            TrayItem.Separator,
            new TrayItem(TrayCommand.StartStop, s.Running ? "Stop (let go of the pad and the sim)" : "Start"),
            new TrayItem(TrayCommand.StartWithWindows, "Start with Windows", Checked: s.StartsWithWindows),
            new TrayItem(TrayCommand.ConfigFolder, "Open config folder"),
            TrayItem.Separator,
            new TrayItem(TrayCommand.Quit, "Quit CLIKSTP"),
        };
    }

    /// <summary>The address of a page ("" for the status page, "explore"), or null when the web page is off.</summary>
    public static string? PageUrl(TrayState s, string page = "") =>
        s.WebPort is { } port ? $"http://127.0.0.1:{port}/{page}" : null;
}
