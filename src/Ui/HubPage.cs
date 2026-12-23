using System.Diagnostics;
using Sixdeck.Data; using Sixdeck.Deck;
using SkiaSharp;
namespace Sixdeck.Ui;

/// Weather, markets and headlines at a glance. Tap a market for its chart, or the headline for the full list.
sealed class HubPage(Engine e) : Page(e)
{
    public override string Name => "Hub";
    int seen = -1, headline; double rotated; bool newsOpen, opened; readonly Glide news = new(); int scroll => news.Pos; int downX, downY; int MaxNews => Math.Max(0, E.Data.News.Count * RowH - 412);
    static readonly SKRect Weather = new(12, 64, 270, 384), Mkt = new(282, 64, 788, 384), News = new(12, 396, 788, 468);
    const int RowH = 68;

    public override void Enter() { E.Data.Wanted = true; seen = -1; newsOpen = false; stock = null; rotated = Engine.Now; }
    public override void Leave() => E.Data.Wanted = false;
    public override int WaitMs => newsOpen && news.Moving ? 12 : newsOpen || stock is not null ? 60000 : Math.Max(50, (int)((rotated + 9.02 - Engine.Now) * 1000));
    public override bool Tick()
    {
        bool c = seen != E.Data.Version; seen = E.Data.Version;
        if (!newsOpen && stock is null && Engine.Now - rotated > 9) { rotated = Engine.Now; headline++; c = true; }
        return newsOpen && news.Tick(MaxNews) || c;
    }
    public override void Paint(SKCanvas c)
    {
        if (newsOpen) { PaintNews(c); return; }
        if (stock is not null) { PaintStock(c); return; }
        PaintWeather(c); PaintMarkets(c);
        c.Box(News, Draw.Panel); var n = E.Data.News;
        if (n.Count == 0) c.Label("Loading headlines…", 30, 439, 18, Draw.Dim);
        else { var h = n[headline % n.Count]; c.Wrapped(h.Title, 30, 426, 19, Draw.Text, 640, 2, 25, true); c.Label(Ago(h.Published), 770, 438, 16, Draw.Dim, false, SKTextAlign.Right); }
    }
    static string Ago(DateTimeOffset? t) { if (t is null) return ""; var d = DateTimeOffset.Now - t.Value; return d.TotalMinutes < 60 ? $"{Math.Max(1, (int)d.TotalMinutes)} min" : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} d ago"; }
    static SKColor Tone(double v) => v >= 0 ? Draw.Up : Draw.Down;
    static string Pct(double v) => $"{(v >= 0 ? "+" : "−")}{Math.Abs(v):0.00}%";

    void PaintWeather(SKCanvas c)
    {
        string city = Config.Current.City.Trim(); c.Box(Weather, Draw.Panel); c.Label(DateTime.Now.ToString("dddd"), 28, 98, 22, Draw.Text, true, max: 226); c.Label(DateTime.Now.ToString("MMMM d"), 28, 126, 18, Draw.Dim, max: 226);
        if (city == "") c.Wrapped("For the weather, set your city in config.json from the tray icon.", 28, 250, 17, Draw.Dim, 226, 4, 23);
        else { c.Label(E.Data.Temperature is double t ? Local.Degrees(t) : "…", 28, 300, 64, Draw.Text, true, max: 226); c.Label(city, 28, 340, 18, Draw.Dim, max: 226); }
    }

