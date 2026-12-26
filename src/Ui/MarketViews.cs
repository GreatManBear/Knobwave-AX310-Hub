using System.Diagnostics;
using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// One symbol, full page: price, trading hours, the line, and its newest headline. A finger on the line reads it.
sealed class StockView(Engine e)
{
    static readonly (string Name, string Range, string Step)[] ranges = [("Day", "1d", "5m"), ("Week", "5d", "30m"), ("Month", "1mo", "1d"), ("Year", "1y", "1wk"), ("5 years", "5y", "1mo")];
    static readonly SKRect Plot = new(24, 172, 706, 356), Story = new(12, 384, 788, 410);
    Quote? q; int range; bool loading, reading; float? finger; int version = -1; public bool Open => q is not null; public void Close() => q = null;

    Quote? Latest(string symbol) => e.Data.Quotes.FirstOrDefault(x => x.Symbol == symbol);
    public void Show(Quote x) { q = x; finger = null; Load(0); _ = Task.Run(() => FindStory(x)); }
    void Load(int r)
    {
        var x = q!; range = r; version = e.Data.Version; e.Redraw(); if (r == 0) { loading = false; q = Latest(x.Symbol) ?? x; return; } // the list already has the day
        loading = true; _ = Task.Run(async () =>
        {
            Quote? got = null; try { got = await Quote.Yahoo(HubData.Http, x.Symbol, x.Name, ranges[r].Range, ranges[r].Step); } catch (Exception ex) { Log.Write($"chart {x.Symbol}: {ex.Message}"); }
            e.Post(() => { if (q?.Symbol != x.Symbol || range != r) return; loading = false; if (got is not null) q = got; else e.Toast("Could not load that chart"); e.Redraw(); });
        });
    }
    public bool Tick() { if (q is null || range != 0 || version == e.Data.Version) return false; version = e.Data.Version; q = Latest(q.Symbol) ?? q; return true; }

