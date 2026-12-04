using Clikstp.Web;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>
/// Keeps the last few hundred log lines in memory for the web API (GET /api/log, and "log" events on the live
/// stream), so a status page can show what the console shows.
/// </summary>
public sealed class RecentLog : ILoggerProvider
{
    private const int Keep = 300;

    private readonly object _gate = new();
    private readonly Queue<LogLine> _lines = new();

    public event Action<LogLine>? Added;

    public IReadOnlyList<LogLine> Snapshot()
    {
        lock (_gate) return _lines.ToList();
    }

    public ILogger CreateLogger(string category) => new Logger(this, category[(category.LastIndexOf('.') + 1)..]);

    public void Dispose() { }

    private void Add(LogLine line)
    {
        lock (_gate)
        {
            _lines.Enqueue(line);
            while (_lines.Count > Keep) _lines.Dequeue();
        }
        try { Added?.Invoke(line); } catch { }
    }

    private sealed class Logger : ILogger
    {
        private readonly RecentLog _owner;
        private readonly string _category;

        public Logger(RecentLog owner, string category)
        {
            _owner = owner;
            _category = category;
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            string text = format(state, ex);
            if (ex is not null) text += $" ({ex.Message})";
            _owner.Add(new LogLine(DateTimeOffset.Now, level switch
            {
                LogLevel.Warning => "warning",
                >= LogLevel.Error => "error",
                _ => "info",
            }, $"{_category}: {text}"));
        }
    }
}
