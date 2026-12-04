using System.Globalization;

namespace Clikstp.Core.Bridge;

/// <summary>A finished reply from the WASM bridge: the status line's payload and, for lists, the lines.</summary>
public sealed record BridgeReply(string Payload, IReadOnlyList<string> Lines);

/// <summary>The bridge answered "err", or a list arrived with a part missing.</summary>
public sealed class BridgeException(string message) : Exception(message);

public sealed record LVarValue(string Name, double Value);
public sealed record LVarChange(string Name, double Was, double Now);

/// <summary>
/// The app's side of the ClikstpBridge WASM module protocol (docs/bridge-protocol.md). Transport-free: the owner
/// supplies <c>send</c> (write one command into the Command client data area) and feeds every Response area update
/// into <see cref="OnMessage"/>. Thread-safe.
/// </summary>
public sealed class BridgeClient
{
    public const int MaxCommandLength = 1023;   // the area is 1 KB including the terminating NUL

    private readonly Action<string> _send;
    private readonly object _lock = new();
    private readonly Dictionary<string, Pending> _pending = new();
    private int _next;

    /// <param name="send">Writes one command. Called on the caller's thread.</param>
    /// <param name="tag">Prefix for this client's request ids, so two clients (app and recon) ignore each other's replies.</param>
    public BridgeClient(Action<string> send, string? tag = null)
    {
        _send = send;
        Tag = tag ?? Random.Shared.Next(0x1000, 0xFFFF).ToString("x4", CultureInfo.InvariantCulture);
    }

    public string Tag { get; }

    public TimeSpan DefaultTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Builds a command line, rejecting anything that would break the one-line text protocol.</summary>
    public static string Format(string id, string verb, string args = "")
    {
        if (string.IsNullOrWhiteSpace(verb) || verb.Contains(' '))
            throw new ArgumentException($"Bad bridge verb \"{verb}\"");
        if (id.Contains(' ') || args.IndexOfAny(['\n', '\r', '\0']) >= 0)
            throw new ArgumentException("Bridge commands must be one line");

        var line = args.Length == 0 ? $"{id} {verb}" : $"{id} {verb} {args}";
        if (line.Length > MaxCommandLength)
            throw new ArgumentException($"Bridge command too long ({line.Length} > {MaxCommandLength})");
        return line;
    }

    /// <summary>Send without waiting for a reply (encoder clicks). Errors show in the sim's dev console.</summary>
    public void Fire(string verb, string args = "") => _send(Format("-", verb, args));

    public Task<BridgeReply> RequestAsync(string verb, string args = "", TimeSpan? timeout = null)
    {
        string id;
        var pending = new Pending();
        lock (_lock)
        {
            id = $"{Tag}{++_next}";
            _pending[id] = pending;
        }

        string line;
        try { line = Format(id, verb, args); }
        catch
        {
            lock (_lock) _pending.Remove(id);
            throw;
        }

        var cts = new CancellationTokenSource(timeout ?? DefaultTimeout);
        cts.Token.Register(() =>
        {
            lock (_lock) _pending.Remove(id);
            pending.Done.TrySetException(new TimeoutException($"The WASM bridge didn't answer \"{verb}\""));
        });
        pending.Done.Task.ContinueWith(_ => cts.Dispose(), TaskScheduler.Default);

        try { _send(line); }
        catch (Exception ex)
        {
            lock (_lock) _pending.Remove(id);
            pending.Done.TrySetException(ex);
        }
        return pending.Done.Task;
    }

    /// <summary>Feed one Response-area update. Replies for other clients are ignored.</summary>
    public void OnMessage(string text)
    {
        if (string.IsNullOrEmpty(text)) return;

        int nl = text.IndexOf('\n');
        string first = (nl >= 0 ? text[..nl] : text).TrimEnd('\r');
        string body = nl >= 0 ? text[(nl + 1)..] : "";

        var head = first.Split(' ', 3);
        if (head.Length < 2) return;
        string id = head[0], status = head[1], payload = head.Length > 2 ? head[2] : "";

        Pending? p;
        lock (_lock)
        {
            if (!_pending.TryGetValue(id, out p)) return;   // not ours, or already timed out
            if (status == "part")
            {
                if (!int.TryParse(payload, NumberStyles.None, CultureInfo.InvariantCulture, out var seq) || seq != p.NextPart)
                    p.Broken = true;   // a lost or repeated part: finish, then report
                p.NextPart = seq + 1;
                p.Lines.AddRange(body.Split('\n', StringSplitOptions.RemoveEmptyEntries));
                return;
            }
            _pending.Remove(id);
        }

        if (status == "err") p.Done.TrySetException(new BridgeException(payload));
        else if (p.Broken) p.Done.TrySetException(new BridgeException("A part of the reply was lost; try again"));
        else p.Done.TrySetResult(new BridgeReply(payload, p.Lines));
    }