    Headline? story;
    /// The newest headline that names it, or else the newest in its own feed.
    async Task FindStory(Quote x)
    {
        story = null; try
        {
            var all = News.Fresh(await News.About(HubData.Http, x.Symbol), DateTimeOffset.Now); var name = new System.Text.RegularExpressions.Regex($@"\b{System.Text.RegularExpressions.Regex.Escape(x.Name)}\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var got = all.FirstOrDefault(h => name.IsMatch(h.Title)) ?? all.FirstOrDefault(); e.Post(() => { if (q?.Symbol == x.Symbol) { story = got; e.Redraw(); } });
        }
        catch (Exception ex) { Log.Write($"news {x.Symbol}: {ex.Message}"); }
    }
    public void Paint(SKCanvas c)
    {
        var x = q!; var now = DateTimeOffset.Now; var today = Latest(x.Symbol) ?? x; var phase = today.Phase(now); bool live = phase is not Trading.Closed;
        PricePoint? at = null; if (!loading) at = Chart.Full(c, x, Plot, range == 0, live, finger); else c.Label("Loading…", Plot.MidX, Plot.MidY, 20, Draw.Dim, false, SKTextAlign.Center);
        c.Label(x.Name, 24, 92, 24, Draw.Text, true, max: 300); float w = 24 + Math.Min(300, Draw.Measure(x.Name, 24, true)) + 18; c.DrawCircle(w, 84, 5, Draw.Fill(phase switch { Trading.Closed => Draw.Dim, Trading.Open or Trading.Always => Draw.Up, _ => Draw.Accent })); c.Label(today.Words(now), w + 14, 91, 17, Draw.Dim, max: 720 - w); c.Glyph(Icons.Close, 768, 84, 22, Draw.Dim);
        if (at is { } p)
        {
            double from = (p.Value / x.PreviousClose - 1) * 100; var t = DateTimeOffset.FromUnixTimeSeconds(p.Time).LocalDateTime; c.Label(x.Text(p.Value), 24, 150, 44, Draw.Text, true); float px = 40 + Draw.Measure(x.Text(p.Value), 44, true);
            c.Label(Chart.Percent(from), px, 130, 19, Chart.Tone(from), true); c.Label(range == 0 ? t.ToString("t") : range == 1 ? t.ToString("ddd t") : t.ToString("D"), px, 152, 16, Draw.Dim);
        }
        else
        {
            // Before the opening the early price is the news, and the last close the small print.
            bool pre = range == 0 && phase == Trading.Pre && x.Extended is not null; double price = pre ? x.Extended!.Value : x.Price, ch = pre ? x.ExtendedPercent : x.ChangePercent, by = pre ? price - x.Price : x.Change;
            c.Label(x.Text(price), 24, 150, 44, Draw.Text, true); float px = 40 + Draw.Measure(x.Text(price), 44, true);
            c.Label($"{(ch >= 0 ? "▲" : "▼")} {x.Text(Math.Abs(by))}  {Chart.Percent(ch)}", px, 130, 19, Chart.Tone(ch), true); c.Label(pre ? $"{x.Currency}, before the open" : range == 0 ? x.Currency : $"{x.Currency}, {ranges[range].Name.ToLowerInvariant()}", px, 152, 16, Draw.Dim);
            if (pre) { c.Label("Last close", 776, 126, 16, Draw.Dim, false, SKTextAlign.Right); c.Label(x.Text(x.Price), 776, 150, 20, Draw.Text, true, SKTextAlign.Right); }
            else if (today.Extended is { } ext) { double k = today.ExtendedPercent; c.Label(today.ExtendedPart == Trading.Pre ? "Pre-market" : phase == Trading.Closed ? "Last after hours" : "After hours", 776, 126, 16, Draw.Dim, false, SKTextAlign.Right); c.Label($"{x.Text(ext)}  {Chart.Percent(k)}", 776, 150, 20, Chart.Tone(k), true, SKTextAlign.Right); }
            else if (today.High > 0) { c.Label($"Today {today.Short(today.Low)} to {today.Short(today.High)}", 776, 128, 15, Draw.Dim, false, SKTextAlign.Right); if (today.YearHigh > 0) c.Label($"52 weeks {today.Short(today.YearLow)} to {today.Short(today.YearHigh)}", 776, 150, 15, Draw.Dim, false, SKTextAlign.Right); }
        }
        if (story is { } h) { c.Label(h.Title, 24, 402, 16, Draw.Text, max: 640); c.Label(NewsView.Ago(h.Published), 776, 402, 15, Draw.Dim, false, SKTextAlign.Right); }
        for (int i = 0; i < ranges.Length; i++) { var r = SKRect.Create(12 + i * 156, 420, 148, 48); c.Box(r, i == range ? Draw.Accent : Draw.Raised); c.Label(ranges[i].Name, r.MidX, r.MidY + 6, 18, i == range ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    public void Touch(TouchEvent t)
    {
        if (reading) { if (t.Phase == TouchPhase.Up) { reading = false; finger = null; } else finger = t.X; e.Redraw(); return; } if (t.Phase != TouchPhase.Down) return;
        if (t.Y > 414) Load(Math.Clamp((t.X - 8) / 156, 0, 4)); else if (t.X > 700 && t.Y < 116) { Close(); e.Redraw(); } else if (t.Y >= 380) { if (story is { } h) NewsView.OpenOnPc(e, h.Link); } else if (t.Y >= 160 && !loading) { reading = true; finger = t.X; e.Redraw(); }
    }
}

/// All headlines, newest first.
sealed class NewsView(Engine e)
{
    static readonly (string Name, Topic? Only)[] all = [("Latest", null), ("Markets", Topic.Markets), ("My stocks", Topic.Stocks), ("Top stories", Topic.Top), ("Deals", Topic.Deals)];
    static bool HasDeals => Config.Current.DealFeeds.Count + Config.Current.DealSites.Count > 0; (string Name, Topic? Only)[] tabs = all; int TabW => 712 / tabs.Length;
    readonly SiteView site = new(e, e.Sites); public bool Browsing => site.Open; public int WaitMs => site.Open ? site.WaitMs : Moving ? 12 : 60000; public void Enter() => site.Enter(); public void Leave() => site.Leave();
    bool Deals => tabs[tab].Only == Topic.Deals; static List<Site> Sites => [.. Config.Current.DealSites.Take(4)]; static SKRect SiteBox(int i, int n) { float w = (776 - 8 * (n - 1)) / (float)n; return SKRect.Create(12 + i * (w + 8), 116, w, 48); }
    int Top => Deals && Sites.Count > 0 ? 174 : 116; const int RowH = 72; readonly Glide glide = new(); int tab, downX, downY, version = -1; bool fresh; IReadOnlyList<Headline> list = [];
    public bool Open { get; private set; } public void Close() { if (site.Open) site.Close(); Open = false; } public bool Moving => glide.Moving;
    int Max => Math.Max(0, list.Count * RowH - (480 - Top));
    void Pick(int i) { tabs = HasDeals ? all : all[..4]; tab = Math.Min(i, tabs.Length - 1); list = Deals ? e.Data.Deals : tabs[tab].Only is { } t ? [.. e.Data.News.Where(h => h.Topic == t)] : e.Data.News; }
    public void Show(bool deals = false) { Open = true; fresh = !deals; Pick(deals ? 4 : 0); glide.Reset(); }
    public bool Tick() { if (site.Open) return site.Tick(); bool c = version != e.Data.Version; if (c) { version = e.Data.Version; Pick(tab); } return glide.Tick(Max) || c; }

    /// From a website back to the list.
    public void Back() { site.Close(); e.Redraw(); }
    public static string Ago(DateTimeOffset t) { var d = DateTimeOffset.Now - t; return d.TotalMinutes < 2 ? "Just now" : d.TotalMinutes < 60 ? $"{(int)d.TotalMinutes} min ago" : d.TotalHours < 24 ? $"{(int)d.TotalHours} h ago" : $"{(int)d.TotalDays} d ago"; }
    public void Paint(SKCanvas c)
    {
        if (site.Open) { site.Paint(c); return; } for (int i = 0; i < tabs.Length; i++) { var r = SKRect.Create(12 + i * TabW, 62, TabW - 8, 44); c.Box(r, i == tab ? Draw.Accent : Draw.Raised, 22); c.Label(tabs[i].Name, r.MidX, r.MidY + 6, 17, i == tab ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        var sites = Sites; if (Deals) for (int i = 0; i < sites.Count; i++) { var r = SiteBox(i, sites.Count); c.Box(r, Draw.Raised); c.Label(sites[i].Name, r.MidX, r.MidY + 6, 17, Draw.Text, true, SKTextAlign.Center, r.Width - 16); }
        c.Glyph(Icons.Close, 756, 84, 22, Draw.Dim); if (list.Count == 0) { c.Label(e.Data.News.Count == 0 ? "Loading…" : "Nothing new here", 400, 300, 19, Draw.Dim, false, SKTextAlign.Center); return; }
        c.Save(); c.ClipRect(new SKRect(0, Top, 800, 480));
        for (int i = Math.Max(0, glide.Pos / RowH); i < list.Count; i++)
        {
            float y = Top + i * RowH - glide.Pos; if (y > 480) break; var h = list[i]; bool hot = DateTimeOffset.Now - h.Published < TimeSpan.FromMinutes(30); if (hot) c.DrawCircle(14, y + 24, 4, Draw.Fill(Draw.Accent));
            c.Wrapped(h.Title, 28, y + 30, 19, Draw.Text, 596, 2, 24, hot); c.Label(Ago(h.Published), 776, y + 30, 15, hot ? Draw.Text : Draw.Dim, hot, SKTextAlign.Right); c.Label(h.Source, 776, y + 53, 14, Draw.Dim, false, SKTextAlign.Right, 130); c.DrawRect(28, y + RowH - 2, 748, 1, Draw.Fill(Draw.Line));
        }
        c.Restore();
    }
    public void Touch(TouchEvent t)
    {
        if (site.Open) { site.Touch(t); return; } if (fresh) { if (t.Phase == TouchPhase.Up) fresh = false; return; } // the touch that opened the list
        if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; if (t.Y >= Top) glide.Down(); else if (t.X > 724 && t.Y < 112) { Close(); e.Redraw(); } else { if (t.Y < 112) { Pick(Math.Clamp((t.X - 8) / TabW, 0, tabs.Length - 1)); glide.Reset(); } else for (int n = 0; n < Sites.Count; n++) if (SiteBox(n, Sites.Count).Contains(t.X, t.Y)) { site.Show(Sites[n]); downY = 0; break; } e.Redraw(); } return; }
        if (downY < Top) return; if (t.Phase == TouchPhase.Move) { glide.Move(downY - t.Y, Max); e.Redraw(); return; }
        glide.Up(); int i = (downY - Top + glide.Pos) / RowH; if (Math.Abs(t.X - downX) < 20 && Math.Abs(t.Y - downY) < 20 && i >= 0 && i < list.Count) OpenOnPc(e, list[i].Link);
    }
    public static void OpenOnPc(Engine e, string link)
    {
        // Links come from a feed, so only ever hand web addresses to the shell.
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        e.Toast(Launcher.Open(u.AbsoluteUri) ?? "Opened on your PC");
    }
}
