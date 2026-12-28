using SkiaSharp;
namespace Knobwave.Ui;

static class Draw
{
    public static readonly SKColor Bg = new(0x12, 0x14, 0x17), Panel = new(0x1D, 0x20, 0x25), Raised = new(0x2B, 0x2F, 0x36), Line = new(0x34, 0x39, 0x42),
        Text = new(0xF2, 0xEE, 0xE6), Dim = new(0x9A, 0xA1, 0xAC), Up = new(0x5F, 0xD3, 0x8D), Down = new(0xFF, 0x7A, 0x70);
    /// The theme colour, and text that sits on it.
    public static SKColor Accent => Themes.Current.Colour; public static readonly SKColor OnAccent = new(0x16, 0x14, 0x12);
    static readonly SKTypeface regular = SKTypeface.FromFamilyName("Segoe UI"), semi = SKTypeface.FromFamilyName("Segoe UI Semibold"), icons = SKTypeface.FromFamilyName("Segoe Fluent Icons");
    /// Pictures are drawn on more than one thread at the start (the page, and what the deck shows when the PC is off), so each has its own.
    [ThreadStatic] static Dictionary<(int, float), SKFont>? mine; [ThreadStatic] static SKPaint? brush;

    static SKFont Font(int kind, float size)
    {
        var fonts = mine ??= []; if (!fonts.TryGetValue((kind, size), out var f)) fonts[(kind, size)] = f = new SKFont(kind switch { 0 => regular, 1 => semi, _ => icons }, size) { Edging = SKFontEdging.Antialias, Subpixel = true };
        return f;
    }
    public static SKPaint Fill(SKColor c) { var paint = brush ??= new() { IsAntialias = true }; paint.Color = c; paint.Style = SKPaintStyle.Fill; paint.Shader = null; return paint; }
    public static void Label(this SKCanvas c, string s, float x, float y, float size, SKColor col, bool bold = false, SKTextAlign align = SKTextAlign.Left, float max = 0)
    {
        var f = Font(bold ? 1 : 0, size); if (max > 0) s = Fit(s, f, max);
        c.DrawText(s, x, y, align, f, Fill(col));
    }
    public static float Measure(string s, float size, bool bold) => Font(bold ? 1 : 0, size).MeasureText(s);
    static string Fit(string s, SKFont f, float max)
    {
        if (f.MeasureText(s) <= max) return s;
        int lo = 0, hi = s.Length; while (lo < hi) { int m = (lo + hi + 1) / 2; if (f.MeasureText(s[..m].TrimEnd() + "…") <= max) lo = m; else hi = m - 1; }
        return s[..lo].TrimEnd() + "…";
    }
    /// Draws wrapped text, at most `lines` lines, returns the y after the last one.
    public static float Wrapped(this SKCanvas c, string s, float x, float y, float size, SKColor col, float max, int lines, float lead, bool bold = false)
    {
        var f = Font(bold ? 1 : 0, size); var words = s.Split(' ', StringSplitOptions.RemoveEmptyEntries); int i = 0;
        for (int n = 0; n < lines && i < words.Length; n++, y += lead)
        {
            string line = words[i++];
            if (n == lines - 1) line = Fit(string.Join(' ', words[(i - 1)..]), f, max);
            else { while (i < words.Length && f.MeasureText(line + " " + words[i]) <= max) line += " " + words[i++]; line = Fit(line, f, max); }
            c.DrawText(line, x, y, SKTextAlign.Left, f, Fill(col));
        }
        return y;
    }
    public static void Glyph(this SKCanvas c, string g, float cx, float cy, float size, SKColor col) => c.DrawText(g, cx, cy + size / 2, SKTextAlign.Center, Font(2, size), Fill(col));
    public static void Box(this SKCanvas c, SKRect r, SKColor col, float radius = 12) => c.DrawRoundRect(r, radius, radius, Fill(col));
    public static void AppIcon(this SKCanvas c, SKImage? img, string name, SKRect r, SKColor col)
    {
        if (img is not null) { c.DrawImage(img, r, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), Fill(SKColors.White)); return; }
        c.Box(r, Raised, 10); c.Label(name.Length > 0 ? name[..1].ToUpperInvariant() : "?", r.MidX, r.MidY + r.Height * .2f, r.Height * .55f, col, true, SKTextAlign.Center);
    }
    static readonly byte[] order = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
    [ThreadStatic] static SKPaint? grain; public static bool Grainy => Config.Current.SmoothShades;
    /// Laid over a shade: up to 7 of 255 brighter in a fine fixed pattern. The deck keeps every 4th or 8th step of a colour, and this way the eye sees the steps between.
    /// Weaker, or in the three colours apart, the JPEG would lose most of it.
    public static SKPaint Grain
    {
        get
        {
            if (grain is not null) return grain; using var b = new SKBitmap(4, 4, SKColorType.Bgra8888, SKAlphaType.Opaque); for (int i = 0; i < 16; i++) { byte v = (byte)(order[i] / 2); b.SetPixel(i % 4, i / 4, new(v, v, v)); }
            using var tile = SKShader.CreateBitmap(b, SKShaderTileMode.Repeat, SKShaderTileMode.Repeat); return grain = new() { Shader = tile, BlendMode = SKBlendMode.Plus };
        }
    }
    public static void Spark(this SKCanvas c, float[] v, SKRect r, SKColor col, float? min = null, float? max = null)
    {
        if (v.Length < 2) return; float lo = min ?? v.Min(), hi = max ?? v.Max(); if (hi - lo < 1e-9f) hi = lo + 1;
        using var b = new SKPathBuilderShim(); for (int i = 0; i < v.Length; i++) b.To(r.Left + r.Width * i / (v.Length - 1), r.Bottom - (v[i] - lo) / (hi - lo) * r.Height);
        using (var area = new SKPath(b.Path))
        {
            area.LineTo(r.Right, r.Bottom); area.LineTo(r.Left, r.Bottom); area.Close();
            using var fade = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom), [col.WithAlpha(0x50), col.WithAlpha(0)], SKShaderTileMode.Clamp); var f = Fill(col.WithAlpha(255)); f.Shader = fade; c.DrawPath(area, f); if (Grainy) c.DrawPath(area, Grain);
        }
        var p = Fill(col); p.Style = SKPaintStyle.Stroke; p.StrokeWidth = 2; p.StrokeJoin = SKStrokeJoin.Round; c.DrawPath(b.Path, p);
    }
    sealed class SKPathBuilderShim : IDisposable
    {
        public readonly SKPath Path = new(); bool started;
        public void To(float x, float y) { if (started) Path.LineTo(x, y); else { Path.MoveTo(x, y); started = true; } }
        public void Dispose() => Path.Dispose();
    }
}
static class Icons
{
    public const string Bell = "\uEA8F", MailBox = "\uE715", Reply = "\uE8BD", Play = "\uE768", Mute = "\uE74F", Volume = "\uE767", Mic = "\uE720", MicOff = "\uEC54", Home = "\uE80F", Camera = "\uE714", Back = "\uE72B", Link = "\uE71B", Full = "\uE740",
        Apps = "\uE71D", Window = "\uE737", Refresh = "\uE72C", Next = "\uE76C", Prev = "\uE76B", Fit = "\uE9A6", Globe = "\uE774", Close = "\uE711", Down = "\uE70D", Check = "\uE73E", Search = "\uE721", Pause = "\uE769", Skip = "\uE893", Captions = "\uE7F0", Keyboard = "\uE765", Pc = "\uE7F4", Lock = "\uE72E", More = "\uE712", Bulb = "\uEA80", Thermo = "\uE9CA", Unlock = "\uE785", PowerGlyph = "\uE7E8", Previous = "\uE892", View = "\uE7B3", Snip = "\uE7A8", Moon = "\uE708", Hide = "\uED1A", Delete = "\uE750", Speed = "\uEC4A", Card = "\uE8C7", Tv = "\uE7F4", Shield = "\uEA18", Robot = "\uE99A", Fan = "\uE9F5", Gauge = "\uE9D9", Add = "\uE710", Pin = "\uE718", Clean = "\uEA99", List = "\uE8FD";
}
