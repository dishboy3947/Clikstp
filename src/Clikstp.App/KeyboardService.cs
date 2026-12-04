using Clikstp.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>
/// --keys: drive the controller from the keyboard with no pad.
///   Left/Right arrow = big encoder ccw/cw     Enter = big press
///   A / D = left encoder ccw/cw               S = left press
///   J / L = right encoder ccw/cw              K = right press
///   Q = quit
/// </summary>
public sealed class KeyboardService : BackgroundService
{
    private readonly ControllerService _service;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger _log;

    public KeyboardService(ControllerService service, IHostApplicationLifetime lifetime, ILoggerFactory loggers)
    {
        _service = service;
        _lifetime = lifetime;
        _log = loggers.CreateLogger("Keyboard");
    }

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        _log.LogInformation("Keyboard mode: arrows = big, A/D = left, J/L = right, S/K = presses, Enter = big press, Q = quit");

        while (!stop.IsCancellationRequested)
        {
            bool available;
            try { available = Console.KeyAvailable; }
            catch (InvalidOperationException)
            {
                _log.LogWarning("No interactive console, so keyboard mode is off.");
                return;
            }

            if (!available) { await Task.Delay(20, stop).ConfigureAwait(false); continue; }

            var key = Console.ReadKey(true).Key;
            if (key == ConsoleKey.Q) { _lifetime.StopApplication(); return; }

            var controller = _service.Controller;
            if (controller is null) continue;
            var c = controller.ToolSet.Controls;

            switch (key)
            {
                case ConsoleKey.LeftArrow: controller.Handle(new DeviceInput(c.Big, InputKind.Ccw)); break;
                case ConsoleKey.RightArrow: controller.Handle(new DeviceInput(c.Big, InputKind.Cw)); break;
                case ConsoleKey.Enter: controller.Handle(new DeviceInput(c.Big, InputKind.Press)); break;
                case ConsoleKey.A: controller.Handle(new DeviceInput(c.Left, InputKind.Ccw)); break;
                case ConsoleKey.D: controller.Handle(new DeviceInput(c.Left, InputKind.Cw)); break;
                case ConsoleKey.J: controller.Handle(new DeviceInput(c.Right, InputKind.Ccw)); break;
                case ConsoleKey.L: controller.Handle(new DeviceInput(c.Right, InputKind.Cw)); break;
                case ConsoleKey.S: Press(controller, c.Left); break;
                case ConsoleKey.K: Press(controller, c.Right); break;
            }
        }
    }

    private static void Press(ToolController controller, byte control)
    {
        controller.Handle(new DeviceInput(control, InputKind.Press));
        controller.Handle(new DeviceInput(control, InputKind.Release));
    }
}
