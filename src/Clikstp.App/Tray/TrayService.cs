using System.Diagnostics;
using System.Runtime.Versioning;
using Clikstp.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Clikstp.App.Tray;

/// <summary>
/// The tray icon and its menu: open the CLIKSTP page or the Explorer, stop/start the controller, start with Windows,
/// open the config folder, quit. The icon goes grey when stopped; its tooltip says what's connected.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class TrayService : IHostedService, IDisposable
{
    private readonly ControllerService _service;
    private readonly AppApi _api;
    private readonly WebService _web;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger _log;
    private readonly string? _exe = Environment.ProcessPath;
    private NativeTray? _tray;
    private Timer? _debounce;
    private volatile bool _autostart;

    public TrayService(ControllerService service, AppApi api, WebService web, IHostApplicationLifetime lifetime, ILoggerFactory loggers)
    {
        _service = service;
        _api = api;
        _web = web;
        _lifetime = lifetime;
        _log = loggers.CreateLogger("Tray");
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "icons");
        _autostart = _exe is not null && SafeAutostart();
        var tray = new NativeTray(State, Do, Path.Combine(dir, "clikstp.ico"), Path.Combine(dir, "clikstp-stopped.ico"));
        try
        {
            tray.Start();
            _tray = tray;
        }
        catch (Exception ex)
        {
            tray.Dispose();
            _log.LogWarning("The tray icon couldn't be shown ({Reason}); the app runs on. Open http://127.0.0.1:{Port}/ in a browser.",
                ex.Message, _service.Store.Settings.Web.Port);
            return Task.CompletedTask;
        }

        // Status changes come in bursts (aircraft load, a spun encoder); redraw at most a few times a second.
        _debounce = new Timer(_ => _tray?.Refresh());
        _api.Changed += OnChanged;
        _web.PortChanged += Refresh;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _api.Changed -= OnChanged;
        _web.PortChanged -= Refresh;
        _tray?.Dispose();
        _tray = null;
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _debounce?.Dispose();
        _tray?.Dispose();
    }

    /// <summary>Add the tray to the app, after the web page (which it opens).</summary>
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<TrayService>();
        services.AddHostedService(sp => sp.GetRequiredService<TrayService>());
    }

    /// <summary>The registered tray's <see cref="OpenPage"/>, for <see cref="SingleInstance"/>.</summary>
    public static Action Opener(IServiceProvider services) =>
        ((TrayService)services.GetService(typeof(TrayService))!).OpenPage;

    /// <summary>Open the CLIKSTP page: a later launch of the exe asks for this.</summary>
    public void OpenPage() => Do(TrayCommand.Open);

    private void OnChanged(AppEvent e)
    {
        if (e.Type is AppEvent.StatusType or AppEvent.ToolType) _debounce?.Change(250, Timeout.Infinite);
    }

    private void Refresh() => _debounce?.Change(50, Timeout.Infinite);

    private TrayState State()
    {
        var s = _api.GetStatus();
        // X-Plane needs no bridge, so it never counts as missing one.
        bool bridgeOk = s.Sim.Bridge is not null || s.Sim.Name.StartsWith("X-Plane", StringComparison.Ordinal);
        return new TrayState(s.App.Running, s.Sim.Connected, s.Pad.Connected, bridgeOk, s.Tool?.Label, _web.Port, _autostart);
    }

    private void Do(TrayCommand command)
    {
        try
        {
            switch (command)
            {
                case TrayCommand.Open: Browse(""); break;
                case TrayCommand.Explorer: Browse("explore"); break;
                case TrayCommand.StartStop:
                    // Off the tray's thread: opening the pad and the sim takes a moment.
                    _ = Task.Run(() =>
                    {
                        try { if (_service.Running) _service.Stop(); else _service.Start(); }
                        catch (Exception ex) { _log.LogWarning("Couldn't {What}: {Reason}", _service.Running ? "stop" : "start", ex.Message); }
                    });
                    break;
                case TrayCommand.StartWithWindows:
                    if (_exe is null) break;
                    Autostart.Set(_exe, !_autostart);
                    _autostart = SafeAutostart();
                    _log.LogInformation(_autostart ? "CLIKSTP starts with Windows ({Exe})." : "CLIKSTP no longer starts with Windows.", _exe);
                    _tray?.Refresh();
                    break;
                case TrayCommand.ConfigFolder:
                    Shell(_service.Store.Paths.Root);
                    break;
                case TrayCommand.Quit:
                    _lifetime.StopApplication();
                    break;
            }
        }
        catch (Exception ex) { _log.LogWarning("Tray: {Command} failed: {Reason}", command, ex.Message); }
    }

    private void Browse(string page)
    {
        if (_web.Port is not { } port)
        {
            _log.LogWarning("The CLIKSTP page is off (settings.json: web.enabled) or its port is taken, so there's nothing to open.");
            return;
        }
        Shell($"http://127.0.0.1:{port}/{page}");
    }

    private static void Shell(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();

    private bool SafeAutostart()
    {
        try { return Autostart.IsEnabled(_exe!); }
        catch { return false; }
    }
}
