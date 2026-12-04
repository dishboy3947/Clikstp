using System.Text.Json;
using System.Threading.Channels;

namespace Clikstp.Web;

/// <summary>One message for live clients: its type and its data as JSON.</summary>
public readonly record struct ServerEvent(string Type, string Json);

/// <summary>
/// Fans the app's changes out to every live client (SSE and WebSocket). Each client gets its own small queue; a client
/// that stops reading loses its oldest messages rather than holding anyone up. Bursts of "status" changes (an aircraft
/// loading fires dozens) are coalesced into one snapshot.
/// </summary>
public sealed class EventHub : IDisposable
{
    private static readonly TimeSpan Coalesce = TimeSpan.FromMilliseconds(100);
    private const int QueueLength = 256;

    private readonly IAppApi _app;
    private readonly JsonSerializerOptions _json;
    private readonly object _gate = new();
    private readonly List<Channel<ServerEvent>> _clients = new();
    private readonly Dictionary<string, Func<object>> _fetch;
    private readonly Dictionary<string, int> _pending = new();
    private bool _disposed;

    public EventHub(IAppApi app, JsonSerializerOptions json)
    {
        _app = app;
        _json = json;
        // The no-data kinds: the hub fetches the state itself once a burst settles.
        _fetch = new()
        {
            [AppEvent.StatusType] = () => _app.GetStatus(),
            [AppEvent.LearnType] = () => _app.GetLearn(),
        };
        _app.Changed += OnChanged;
    }

    public int ClientCount
    {
        get { lock (_gate) return _clients.Count; }
    }

    /// <summary>A new client: its queue starts with the current status. Dispose the subscription when it leaves.</summary>
    public Subscription Subscribe()
    {
        var channel = Channel.CreateBounded<ServerEvent>(new BoundedChannelOptions(QueueLength)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });
        channel.Writer.TryWrite(StatusEvent());
        lock (_gate)
        {
            if (_disposed) channel.Writer.TryComplete();
            else _clients.Add(channel);
        }
        return new Subscription(this, channel);
    }

    public ServerEvent StatusEvent() => new(AppEvent.StatusType, JsonSerializer.Serialize(_app.GetStatus(), _json));

    private void OnChanged(AppEvent e)
    {
        if (e.Data is null && _fetch.TryGetValue(e.Type, out var fetch))
        {
            lock (_pending)
            {
                if (_pending.GetValueOrDefault(e.Type) == 1) return;   // one is already on its way
                _pending[e.Type] = 1;
            }
            _ = Task.Delay(Coalesce).ContinueWith(_ =>
            {
                lock (_pending) _pending[e.Type] = 0;
                try { Broadcast(new ServerEvent(e.Type, JsonSerializer.Serialize(fetch(), _json))); }
                catch { /* the app is shutting down */ }
            }, TaskScheduler.Default);
            return;
        }
        Broadcast(new ServerEvent(e.Type, JsonSerializer.Serialize(e.Data, _json)));
    }

    private void Broadcast(ServerEvent e)
    {
        lock (_gate)
            foreach (var c in _clients) c.Writer.TryWrite(e);
    }

    private void Remove(Channel<ServerEvent> channel)
    {
        lock (_gate) _clients.Remove(channel);
        channel.Writer.TryComplete();
    }

    /// <summary>Ends every client's stream (the server is stopping).</summary>
    public void Dispose()
    {
        _app.Changed -= OnChanged;
        lock (_gate)
        {
            _disposed = true;
            foreach (var c in _clients) c.Writer.TryComplete();
            _clients.Clear();
        }
    }

    public sealed class Subscription : IDisposable
    {
        private readonly EventHub _hub;
        private readonly Channel<ServerEvent> _channel;

        internal Subscription(EventHub hub, Channel<ServerEvent> channel)
        {
            _hub = hub;
            _channel = channel;
        }

        public ChannelReader<ServerEvent> Reader => _channel.Reader;

        public void Dispose() => _hub.Remove(_channel);
    }
}
