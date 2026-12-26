using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Weather, markets and headlines at a glance. Tap a market for its chart, or the headline for the full list.
sealed class HubPage(Engine e) : Page(e)
{
    public override string Name => "Hub";
    int seen = -1, headline; double rotated; readonly StockView stock = new(e); readonly NewsView news = new(e); string newest = "";
    static readonly SKRect Weather = new(12, 64, 270, 384), Mkt = new(282, 64, 788, 384), News = new(12, 396, 788, 468);

    public override void Enter() { E.Data.Wanted = true; seen = -1; stock.Close(); news.Close(); rotated = Engine.Now; }
    public override void Leave() { news.Leave(); E.Data.Wanted = false; }
    public override bool FullScreen => news.Open && news.Browsing; public void ShowDeals() { stock.Close(); news.Close(); news.Show(true); E.Redraw(); }
    public override int WaitMs => news.Open ? news.WaitMs : stock.Open ? 60000 : Math.Max(50, (int)((rotated + 9.02 - Engine.Now) * 1000));
    public override bool Tick()
    {
        if (news.Open) return news.Tick(); if (stock.Open) return stock.Tick(); bool c = seen != E.Data.Version; seen = E.Data.Version;
        if (E.Data.News is [var first, ..] && first.Title != newest) { newest = first.Title; headline = 0; rotated = Engine.Now; c = true; } // something new shows at once
        else if (Engine.Now - rotated > 9) { rotated = Engine.Now; headline++; c = true; }
        return c;
    }
    public override void Paint(SKCanvas c)
    {
        if (news.Open) { news.Paint(c); return; }
        if (stock.Open) { stock.Paint(c); return; }
        PaintWeather(c); PaintMarkets(c);
        c.Box(News, Draw.Panel); var n = E.Data.News;
        if (n.Count == 0) c.Label("Loading headlines…", 30, 439, 18, Draw.Dim);
        else
        {   // the newest dozen, in turn
            var h = n[headline % Math.Min(12, n.Count)]; bool hot = DateTimeOffset.Now - h.Published < TimeSpan.FromMinutes(30); if (hot) c.DrawCircle(30, 420, 4, Draw.Fill(Draw.Accent));
            c.Wrapped(h.Title, 42, 426, 19, Draw.Text, 600, 2, 25, true); c.Label(NewsView.Ago(h.Published), 770, 426, 15, hot ? Draw.Text : Draw.Dim, false, SKTextAlign.Right); c.Label(h.Source, 770, 450, 14, Draw.Dim, false, SKTextAlign.Right, 116);
        }
    }
    void PaintWeather(SKCanvas c)
    {
        string city = Config.Current.City.Trim(), note = E.Data.WeatherNote; c.Box(Weather, Draw.Panel); c.Label(DateTime.Now.ToString("dddd"), 28, 98, 22, Draw.Text, true, max: 226); c.Label(DateTime.Now.ToString("MMMM d"), 28, 126, 18, Draw.Dim, max: 226);
        if (note != "") c.Wrapped(note, 28, 250, 17, Draw.Dim, 226, 5, 23);
        else if (E.Data.Sky is { } s)
        {
            WeatherArt.Draw(c, s.Code, s.Day, 206, 196, 44); c.Label(Local.Degrees(s.Now), 28, 220, 64, Draw.Text, true, max: 130); c.Label(WeatherArt.Name(s.Code, s.Day), 28, 272, 22, Draw.Text, true, max: 226);
            c.Label($"{Local.Degrees(s.High)} / {Local.Degrees(s.Low)}" + (s.Rain >= 20 ? $"   {(WeatherArt.Snow(s.Code) || s.High <= 1 ? "snow" : "rain")} {s.Rain}%" : ""), 28, 304, 18, Draw.Dim, max: 226); c.Label(city == "" ? "Near you" : city, 28, 360, 17, Draw.Dim, max: 226);
        }
        else c.Label("…", 28, 220, 64, Draw.Text, true);
    }

    // The list fits the panel, however wide it is.
    int Rows => Math.Min(6, E.Data.Watch.Count); float RowH => Math.Min(54, 278f / Math.Max(1, Rows));
    void PaintMarkets(SKCanvas c)
    {
        c.Box(Mkt, Draw.Panel); var w = E.Data.Watch; var now = DateTimeOffset.Now; float left = Mkt.Left + 16, right = Mkt.Right - 14, from = Mkt.Left + Mkt.Width * .4f, to = right - Math.Max(82, Mkt.Width * .2f);
        c.Label("Markets", left, 90, 17, Draw.Dim, true); if (w.Count == 0) { c.Label("Loading…", left, 134, 20, Draw.Dim); return; }
        var main = w.FirstOrDefault(q => q.HasExtended) ?? w.FirstOrDefault(q => q.Phase(now) != Trading.Always) ?? w[0]; var phase = main.Phase(now);
        string say = phase switch { Trading.Open or Trading.Always => "Open", Trading.Pre => "Pre-market", Trading.After => "After hours", _ => "Closed" }; c.Label(say, right, 90, 15, Draw.Text, false, SKTextAlign.Right); c.DrawCircle(right - Draw.Measure(say, 15, false) - 11, 85, 4, Draw.Fill(phase switch { Trading.Closed => Draw.Dim, Trading.Open or Trading.Always => Draw.Up, _ => Draw.Accent }));
        for (int i = 0; i < Rows; i++)
        {
            float y = 102 + i * RowH; var q = w[i]; var mine = q.Phase(now); bool pre = mine == Trading.Pre && q.Extended is not null; double change = pre ? q.ExtendedPercent : q.ChangePercent;
            c.Label(q.Name, left, y + 18, 17, Draw.Text, true, max: from - left - 8); c.Label(q.Short(pre ? q.Extended!.Value : q.Price), left, y + 36, 15, Draw.Dim, max: from - left - 4);
            Chart.Mini(c, q, new SKRect(from, y + 8, to, y + RowH - 10), mine != Trading.Closed); c.Label(Chart.Percent(change), right, y + 18, 17, Chart.Tone(change), true, SKTextAlign.Right);
            // Small print: what happened since the close, or that this one is shut while the others trade.
            if (pre) c.Label("before open", right, y + 35, 13, Draw.Dim, false, SKTextAlign.Right);
            else if (q.Extended is not null) c.Label("after " + Chart.Percent(q.ExtendedPercent), right, y + 35, 13, Chart.Tone(q.ExtendedPercent), false, SKTextAlign.Right);
            else if (mine == Trading.Closed && phase != Trading.Closed) c.Label("closed", right, y + 35, 13, Draw.Dim, false, SKTextAlign.Right);
        }
    }
    public override bool Reselect() { if (news.Open && news.Browsing) { news.Back(); return true; } bool was = news.Open || stock.Open; news.Close(); stock.Close(); E.Redraw(); return was; }
    public override void Touch(TouchEvent t)
    {
        if (news.Open) { news.Touch(t); return; } if (stock.Open) { stock.Touch(t); return; } if (t.Phase != TouchPhase.Down) return;
        if (News.Contains(t.X, t.Y)) { if (E.Data.News.Count > 0) news.Show(); }
        else if (Mkt.Contains(t.X, t.Y)) { int i = (int)((t.Y - 102) / RowH); if (i >= 0 && i < Rows) stock.Show(E.Data.Watch[i]); }
        E.Redraw();
    }
}