    /// <summary>Fail everything in flight (the sim connection dropped).</summary>
    public void Reset(string reason)
    {
        List<Pending> all;
        lock (_lock)
        {
            all = _pending.Values.ToList();
            _pending.Clear();
        }
        foreach (var p in all) p.Done.TrySetException(new BridgeException(reason));
    }

    // --- Typed helpers -------------------------------------------------------------------------

    /// <summary>The bridge's version string ("clikstp-bridge 1"), or null when it isn't installed or not answering.</summary>
    public async Task<string?> PingAsync(TimeSpan? timeout = null)
    {
        try { return (await RequestAsync("ping", "", timeout).ConfigureAwait(false)).Payload; }
        catch (Exception) { return null; }
    }

    public async Task<IReadOnlyList<LVarValue>> ListLVarsAsync(TimeSpan? timeout = null)
    {
        var reply = await RequestAsync("lvars", "", timeout ?? TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        return reply.Lines.Select(l => l.Split('\t')).Where(f => f.Length >= 2)
            .Select(f => new LVarValue(f[0], Num(f[1]))).ToList();
    }

    /// <summary>L-vars that changed since the previous diff. The first call only takes a baseline.</summary>
    public async Task<IReadOnlyList<LVarChange>> DiffAsync(TimeSpan? timeout = null)
    {
        var reply = await RequestAsync("diff", "", timeout ?? TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return reply.Lines.Select(l => l.Split('\t')).Where(f => f.Length >= 3)
            .Select(f => new LVarChange(f[0], Num(f[1]), Num(f[2]))).ToList();
    }

    public async Task<double> CalcAsync(string code, TimeSpan? timeout = null) =>
        Num((await RequestAsync("calc", code, timeout).ConfigureAwait(false)).Payload);

    /// <summary>
    /// Several L-vars in one round trip (bridge version 6 and later): name -> value, or null for a name the aircraft
    /// doesn't have. Names must fit one command; see <see cref="ChunkNames"/>.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, double?>> GetManyAsync(IReadOnlyCollection<string> names, TimeSpan? timeout = null)
    {
        var reply = await RequestAsync("getmany", string.Join(' ', names), timeout).ConfigureAwait(false);
        var result = new Dictionary<string, double?>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in reply.Lines.Select(l => l.Split('\t')).Where(f => f.Length >= 2))
            result[f[0]] = f[1] == "-" ? null : Num(f[1]);
        return result;
    }

    /// <summary>Splits names into groups that each fit one getmany command.</summary>
    public static IEnumerable<IReadOnlyList<string>> ChunkNames(IEnumerable<string> names, int maxArgs = BridgeBatcher.MaxArgs)
    {
        var group = new List<string>();
        int length = 0;
        foreach (var n in names)
        {
            if (group.Count > 0 && length + 1 + n.Length > maxArgs) { yield return group; group = new(); length = 0; }
            length += (group.Count > 0 ? 1 : 0) + n.Length;
            group.Add(n);
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>The number in a ping reply ("clikstp-bridge 6" -> 6), or 0.</summary>
    public static int VersionNumber(string? ping) =>
        ping is not null && int.TryParse(ping.Split(' ').LastOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : 0;

    public async Task<double> GetLVarAsync(string name, TimeSpan? timeout = null) =>
        Num((await RequestAsync("get", name, timeout).ConfigureAwait(false)).Payload);

    public static string N(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    internal static double Num(string text) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v
        : text.Trim().ToLowerInvariant() switch { "inf" => double.PositiveInfinity, "-inf" => double.NegativeInfinity, _ => double.NaN };

    private sealed class Pending
    {
        public readonly TaskCompletionSource<BridgeReply> Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly List<string> Lines = new();
        public int NextPart;
        public bool Broken;
    }
}
