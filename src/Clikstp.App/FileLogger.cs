using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Clikstp.App;

/// <summary>
/// A plain daily log file in the config folder's "logs" directory, so there is a record even when the app was
/// started by the sim with no console. Keeps the last 7 days.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _dir;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();

    public FileLoggerProvider(string dir)
    {
        _dir = dir;
        try
        {
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.GetFiles(dir, "clikstp-*.log")
                         .Where(f => File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-7)))
                File.Delete(old);
        }
        catch { /* logging must never stop the app */ }
    }

    public ILogger CreateLogger(string category) => _loggers.GetOrAdd(category, c => new FileLogger(this, c));

    internal void Write(string line)
    {
        lock (_gate)
        {
            try { File.AppendAllText(Path.Combine(_dir, $"clikstp-{DateTime.Now:yyyyMMdd}.log"), line + Environment.NewLine); }
            catch { }
        }
    }

    public void Dispose() { }

    private sealed class FileLogger : ILogger
    {
        private readonly FileLoggerProvider _owner;
        private readonly string _category;

        public FileLogger(FileLoggerProvider owner, string category)
        {
            _owner = owner;
            _category = category[(category.LastIndexOf('.') + 1)..];
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format)
        {
            if (!IsEnabled(level)) return;
            string text = $"{DateTime.Now:HH:mm:ss} {Short(level)} {_category}: {format(state, ex)}";
            if (ex is not null) text += Environment.NewLine + ex;
            _owner.Write(text);
        }

        private static string Short(LogLevel l) => l switch
        {
            LogLevel.Warning => "WARN ",
            LogLevel.Error => "ERROR",
            LogLevel.Critical => "CRIT ",
            _ => "INFO ",
        };
    }
}
