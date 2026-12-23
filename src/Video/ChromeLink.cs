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
    public const string ExtensionId = "kdepionofgdljckcgkelbghoafaofhlo"; public const int Port = 47310;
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
            try { c.Response.StatusCode = await Handle(c.Request); } catch (Exception e) { c.Response.StatusCode = 400; Log.Write("chrome link: " + e.Message); }
            try { c.Response.Close(); } catch { }
        }
    }

    async Task<int> Handle(HttpListenerRequest r)
    {
        if (r.HttpMethod != "POST" || r.Headers["Origin"] != "chrome-extension://" + ExtensionId || r.ContentLength64 is < 0 or > 20000) return 403;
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
