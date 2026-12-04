using System.Net;
using Microsoft.AspNetCore.Http;

namespace Clikstp.Web;

/// <summary>
/// Keeps the API to this computer and to pages allowed to use it. The server only listens on 127.0.0.1 / ::1; on top
/// of that:
/// <list type="bullet">
/// <item>The Host header must be localhost, 127.0.0.1 or [::1]. A web page that points its own domain name at 127.0.0.1
/// (DNS rebinding) is turned away.</item>
/// <item>A request from a web page (it has an Origin header) is answered only for allowed origins: MSFS panels
/// (coui://), pages served by this API itself, and any listed in settings.json (web.allowedOrigins). Any other web
/// site the user has open can't read the status or change the config, even though the browser runs on this
/// computer.</item>
/// <item>Allowed origins get CORS headers, so a panel's fetch() can read the replies; browser preflights are
/// answered here.</item>
/// </list>
/// Requests without an Origin (curl, the app's own tools, a browser's address bar) only need the Host check.
/// <para>
/// With "Phones on this network" on (web.lan) the server listens on the network too. A request from another device
/// (its connection isn't from this computer's loopback) may use the pad but not change the setup: read the page, the
/// status, its live updates and the tool list, pick a tool, work the encoders and reorder the tools, from that page
/// itself (same origin) or with no Origin. Anything else gets a 403, so tools, which ones are hidden, and settings are
/// only changed on this computer. It must be
/// addressed to an IP address or this computer's name: a web page that points its own domain name at this computer
/// (DNS rebinding) is turned away. With the switch off, every request from the network is refused.
/// </para>
/// </summary>
public static class LocalOnly
{
    private static readonly string[] LocalHosts = { "localhost", "127.0.0.1", "[::1]", "::1" };

    public static bool IsLocalHost(string host) => LocalHosts.Contains(host, StringComparer.OrdinalIgnoreCase);

