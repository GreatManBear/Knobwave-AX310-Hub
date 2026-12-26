using Knobwave.Data;
using SkiaSharp;
namespace Knobwave.Ui;

/// The screen saver: time, weather, the first markets of the watchlist, and one line for a running timer, the music or the
/// newest headlines in turn. Made to be read from across the room, so few things, and large. Nothing private is on it.
sealed class Saver(HubData d, Engine? e = null)
{
    const double Turn = 20; int seen = -1, headline; double turned;
    bool Timing => !locked && e?.TimerEnds > 0; string? Offer => locked ? null : e?.Offer; bool locked;
    public bool Tick()
    {
        bool c = seen != d.Version; seen = d.Version; if (Engine.Now - turned > Turn) { turned = Engine.Now; headline++; c = true; } return c;
    }
    /// On the lock screen it says nothing about what plays or runs.
    public void Paint(SKCanvas c, Track? track, bool asked, bool locked = false)
    {
        this.locked = locked; if (locked) (track, asked) = (null, false);
        var now = DateTime.Now; c.Label(Local.BigClock(now), 30, 146, 144, Draw.Text, true); c.Label(now.ToString("dddd, MMMM d"), 38, 192, 26, Draw.Dim);
        if (d.Sky is { } s)
        {
            WeatherArt.Draw(c, s.Code, s.Day, 700 - Draw.Measure(Local.Degrees(s.Now), 72, true), 84, 48); c.Label(Local.Degrees(s.Now), 772, 108, 72, Draw.Text, true, SKTextAlign.Right);
            c.Label(WeatherArt.Name(s.Code, s.Day), 772, 154, 22, Draw.Text, false, SKTextAlign.Right, 270);
            c.Label($"{Local.Degrees(s.High)} / {Local.Degrees(s.Low)}" + (s.Rain >= 20 ? $"    {s.Rain}% chance of {(WeatherArt.Snow(s.Code) || s.High <= 1 ? "snow" : "rain")}" : ""), 772, 186, 19, Draw.Dim, false, SKTextAlign.Right, 270);
        }
        Markets(c); if (asked && !Timing) Buttons(c); else Line(c, track);
    }
    /// Over a photo: the time, the date and the weather in one corner, on a shade that keeps them readable.
    public void Over(SKCanvas c, bool asked)
    {
        locked = false;
        using (var fade = SKShader.CreateLinearGradient(new(0, 300), new(0, 480), [SKColors.Black.WithAlpha(0), SKColors.Black.WithAlpha(0xB4)], SKShaderTileMode.Clamp)) { var p = Draw.Fill(SKColors.White); p.Shader = fade; c.DrawRect(0, 300, 800, 180, p); p.Shader = null; }
        if (asked && !Timing) { Buttons(c); return; }
        var now = DateTime.Now; string time = Local.BigClock(now); c.Label(time, 26, 454, 72, Draw.Text, true); float x = 26 + Draw.Measure(time, 72, true) + 22;
        if (Timing) { c.Label($"Timer  {TimeSpan.FromSeconds(Math.Ceiling(e!.TimerLeft)):h\\:mm\\:ss}", x, 452, 26, Draw.Accent, true); return; }
        c.Label(now.ToString("dddd, MMMM d"), x, 424, 20, Draw.Text, max: 600 - x); if (d.Sky is { } s) c.Label($"{Local.Degrees(s.Now)}  {WeatherArt.Name(s.Code, s.Day)}", x, 452, 20, Draw.Text, max: 600 - x);
        if (Offer is not null) TakeOver(c, Offered);
    }
    void Markets(SKCanvas c)
    {
        var w = d.Watch; int n = Math.Min(4, w.Count); if (n == 0) return; float wide = (776 - 12 * (n - 1)) / (float)n; var now = DateTimeOffset.Now;
        for (int i = 0; i < n; i++)
        {
            var q = w[i]; var r = SKRect.Create(12 + i * (wide + 12), 226, wide, 164); var phase = q.Phase(now); bool pre = phase == Trading.Pre && q.Extended is not null; double change = pre ? q.ExtendedPercent : q.ChangePercent;
            c.Box(r, Draw.Panel, 16); c.Label(q.Name, r.Left + 16, r.Top + 32, 20, Draw.Dim, true, max: wide - 32);
            c.Label(q.Short(pre ? q.Extended!.Value : q.Price), r.Left + 16, r.Top + 66, 28, Draw.Text, true, max: wide - 32);
            c.Label(Chart.Percent(change), r.Left + 16, r.Top + 92, 19, Chart.Tone(change), true); string note = pre ? "early" : phase == Trading.Closed ? "closed" : phase == Trading.After ? "after hours" : "";
            if (wide - 32 - Draw.Measure(Chart.Percent(change), 19, true) > Draw.Measure(note, 14, false) + 8) c.Label(note, r.Right - 16, r.Top + 91, 14, Draw.Dim, false, SKTextAlign.Right);
            Chart.Mini(c, q, new SKRect(r.Left + 16, r.Top + 106, r.Right - 16, r.Bottom - 14), phase != Trading.Closed);
        }
    }
    /// The one spot on the screen saver that does more than wake it.
    public static readonly SKRect Offered = new(624, 408, 776, 464);
    public bool Takes(int x, int y) => Offer is not null && !Timing && Offered.Contains(x, y);
    public static void TakeOver(SKCanvas c, SKRect r) { c.Box(r, Ui.Draw.Accent, r.Height / 2); c.Glyph(Icons.Play, r.Left + 28, r.MidY, 20, Ui.Draw.OnAccent); c.Label("Watch here", r.Left + 46, r.MidY + 6, 18, Ui.Draw.OnAccent, true); }
    /// For someone who tapped the clock, instead of the bottom line.
    public static readonly SKRect Timers = new(24, 408, 164, 464), Lights = new(174, 408, 314, 464), Display = new(324, 408, 464, 464), Pictures = new(474, 408, 614, 464);
    void Buttons(SKCanvas c)
    {
        foreach (var (r, text) in new[] { (Timers, "Timers"), (Lights, "Lights"), (Display, "Display"), (Pictures, Config.Current.SaverPhotos ? "Clock" : "Photos") }) { c.Box(r, Ui.Draw.Raised, r.Height / 2); c.Label(text, r.MidX, r.MidY + 7, 19, Ui.Draw.Text, true, SKTextAlign.Center); } if (Offer is not null) TakeOver(c, Offered);
    }
    void Line(SKCanvas c, Track? track)
    {
        if (Timing) { c.Label($"Timer  {TimeSpan.FromSeconds(Math.Ceiling(e!.TimerLeft)):h\\:mm\\:ss}", 400, 444, 28, Draw.Accent, true, SKTextAlign.Center); return; }
        if (track is not { Playing: true } && Offer is { } title) track = new(title, "", true, null);
        if (track is { Playing: true } k)
        {
            float x = 28, end = 772; if (Offer is not null) { TakeOver(c, Offered); end = Offered.Left - 16; } if (k.Art is not null) { var r = new SKRect(24, 406, 82, 464); c.Save(); using var rr = new SKRoundRect(r, 8); c.ClipRoundRect(rr, antialias: true); c.AppIcon(k.Art, k.Title, r, Draw.Accent); c.Restore(); x = 98; }
            c.Label(k.Title, x, k.Artist == "" ? 442 : 431, 21, Draw.Text, true, max: end - x); c.Label(k.Artist, x, 457, 17, Draw.Dim, max: end - x); return;
        }
        var n = d.News; if (n.Count == 0) return; var h = n[headline % Math.Min(12, n.Count)];
        c.Wrapped(h.Title, 28, 432, 20, Draw.Text, 590, 2, 26); c.Label(NewsView.Ago(h.Published), 772, 432, 16, Draw.Dim, false, SKTextAlign.Right); c.Label(h.Source, 772, 457, 15, Draw.Dim, false, SKTextAlign.Right, 140);
    }
}

