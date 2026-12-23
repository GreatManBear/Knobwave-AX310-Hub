using Knobwave.Data;
using SkiaSharp;
namespace Knobwave.Ui;

/// Price lines. The dashed line is the previous close, so above or below it says up or down without the colour too.
static class Chart
{
    public static SKColor Tone(double v) => v >= 0 ? Draw.Up : Draw.Down;
    public static string Percent(double v) => $"{(v >= 0 ? "+" : "−")}{Math.Abs(v):0.00}%";

    /// A line has no use for more points than it has pixels: each step becomes one average, the last price stays exact.
    static List<SKPoint> Thin(List<SKPoint> p, float width)
    {
        int max = Math.Max(8, (int)(width / 2)); if (p.Count <= max) return p; var o = new List<SKPoint>(max + 1); double step = p.Count / (double)max;
        for (int i = 0; i < max; i++) { int a = (int)(i * step), b = Math.Max(a + 1, (int)((i + 1) * step)); float x = 0, y = 0; for (int k = a; k < b; k++) { x += p[k].X; y += p[k].Y; } o.Add(new(x / (b - a), y / (b - a))); }
        o[^1] = p[^1]; return o;
    }
    static void Line(SKCanvas c, List<SKPoint> p, SKColor col, float wide, float? fillTo = null)
    {
        if (p.Count < 2) return; using var path = new SKPath(); path.MoveTo(p[0]); for (int i = 1; i < p.Count; i++) path.LineTo(p[i]);
        if (fillTo is { } y) { using var area = new SKPath(path); area.LineTo(p[^1].X, y); area.LineTo(p[0].X, y); area.Close(); c.DrawPath(area, Draw.Fill(col.WithAlpha(0x22))); }
        var s = Draw.Fill(col); s.Style = SKPaintStyle.Stroke; s.StrokeWidth = wide; s.StrokeJoin = SKStrokeJoin.Round; s.StrokeCap = SKStrokeCap.Round; c.DrawPath(path, s); s.StrokeCap = SKStrokeCap.Butt;
    }
    static void Dashed(SKCanvas c, float x0, float x1, float y, float wide, SKColor col)
    {
        using var dash = SKPathEffect.CreateDash([6, 4], 0); var s = Draw.Fill(col); s.Style = SKPaintStyle.Stroke; s.StrokeWidth = wide; s.PathEffect = dash; c.DrawLine(x0, y, x1, y, s); s.PathEffect = null;
    }

    /// The small line in the markets list. With enough width, a day that is still going leaves room for the rest of it.
    public static void Mini(SKCanvas c, Quote q, SKRect r, bool live)
    {
        var pts = q.Line.Where(p => p.Part == Trading.Open).ToArray(); double change = q.ChangePercent; bool pre = pts.Length < 2 && q.Extended is not null; if (pre) { pts = q.Line; change = q.ExtendedPercent; }
        if (pts.Length < 2) return; float prev = (float)(pre ? q.Price : q.PreviousClose), lo = Math.Min(prev, pts.Min(p => p.Value)), hi = Math.Max(prev, pts.Max(p => p.Value)); if (hi - lo < 1e-9f) hi = lo + 1;
        var (from, to) = pre ? q.LongDay : q.Day; if (r.Width < 90 || to - from > 20 * 3600 || to <= from) (from, to) = (pts[0].Time, pts[^1].Time);
        float Y(float v) => r.Bottom - (v - lo) / (hi - lo) * r.Height; var p = Thin([.. pts.Select(x => new SKPoint(r.Left + r.Width * Math.Clamp((x.Time - from) / (float)(to - from), 0, 1), Y(x.Value)))], r.Width);
        Dashed(c, r.Left, r.Right, Y(prev), 1, Draw.Line); Line(c, p, Tone(change), 2, Y(prev)); if (live) c.DrawCircle(p[^1], 3, Draw.Fill(Tone(change)));
    }

