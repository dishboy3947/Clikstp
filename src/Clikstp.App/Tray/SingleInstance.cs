namespace Clikstp.App.Tray;

/// <summary>
/// One CLIKSTP per Windows user: two copies would fight over the pad. A second launch (the Start menu shortcut clicked
/// again, say) asks the running copy to open its page and quits, so "launching it again" does the useful thing.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    // Local\ = this sign-in session. Named per config folder, so a test copy with --config can run beside the real one.
    private readonly Mutex _mutex;
    private readonly EventWaitHandle? _open;
    private readonly RegisteredWaitHandle? _wait;
    private readonly bool _owned;

    private SingleInstance(string configDir, Action onOpenAsked)
    {
        string id = Id(configDir);
        _mutex = new Mutex(initiallyOwned: true, @"Local\CLIKSTP-" + id, out _owned);
        if (!OperatingSystem.IsWindows()) return;   // named events are Windows-only; elsewhere the mutex alone guards

        _open = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\CLIKSTP-open-" + id);
        if (_owned)
            _wait = ThreadPool.RegisterWaitForSingleObject(_open, (_, _) => { try { onOpenAsked(); } catch { } }, null, Timeout.Infinite, executeOnlyOnce: false);
    }

    /// <summary>True for the first copy; false when another is running (it has been asked to open its page).</summary>
    public bool IsFirst => _owned;

    /// <param name="onOpenAsked">Called (on a pool thread) when a later launch asks this copy to show itself.</param>
    /// <param name="askToOpen">When another copy runs, ask it to open its page (a launch by the user). False for a
    /// launch by the sim (exe.xml), which should go unnoticed when CLIKSTP already runs.</param>
    public static SingleInstance Claim(string configDir, Action onOpenAsked, bool askToOpen = true)
    {
        var instance = new SingleInstance(configDir, onOpenAsked);
        if (!instance.IsFirst && askToOpen) instance._open?.Set();
        return instance;
    }

    /// <summary>A short, name-safe id for the config folder (case-insensitive, as Windows paths are).</summary>
    public static string Id(string configDir)
    {
        string full = Path.GetFullPath(configDir).TrimEnd('\\', '/').ToUpperInvariant();
        uint hash = 2166136261;   // FNV-1a: stable across runs, unlike string.GetHashCode
        foreach (char c in full) { hash ^= c; hash *= 16777619; }
        return hash.ToString("x8");
    }

    public void Dispose()
    {
        _wait?.Unregister(null);
        _open?.Dispose();
        if (_owned) { try { _mutex.ReleaseMutex(); } catch (ApplicationException) { } }
        _mutex.Dispose();
    }
}