/// Weather as a word and a small drawing, from the WMO code.
static class WeatherArt
{
    static readonly SKColor sun = new(0xFF, 0xC4, 0x4D), moon = new(0xE4, 0xE0, 0xD4), cloud = new(0xB6, 0xBE, 0xCA), heavy = new(0x86, 0x90, 0x9E), rain = new(0x6C, 0xB6, 0xFF);
    public static bool Snow(int code) => code is >= 71 and <= 77 or 85 or 86;
    public static string Name(int code, bool day) => code switch
    {
        0 => day ? "Sunny" : "Clear", 1 => day ? "Mostly sunny" : "Mostly clear", 2 => "Partly cloudy", 3 => "Cloudy", 45 or 48 => "Fog", >= 51 and <= 55 => "Drizzle", 56 or 57 or 66 or 67 => "Freezing rain", 61 => "Light rain", 63 => "Rain", 65 => "Heavy rain",
        71 => "Light snow", 73 or 77 => "Snow", 75 => "Heavy snow", 80 or 81 => "Showers", 82 => "Heavy showers", 85 or 86 => "Snow showers", >= 95 => "Thunderstorm", _ => ""
    };
    /// Fits a circle of radius r around x, y.
    public static void Draw(SKCanvas c, int code, bool day, float x, float y, float r)
    {
        if (code is 0 or 1) { Light(c, day, x, y, r); return; } bool wet = code >= 51, low = wet || code is 45 or 48; float cy = low ? y - r * .18f : y + r * .12f;
        if (code == 2 || code is >= 80 and <= 86) Light(c, day, x + r * .42f, cy - r * .42f, r * .58f);
        float k = r * .92f; c.DrawCircle(x - k * .42f, cy + k * .12f, k * .36f, Ink(low || code == 3 ? heavy : cloud)); c.DrawCircle(x + k * .46f, cy + k * .14f, k * .34f, Ink(low || code == 3 ? heavy : cloud)); c.DrawCircle(x, cy - k * .12f, k * .5f, Ink(cloud)); c.DrawRoundRect(x - k * .78f, cy + k * .06f, k * 1.58f, k * .42f, k * .21f, k * .21f, Ink(cloud));
        float top = cy + k * .66f;
        if (code is 45 or 48) for (int i = 0; i < 2; i++) c.DrawRoundRect(x - k * (.7f - i * .2f), top + i * k * .24f, k * 1.2f, k * .1f, k * .05f, k * .05f, Ink(heavy));
        else if (Snow(code)) for (int i = 0; i < 3; i++) c.DrawCircle(x + (i - 1) * k * .46f, top + (i == 1 ? k * .26f : k * .04f), k * .09f, Ink(SKColors.White));
        else if (code >= 95) { using var bolt = new SKPath(); bolt.MoveTo(x + k * .12f, top - k * .16f); bolt.LineTo(x - k * .2f, top + k * .24f); bolt.LineTo(x, top + k * .24f); bolt.LineTo(x - k * .1f, top + k * .58f); bolt.LineTo(x + k * .26f, top + k * .1f); bolt.LineTo(x + k * .04f, top + k * .1f); bolt.Close(); c.DrawPath(bolt, Ink(sun)); }
        else if (wet) for (int i = 0; i < 3; i++) Stroke(c, x + (i - 1) * k * .46f + k * .06f, top, x + (i - 1) * k * .46f - k * .08f, top + k * (code < 60 ? .18f : .34f), k * .1f, rain);
    }
    static void Light(SKCanvas c, bool day, float x, float y, float r)
    {
        if (day) { c.DrawCircle(x, y, r * .5f, Ink(sun)); for (int i = 0; i < 8; i++) { float s = MathF.Sin(i * MathF.PI / 4), t = MathF.Cos(i * MathF.PI / 4); Stroke(c, x + s * r * .7f, y + t * r * .7f, x + s * r * .94f, y + t * r * .94f, r * .11f, sun); } return; }
        using var full = new SKPath(); using var bite = new SKPath(); full.AddCircle(x, y, r * .72f); bite.AddCircle(x + r * .36f, y - r * .22f, r * .6f); using var crescent = full.Op(bite, SKPathOp.Difference); c.DrawPath(crescent, Ink(moon));
    }
    static SKPaint Ink(SKColor c) => Ui.Draw.Fill(c);
    static void Stroke(SKCanvas c, float x0, float y0, float x1, float y1, float wide, SKColor col) { var s = Ink(col); s.Style = SKPaintStyle.Stroke; s.StrokeWidth = wide; s.StrokeCap = SKStrokeCap.Round; c.DrawLine(x0, y0, x1, y1, s); s.StrokeCap = SKStrokeCap.Butt; }
}
