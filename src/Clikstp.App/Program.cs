using Clikstp.App;
using Clikstp.App.Tray;
using Clikstp.Config;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// CLIKSTP: Doio Megalodon (QMK Raw HID) -> tool controller -> MSFS 2024.
//
//   CLIKSTP [--config DIR] [--console] [--keys] [--no-tray] [--no-audio] [--no-speech] [--no-tones] [--speak-readouts]
//           [--from-sim]
//   CLIKSTP --setup-msfs [--start-with-sim | --no-start-with-sim] [--addons DIR | --addons community] [--quiet]
//   CLIKSTP --remove-msfs [--quiet]
//   CLIKSTP --setup-xplane | --remove-xplane [--quiet]
//
// A windowless app that lives in the notification area (tray): left-click opens the CLIKSTP page, right-click has
// Stop/Start, Start with Windows, the config folder and Quit. Launching it again while it runs opens the page.
// --console (or --keys) opens a console window with the live log.
//
// Configuration lives in %APPDATA%\CLIKSTP (settings.json, tools.json), created from the shipped defaults on
// first run. Saved edits apply live; a broken edit is reported and the previous version stays in force.
// The local web API (status, live events, config editing): http://127.0.0.1:8780/api (settings.json: web).
// Logs: %APPDATA%\CLIKSTP\logs. The loaded aircraft's input events: %APPDATA%\CLIKSTP\inputevents.txt.

var options = AppOptions.Parse(args);
// The default folder also picks up the config of an install from before the rename (%APPDATA%\MegalodonSim).
var paths = options.ConfigDir is { } custom
    ? new ConfigPaths(custom, ConfigPaths.ShippedDefaultsDir)
    : new ConfigPaths(ConfigPaths.DefaultRoot, ConfigPaths.ShippedDefaultsDir, ConfigPaths.DefaultLegacyRoot);

// The installer's MSFS add-on work (and the Start menu's "Set up MSFS add-ons"): do it and exit.
if (options.IsSetupCommand) return SetupCommand.Run(options, paths);

// One copy per config folder: a second launch asks the first to open its page, then quits. When MSFS starts us
// (exe.xml) and we already run, nothing happens.
Action? openPage = null;
using var single = SingleInstance.Claim(paths.Root, () => openPage?.Invoke(), askToOpen: !options.FromSim);
if (!single.IsFirst) return 0;

if (options.WantsConsole) ConsoleWindow.Open();
bool useTray = OperatingSystem.IsWindows() && !options.NoTray;

// Our switches aren't host configuration, so they are not passed to the host builder.
var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
{
    Args = Array.Empty<string>(),
    ContentRootPath = AppContext.BaseDirectory,
});

builder.Logging.ClearProviders();
if (ConsoleWindow.Present) builder.Logging.AddProvider(new ConsoleLoggerProvider());
builder.Logging.AddProvider(new FileLoggerProvider(paths.LogsDir));
var recentLog = new RecentLog();   // the web API's /api/log
builder.Logging.AddProvider(recentLog);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);

builder.Services.AddSingleton(options);
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(sp =>
{
    var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Config");
    return new ConfigStore(paths, m =>
    {
        if (m.StartsWith("ERROR", StringComparison.Ordinal)) log.LogWarning("{Message}", m);
        else log.LogInformation("{Message}", m);
    });
});
builder.Services.AddSingleton<ControllerService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ControllerService>());
builder.Services.AddSingleton(recentLog);
builder.Services.AddSingleton<AppApi>();
builder.Services.AddSingleton<WebService>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<WebService>());   // after the controller, which it reports on
if (OperatingSystem.IsWindows() && useTray) TrayService.Register(builder.Services);   // after the web page, which it opens
if (options.Keys) builder.Services.AddHostedService<KeyboardService>();

var host = builder.Build();
if (OperatingSystem.IsWindows() && useTray) openPage = TrayService.Opener(host.Services);
await host.RunAsync();
return 0;