    /// The big one. day: laid out by the clock, with the hours before and after trading in grey. Returns the point under the finger.
    public static PricePoint? Full(SKCanvas c, Quote q, SKRect r, bool day, bool live, float? finger)
    {
        var pts = q.Line; if (pts.Length < 2) return null; float prev = (float)q.PreviousClose, lo = pts.Min(p => p.Value), hi = pts.Max(p => p.Value); double change = q.Extended is not null && pts.All(p => p.Part == Trading.Pre) ? q.ExtendedPercent : q.ChangePercent;
        bool close = prev >= lo - (hi - lo) * .6f && prev <= hi + (hi - lo) * .6f; if (close) { lo = Math.Min(lo, prev); hi = Math.Max(hi, prev); } if (hi - lo < 1e-9f) hi = lo + 1; float pad = (hi - lo) * .04f; lo -= pad; hi += pad;
        var (from, to) = q.LongDay; bool clock = day && to > from && to - from <= 20 * 3600; if (day && !clock) (from, to) = (pts[0].Time, pts[^1].Time);
        float X(int i) => r.Left + r.Width * (day ? Math.Clamp((pts[i].Time - from) / (float)(to - from), 0, 1) : i / (float)(pts.Length - 1)); float Y(float v) => r.Bottom - (v - lo) / (hi - lo) * r.Height;
        float At(long t) => r.Left + r.Width * Math.Clamp((t - from) / (float)(to - from), 0, 1);
        if (clock && q.Day.From > from) // the hours around the trading day
            foreach (var (a, b, name) in new[] { (r.Left, At(q.Day.From), "Pre-market"), (At(q.Day.To), r.Right, "After hours") }) if (b - a > 4) { c.DrawRect(a, r.Top, b - a, r.Height, Draw.Fill(Draw.Panel)); if (b - a > 84) c.Label(name, (a + b) / 2, r.Top + 18, 14, Draw.Dim, false, SKTextAlign.Center); }
        // Three round prices, and the times underneath.
        double gap = Round((hi - lo) / 3); for (double v = Math.Ceiling(lo / gap) * gap; v < hi; v += gap) { float y = Y((float)v); c.DrawRect(r.Left, y, r.Width, 1, Draw.Fill(Draw.Line)); if (!close || Math.Abs(y - Y(prev)) > 18) c.Label(gap >= 1 ? v.ToString("#,##0") : q.Text(v), 780, y + 5, 14, Draw.Dim, false, SKTextAlign.Right); }
        if (close) { Dashed(c, r.Left, r.Right, Y(prev), 1.5f, Draw.Dim); c.Label(q.Short(prev), 780, Y(prev) + 5, 14, Draw.Text, false, SKTextAlign.Right); }
        Times(c, pts, r, X, day, clock ? (from, to) : null, At);
        List<SKPoint> Part(Func<PricePoint, bool> want, bool join) { var l = new List<SKPoint>(); for (int i = 0; i < pts.Length; i++) if (want(pts[i]) || join && i > 0 && want(pts[i - 1]) || join && i + 1 < pts.Length && want(pts[i + 1])) l.Add(new(X(i), Y(pts[i].Value))); return Thin(l, l.Count > 1 ? l[^1].X - l[0].X : 0); }
        if (day) { Line(c, Part(p => p.Part == Trading.Pre, true), Draw.Dim, 2); Line(c, Part(p => p.Part == Trading.After, true), Draw.Dim, 2); }
        var tone = Tone(change); Line(c, Part(p => p.Part == Trading.Open, false), tone, 2, close ? Y(prev) : r.Bottom);
        var end = new SKPoint(X(pts.Length - 1), Y(pts[^1].Value)); if (day && finger is null) { c.DrawCircle(end, 6, Draw.Fill(Draw.Bg)); c.DrawCircle(end, 4, Draw.Fill(pts[^1].Part == Trading.Open ? tone : live ? Draw.Text : Draw.Dim)); }
        if (finger is not { } f) return null; int best = 0; for (int i = 1; i < pts.Length; i++) if (Math.Abs(X(i) - f) < Math.Abs(X(best) - f)) best = i;
        c.DrawRect(X(best), r.Top, 1, r.Height, Draw.Fill(Draw.Text)); c.DrawCircle(X(best), Y(pts[best].Value), 8, Draw.Fill(Draw.Bg)); c.DrawCircle(X(best), Y(pts[best].Value), 6, Draw.Fill(Draw.Text)); return pts[best];
    }
    static double Round(double v) { double p = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(v, 1e-9)))), m = v / p; return p * (m < 1.5 ? 1 : m < 3.5 ? 2 : m < 7.5 ? 5 : 10); }

    static void Times(SKCanvas c, PricePoint[] pts, SKRect r, Func<int, float> x, bool day, (long From, long To)? clock, Func<long, float> at)
    {
        float y = r.Bottom + 20;
        if (clock is { } k)
        {   // whole hours
            int hours = (k.To - k.From) / 3600 > 10 ? 3 : 1; var t = DateTimeOffset.FromUnixTimeSeconds(k.From).LocalDateTime; t = t.Date.AddHours(Math.Ceiling(t.TimeOfDay.TotalHours / hours) * hours);
            for (; new DateTimeOffset(t).ToUnixTimeSeconds() <= k.To; t = t.AddHours(hours)) { float px = at(new DateTimeOffset(t).ToUnixTimeSeconds()); if (px > r.Left + 20 && px < r.Right - 20) c.Label(Hour(t), px, y, 14, Draw.Dim, false, SKTextAlign.Center); } return;
        }
        double span = pts[^1].Time - pts[0].Time; Func<DateTime, string> text = span < 2 * 86400 ? Hour : span < 12 * 86400 ? t => t.ToString("ddd") : span < 60 * 86400 ? t => t.ToString("MMM d") : span < 800 * 86400.0 ? t => t.ToString("MMM") : t => t.ToString("yyyy");
        string was = text(DateTimeOffset.FromUnixTimeSeconds(pts[0].Time).LocalDateTime); float next = r.Left + 26; for (int i = 1; i < pts.Length; i++) { string s = text(DateTimeOffset.FromUnixTimeSeconds(pts[i].Time).LocalDateTime); if (s == was) continue; was = s; float px = x(i); if (px < next || px > r.Right - 26) continue; c.Label(s, px, y, 14, Draw.Dim, false, SKTextAlign.Center); next = px + 92; }
    }
    static string Hour(DateTime t) => t.ToString(System.Globalization.DateTimeFormatInfo.CurrentInfo.ShortTimePattern.Contains('H') ? "HH:00" : "h tt");
}