    // ---- one symbol, full page
    static readonly (string Name, string Range, string Step)[] ranges = [("Day", "1d", "5m"), ("Week", "5d", "30m"), ("Month", "1mo", "1d"), ("Year", "1y", "1wk"), ("5 years", "5y", "1mo")];
    Quote? stock; int range; bool loading;
    void LoadStock(Quote q, int r)
    {
        stock = q; range = r; loading = true; E.Redraw();
        _ = Task.Run(async () =>
        {
            Quote? got = null; try { got = await HubData.Yahoo(q.Symbol, q.Name, ranges[r].Range, ranges[r].Step); } catch (Exception ex) { Log.Write($"chart {q.Symbol}: {ex.Message}"); }
            E.Post(() => { if (stock?.Symbol != q.Symbol || range != r) return; loading = false; if (got is not null) stock = got; else E.Toast("Could not load that chart"); E.Redraw(); });
        });
    }
    void PaintStock(SKCanvas c)
    {
        var q = stock!; var tone = Tone(q.ChangePercent); c.Label(q.Name, 24, 100, 24, Draw.Text, true); c.Glyph(Icons.Close, 768, 88, 22, Draw.Dim);
        c.Label(q.Symbol.EndsWith("=X") ? $"{q.Price:0.0000}" : $"{q.Price:#,##0.00}", 24, 154, 46, Draw.Text, true); if (!loading) c.Label($"{Pct(q.ChangePercent)}  {ranges[range].Name.ToLowerInvariant()}", 700, 100, 21, tone, true, SKTextAlign.Right); c.Label(q.Currency, 700, 150, 17, Draw.Dim, false, SKTextAlign.Right);
        if (loading) c.Label("Loading…", 400, 290, 20, Draw.Dim, false, SKTextAlign.Center);
        else if (q.Trend.Length > 1) { c.Spark(q.Trend, new SKRect(24, 184, 690, 390), tone); c.Label(q.Trend.Max().ToString("#,##0.##"), 776, 196, 16, Draw.Dim, false, SKTextAlign.Right); c.Label(q.Trend.Min().ToString("#,##0.##"), 776, 390, 16, Draw.Dim, false, SKTextAlign.Right); }
        for (int i = 0; i < ranges.Length; i++) { var r = SKRect.Create(12 + i * 156, 416, 148, 52); c.Box(r, i == range ? Draw.Accent : Draw.Raised); c.Label(ranges[i].Name, r.MidX, r.MidY + 6, 18, i == range ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    void PaintMarkets(SKCanvas c)
    {
        c.Box(Mkt, Draw.Panel); c.Label("Markets", 298, 92, 17, Draw.Dim, true); var w = E.Data.Watch;
        if (w.Count == 0) c.Label("Loading…", 298, 134, 20, Draw.Dim);
        for (int i = 0; i < Math.Min(5, w.Count); i++)
        {
            float y = 124 + i * 54; var q = w[i];
            c.Label(q.Name, 298, y, 18, Draw.Text, true, max: 220); c.Label(q.Price >= 1000 ? q.Price.ToString("#,##0") : q.Price.ToString(q.Symbol.EndsWith("=X") ? "0.0000" : "0.00"), 298, y + 21, 16, Draw.Dim);
            c.Spark(q.Trend, new SKRect(530, y - 12, 670, y + 18), Tone(q.ChangePercent)); c.Label(Pct(q.ChangePercent), 772, y + 8, 17, Tone(q.ChangePercent), true, SKTextAlign.Right);
        }
    }
    void PaintNews(SKCanvas c)
    {
        var n = E.Data.News; c.Save(); c.ClipRect(new SKRect(0, 60, 800, 480));
        for (int i = 0; i < n.Count; i++)
        {
            float y = 64 + i * RowH - scroll; if (y > 480 || y < -RowH) continue;
            c.Wrapped(n[i].Title, 24, y + 28, 19, Draw.Text, 640, 2, 24); c.Label(Ago(n[i].Published), 776, y + 28, 16, Draw.Dim, false, SKTextAlign.Right); c.DrawRect(24, y + RowH - 2, 752, 1, Draw.Fill(Draw.Line));
        }
        c.Restore();
    }

    public override bool Reselect() { bool was = newsOpen || stock is not null; newsOpen = false; stock = null; E.Redraw(); return was; }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; if (newsOpen) { news.Down(); return; } }
        if (newsOpen && t.Phase == TouchPhase.Up) news.Up();
        // Only the news list scrolls; everything else reacts on touch-down.
        bool tap = newsOpen || opened ? t.Phase == TouchPhase.Up && !opened && Math.Abs(t.X - downX) < 20 && Math.Abs(t.Y - downY) < 20 : t.Phase == TouchPhase.Down; if (t.Phase == TouchPhase.Up) opened = false;
        if (newsOpen)
        {
            if (t.Phase == TouchPhase.Move) { news.Move(downY - t.Y, MaxNews); E.Redraw(); }
            else if (tap) { int i = (downY - 64 + scroll) / RowH; if (i >= 0 && i < E.Data.News.Count) Open(E.Data.News[i].Link); }
        }
        else if (stock is not null) { if (tap) { if (downY > 410) LoadStock(stock, Math.Clamp(downX / 160, 0, 4)); else if (downX > 700 && downY < 120) { stock = null; E.Redraw(); } } }
        else if (tap && Mkt.Contains(downX, downY)) { int i = (downY - 100) / 54; if (i >= 0 && i < Math.Min(5, E.Data.Watch.Count)) LoadStock(E.Data.Watch[i], 0); }
        else if (tap && News.Contains(downX, downY) && E.Data.News.Count > 0) { newsOpen = opened = true; news.Reset(); E.Redraw(); }
    }
    void Open(string link)
    {
        // Links come from a feed, so only ever hand web addresses to the shell.
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); E.Toast("Opened on your PC"); } catch (Exception ex) { Log.Write("open link: " + ex.Message); }
    }
}
