using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>Compact console output ("14:36:55  message"), like the old console app.</summary>
public sealed class ConsoleLoggerProvider : ILoggerProvider
{
    private static readonly object Gate = new();

    public ILogger CreateLogger(string category) => new Logger();
    public void Dispose() { }

    private sealed class Logger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            string prefix = level >= LogLevel.Warning ? "! " : "";
            lock (Gate)
            {
                Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {prefix}{format(state, ex)}");
                if (ex is not null) Console.WriteLine(ex);
            }
        }
    }
}
