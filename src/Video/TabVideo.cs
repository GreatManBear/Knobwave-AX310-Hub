using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
namespace Knobwave.Video;

/// A video that could come next, as the tab's page lists it.
public sealed record Next(string Id, string Title, string? By, string? Length);
public sealed record Upcoming(List<Next> Planned, List<Next> Queue, List<Next> More);

/// A video in a browser tab, over a line its page script keeps open while it plays. On request the tab sends its own picture, ready for the
/// deck, so nothing is played twice. The sound stays in the tab.
public sealed class TabVideo(string id) : IPcPlayer
{
    sealed record Message(string? Id, string? Url, string? Title, double Time, double Duration, bool Playing, double Rate, bool Captions, bool Video, string? Fail, Upcoming? List, bool Moving);
    public string Id => id; public volatile PlayerState? State; public volatile byte[]? Frame; public volatile int FrameId;
    /// Why this tab cannot send its picture.
    public volatile string? Failed; public event Action? Changed, Framed, Started;
    /// When it last began to play. Of several tabs, the one that began last is the one being watched.
    public double StartedAt { get; private set; } = -1;
    WebSocket? line; long lostAt = Environment.TickCount64; readonly SemaphoreSlim sending = new(1); volatile bool wanted; long hushed = -9999;
    /// How long a line may be gone: the browser puts the extension to sleep now and then, and the tab then calls again.
    const int Grace = 4000, Loading = 15000; int patience = Grace;
    /// What comes next, once asked for. Listed is set at each answer.
    public volatile Upcoming? Upcoming; public volatile bool Listed;
    public void ListNext() => Tell(new { @do = "list" }); public void Open(string video) => Tell(new { @do = "open", id = video });
    /// Puts it next, or takes it out again.
    public void Plan(Next v) => Tell(new { @do = "plan", id = v.Id, title = v.Title, by = v.By, length = v.Length });

    public string Title => State?.Title ?? ""; public string Url => State?.Url ?? ""; public bool Playing => State is { Paused: false }; public double At => State?.Position ?? 0; public double Length => State?.Duration ?? 0; public double Rate => State?.Rate ?? 1;
    public bool Gone => line is null && Environment.TickCount64 - lostAt > patience;
    public bool Here => line is not null && Failed is null && State is { HasVideo: true };