    /// <summary>A request from another device: its connection isn't from this computer's loopback address. (A browser
    /// on this computer that opens the page at its network address counts as another device: it gets the phone's
    /// page too.) No address, as in a test host: this computer.</summary>
    public static bool IsFromNetwork(HttpContext ctx)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null) return false;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return !IPAddress.IsLoopback(ip);
    }

    // What another device may read: the page and its files, the status and its live updates, the tool list (and
    // tools.json's ETag, which the page checks before refetching that list).
    private static readonly string[] ViewPaths = { "/", "/api", "/api/status", "/api/events", "/api/ws", "/api/tools/layout", "/api/config/tools" };

    /// <summary>
    /// Whether a request from another device may have this: what the page shows, the pad's own controls (pick a tool,
    /// turn or press an encoder) and the tools' order. Not changing tools or settings (or which tools are hidden), the
    /// log, the editor, learn mode or Explorer.
    /// </summary>
    public static bool IsAllowedFromNetwork(string method, PathString path)
    {
        string p = path.Value ?? "/";
        if (p.Length > 1) p = p.TrimEnd('/');
        // The tool order (tools.json's "order"; the endpoint itself refuses any change to which tools are hidden).
        if (HttpMethods.IsPut(method)) return p.Equals("/api/tools/layout", StringComparison.OrdinalIgnoreCase);
        if (HttpMethods.IsPost(method))
            return p.Equals("/api/input", StringComparison.OrdinalIgnoreCase)
                || p.Equals("/api/layer", StringComparison.OrdinalIgnoreCase)
                || (p.StartsWith("/api/tools/", StringComparison.OrdinalIgnoreCase) && p.EndsWith("/select", StringComparison.OrdinalIgnoreCase)
                    && p.Count(c => c == '/') == 4);   // /api/tools/{id}/select
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)) return false;
        if (p.StartsWith("/ui/", StringComparison.OrdinalIgnoreCase)) return p.IndexOf('/', 4) < 0;   // the page's own files
        if (p.Equals("/api/config/tools", StringComparison.OrdinalIgnoreCase)) return HttpMethods.IsHead(method);   // its ETag only
        return ViewPaths.Contains(p, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A Host another device may use: an IP address, or this computer's name (bare or .local). A domain name
    /// would be a web page pointing its own name at this computer (DNS rebinding).</summary>
    public static bool IsNetworkHost(string host)
    {
        if (IPAddress.TryParse(host.Trim('[', ']'), out _)) return true;
        string name = Dns.GetHostName();
        return host.Equals(name, StringComparison.OrdinalIgnoreCase) || host.Equals(name + ".local", StringComparison.OrdinalIgnoreCase);
    }

    /// <param name="ownPort">The port this API is listening on (pages it serves are same-origin).</param>
    /// <param name="extra">Origins listed in settings.json.</param>
    public static bool IsAllowedOrigin(string origin, int ownPort, IEnumerable<string> extra)
    {
        if (extra.Any(o => string.Equals(o.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase))) return true;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;   // includes "null" (file:// pages)
        if (uri.Scheme.Equals("coui", StringComparison.OrdinalIgnoreCase)) return true;   // MSFS's in-sim panels
        return uri.Scheme is "http" or "https" && IsLocalHost(uri.Host) && uri.Port == ownPort;
    }

    /// <param name="log">Told once about each origin that's refused, so a page that can't connect (an MSFS panel whose
    /// origin isn't what we expected, say) shows up in the app's log with the origin to allow.</param>
    /// <param name="lan">"Phones on this network" (web.lan), read on each request from another device.</param>
    public static Func<HttpContext, Func<Task>, Task> Middleware(Func<IEnumerable<string>> extraOrigins, Action<string>? log = null,
        Func<bool>? lan = null)
    {
        var reported = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        return (ctx, next) => IsFromNetwork(ctx) ? FromNetwork(ctx, next, lan?.Invoke() ?? false) : Handle(ctx, next, extraOrigins, origin =>
        {
            if (log is not null && reported.TryAdd(origin, true))
                log($"Web API: refused requests from {origin} (not an allowed origin). If that's a page you use, add it to web.allowedOrigins in settings.json.");
        });
    }

    private static async Task FromNetwork(HttpContext ctx, Func<Task> next, bool lan)
    {
        var request = ctx.Request;
        if (!lan)
        {
            await Reject(ctx, StatusCodes.Status403Forbidden,
                "Phones on this network are off. Turn them on on the CLIKSTP page on the computer that runs it.");
            return;
        }
        if (!IsNetworkHost(request.Host.Host))
        {
            await Reject(ctx, StatusCodes.Status403Forbidden, "From the network, open this computer by its address, e.g. http://192.168.1.50:8780/.");
            return;
        }
        if (!IsAllowedFromNetwork(request.Method, request.Path))
        {
            await Reject(ctx, StatusCodes.Status403Forbidden,
                "From another device you can pick tools and use the encoders. Change tools and settings on the computer that runs CLIKSTP.");
            return;
        }
        // From a web page: only the page this server gave that device (same origin), so another site open on the
        // phone can't read along.
        string? origin = request.Headers.Origin;
        if (!string.IsNullOrEmpty(origin) && !string.Equals(origin.TrimEnd('/'), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase))
        {
            await Reject(ctx, StatusCodes.Status403Forbidden, $"Requests from {origin} aren't allowed.");
            return;
        }
        ctx.Response.Headers["X-Clikstp-Access"] = "pad";
        await next();
    }

    private static async Task Handle(HttpContext ctx, Func<Task> next, Func<IEnumerable<string>> extraOrigins, Action<string> refused)
    {
        var request = ctx.Request;
        if (!IsLocalHost(request.Host.Host))
        {
            await Reject(ctx, StatusCodes.Status403Forbidden, "This API only answers requests addressed to localhost or 127.0.0.1.");
            return;
        }

        string? origin = request.Headers.Origin;
        if (!string.IsNullOrEmpty(origin))
        {
            if (!IsAllowedOrigin(origin, ctx.Connection.LocalPort, extraOrigins()))
            {
                refused(origin);
                await Reject(ctx, StatusCodes.Status403Forbidden,
                    $"Requests from {origin} aren't allowed. Add it to web.allowedOrigins in settings.json if it should be.");
                return;
            }

            var h = ctx.Response.Headers;
            h.AccessControlAllowOrigin = origin;
            h.Vary = "Origin";
            h.AccessControlExposeHeaders = "ETag";

            if (HttpMethods.IsOptions(request.Method) && request.Headers.ContainsKey("Access-Control-Request-Method"))
            {
                h.AccessControlAllowMethods = "GET, PUT, POST, OPTIONS";
                h.AccessControlAllowHeaders = "Content-Type, If-Match";
                h.AccessControlMaxAge = "600";
                if (request.Headers.ContainsKey("Access-Control-Request-Private-Network"))
                    h["Access-Control-Allow-Private-Network"] = "true";
                ctx.Response.StatusCode = StatusCodes.Status204NoContent;
                return;
            }
        }

        await next();
    }

    private static Task Reject(HttpContext ctx, int status, string error)
    {
        ctx.Response.StatusCode = status;
        return ctx.Response.WriteAsJsonAsync(new { error });
    }
}
