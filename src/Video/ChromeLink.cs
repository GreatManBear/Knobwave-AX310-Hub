using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
namespace Knobwave.Video;

public sealed record ChromeVideo(string Url, string Title, double Time, bool Playing, double At, double? Volume = null)
{
    public double Position => Playing ? Time + Ui.Engine.Now - At : Time;
}

/// Where the Chrome extension talks to. Listens on this PC only and accepts only that extension: browsers set the
/// Origin header themselves, so a web page cannot pretend to be it.
public sealed class ChromeLink : IDisposable
{
    public const string ExtensionId = "kdepionofgdljckcgkelbghoafaofhlo"; public static readonly int Port = Environment.GetEnvironmentVariable("AX310_TEST") is null ? 47310 : int.TryParse(Environment.GetEnvironmentVariable("AX310_PORT"), out int p) ? p : 47320 + Environment.ProcessId % 500; // a test keeps clear of the real one
    public event Action<ChromeVideo, bool>? PlayRequested; public event Action? Changed;
    public volatile ChromeVideo? Now; public volatile bool Seen;
    readonly HttpListener http = new();
    sealed record Message(string? Url, string? Title, double Time, bool Playing, double? Volume = null, bool Share = false);

    public ChromeLink()
    {
        http.Prefixes.Add($"http://localhost:{Port}/");
        try { http.Start(); _ = Task.Run(Listen); } catch (HttpListenerException e) { Log.Write("chrome link off: " + e.Message); }
    }
    public void Dispose() { try { http.Close(); } catch { } }

    async Task Listen()
    {
        while (http.IsListening)
        {
            HttpListenerContext c; try { c = await http.GetContextAsync(); } catch { return; }
            if (c.Request.IsWebSocketRequest) { _ = Task.Run(() => Line(c)); continue; }
            try { c.Response.StatusCode = await Handle(c.Request); } catch (Exception e) { c.Response.StatusCode = 400; Log.Write("chrome link: " + e.Message); }
            try { c.Response.Close(); } catch { }
        }
    }

    readonly ConcurrentDictionary<string, TabVideo> tabs = new();
    async Task Line(HttpListenerContext c)
    {
        try
        {
            if (!Known(c.Request) || c.Request.Url!.AbsolutePath != "/live") { c.Response.StatusCode = 403; c.Response.Close(); return; }
            using var w = (await c.AcceptWebSocketAsync(null)).WebSocket; await TabVideo.Listen(w, id => tabs.GetOrAdd(id, _ => new(id))); foreach (var t in tabs.Values) if (t.Gone) tabs.TryRemove(t.Id, out _);
        }
        catch (Exception e) { Log.Write("tab line: " + e.Message); }
    }
    static bool Known(HttpListenerRequest r) => r.IsLocal && r.Headers["Origin"] == "chrome-extension://" + ExtensionId;
    /// The tab that plays this address, if it can send its picture itself; without an address, any that plays.
    public TabVideo? Tab(string? url) => tabs.Values.FirstOrDefault(t => t.Here && (url is null ? t.Playing : t.Url == url || WebPlayer.Id(t.Url) is { Length: > 0 } x && x == WebPlayer.Id(url)));

    async Task<int> Handle(HttpListenerRequest r)
    {
        if (r.HttpMethod != "POST" || !Known(r) || r.ContentLength64 is < 0 or > 20000) return 403;
        using var reader = new StreamReader(r.InputStream); var m = JsonSerializer.Deserialize<Message>(await reader.ReadToEndAsync(), Config.Json);
        if (m is null) return 400; Seen = true;
        bool web = Uri.TryCreate(m.Url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https";
        switch (r.Url!.AbsolutePath)
        {
            case "/play" when web: PlayRequested?.Invoke(new(m.Url!, m.Title ?? "", m.Time, m.Share, Ui.Engine.Now, m.Volume), m.Share); break;
            case "/now": Now = web ? new ChromeVideo(m.Url!, m.Title ?? "", m.Time, m.Playing, Ui.Engine.Now, m.Volume) : null; break;
            default: return 400;
        }
        Changed?.Invoke(); return 204;
    }
}