    /// Ends when the line does. A first message was already read to learn whose it is.
    internal static async Task Listen(WebSocket w, Func<string, TabVideo> find)
    {
        var buf = new byte[1 << 19]; TabVideo? tab = null;
        try
        {
            while (w.State == WebSocketState.Open)
            {
                int n = 0; WebSocketReceiveResult r; do { r = await w.ReceiveAsync(new ArraySegment<byte>(buf, n, buf.Length - n), default); n += r.Count; } while (!r.EndOfMessage && n < buf.Length);
                if (r.MessageType == WebSocketMessageType.Close || n == buf.Length) break;
                if (r.MessageType == WebSocketMessageType.Binary)
                {
                    if (tab is { wanted: true }) { Data.Traffic.Add("pictures from a tab", n); if (Fits(buf.AsSpan(0, n))) { tab.Frame = buf[..n]; tab.FrameId++; tab.Framed?.Invoke(); } }
                    // it was sending when the browser's extension slept or Knobwave was restarted, and nobody told it to stop
                    else if (tab is not null) { Data.Traffic.Add("pictures nobody asked for", n); if (Environment.TickCount64 - tab.hushed > 1000) { tab.hushed = Environment.TickCount64; tab.Tell(new { @do = "stop" }); } }
                    continue;
                }
                Data.Traffic.Add("tab messages", n);
                if (n > 60000 || JsonSerializer.Deserialize<Message>(buf.AsSpan(0, n), Config.Json) is not { } m) break;
                if (tab is null) { if (m.Id is not { Length: > 0 and < 60 }) break; tab = find(m.Id); tab.line = w; if (tab.wanted) tab.Tell(new { @do = "start", quality = Config.Current.JpegQuality }); }
                tab.Hear(m);
            }
        }
        catch (Exception e) when (e is WebSocketException or JsonException or IOException or OperationCanceledException or ObjectDisposedException) { } // the browser was closed
        if (tab is null || tab.line != w) return; tab.line = null; tab.lostAt = Environment.TickCount64; tab.Changed?.Invoke();
        await Task.Delay(tab.patience + 100); tab.Changed?.Invoke();
    }
    void Hear(Message m)
    {
        if (m.List is { } l) { static List<Next> Good(List<Next>? of) => [.. (of ?? []).Where(v => v is { Id.Length: 11, Title: not null } && v.Id.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')).Take(25)]; Upcoming = new(Good(l.Planned), Good(l.Queue), Good(l.More)); Listed = true; Changed?.Invoke(); return; }
        if (m.Moving) { patience = Loading; return; } // the page loads the next video anew, which takes longer than a nap of the extension
        if (m.Fail is { } f) { Failed = f.Length > 200 ? f[..200] : f; Log.Write("tab picture: " + Failed); }
        else { if (m.Url != Url) patience = Grace; bool begins = m.Playing && m.Video && !Playing; if (m.Url != Url) Failed = null; /* the next video may do better */ State = new(m.Url ?? "", m.Title ?? "", m.Video, true, false, m.Time, m.Duration, !m.Playing, m.Rate > 0 ? m.Rate : 1, false, m.Captions); if (begins) { StartedAt = Ui.Engine.Now; Started?.Invoke(); } }
        Changed?.Invoke();
    }
    /// The deck gets these files as they are, so they must be what it can show: 800x480, not progressive.
    public static bool Fits(ReadOnlySpan<byte> j)
    {
        if (j.Length is < 200 or > Deck.Protocol.MostBytes || j[0] != 0xFF || j[1] != 0xD8 || j[^2] != 0xFF || j[^1] != 0xD9) return false;
        for (int i = 2; i + 9 < j.Length && j[i] == 0xFF; i += 2 + (j[i + 2] << 8 | j[i + 3])) if (j[i + 1] is 0xC0 or 0xC1 or 0xC2) return j[i + 1] == 0xC0 && (j[i + 5] << 8 | j[i + 6]) == 480 && (j[i + 7] << 8 | j[i + 8]) == 800; else if (j[i + 1] == 0xDA) return false;
        return false;
    }

    async void Tell(object what) => await Ask(what);
    async Task<bool> Ask(object what)
    {
        await sending.WaitAsync(); try { if (line is not { State: WebSocketState.Open } w) return false; await w.SendAsync(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(what)), WebSocketMessageType.Text, true, new CancellationTokenSource(2000).Token); return true; }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or InvalidOperationException) { return false; } finally { sending.Release(); }
    }
    /// Asks for the picture. The line is used every now and then, or the browser puts the extension to sleep while the video is paused.
    public async void Start()
    {
        if (wanted) return; wanted = true; int mine = ++starts; Frame = null; Tell(new { @do = "start", quality = Config.Current.JpegQuality });
        while (wanted && mine == starts) { await Task.Delay(20000).ConfigureAwait(false); if (wanted && mine == starts) Tell(new { @do = "ping" }); }
    }
    volatile int starts;
    public void Stop() { if (!wanted) return; wanted = false; Tell(new { @do = "stop" }); }
    public void Dispose() => Stop();
    public Task<bool> Play() => Ask(new { @do = "play" }); public Task<bool> Pause() => Ask(new { @do = "pause" }); public Task<bool> Seek(double t) => Ask(new { @do = "seek", time = t });
    public void Captions() => Tell(new { @do = "captions" }); public void Next() => Tell(new { @do = "next" }); public void Speed() => Tell(new { @do = "speed" });
}
