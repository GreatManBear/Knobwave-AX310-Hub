using AX310Hub.Deck;
using SkiaSharp;
namespace AX310Hub.Ui;

/// Big clock with what is playing and quick timers. Opened from the header clock, and shown when the deck is left alone
/// or the PC is locked. Then the first touch only wakes it, and a locked PC shows nothing but the time.
sealed class ClockPage(Engine e) : Page(e)
{
    public override string Name => "Clock"; public override bool FullScreen => true;
    public bool Idle, Locked; bool look; double mediaAt; Track? track; int lastSecond = -1;
    static readonly int[] minutes = [5, 15, 25, 60];
    public override void Enter() { look = false; mediaAt = 0; }
    public override int WaitMs => E.TimerEnds > 0 ? 200 : 3000;
    public override bool Tick()
    {
        if (!Locked && Engine.Now - mediaAt > 2.9) { mediaAt = Engine.Now; _ = Media.Current().ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result?.Title != track?.Title | t.Result?.Playing != track?.Playing) E.Post(() => { track = t.Result; E.Redraw(); }); }); }
        int left = (int)E.TimerLeft; if (E.TimerEnds > 0 && left != lastSecond) { lastSecond = left; return true; }
        return false;
    }
    static SKRect Look(int i) => SKRect.Create(24 + i * 126, 116, 118, 84);
    static SKRect Strip(int i) => SKRect.Create(24 + i * 126, 262, 118, 58);
    static readonly SKRect Dim = new(24, 392, 776, 416);
    static SKRect Timer(int i) => SKRect.Create(24 + i * 100, 404, 92, 56);

    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); if (look) { PaintLook(c); return; }
        var now = DateTime.Now; bool media = !Locked && track is not null; float y = Locked ? 270 : 180;
        c.Label(now.ToString("h:mm"), 400, y, 150, Draw.Text, true, SKTextAlign.Center);
        c.Label(now.ToString("dddd, MMMM d") + (E.Data.Temperature is { } t ? $"   {t:0}°" : ""), 400, y + 48, 26, Draw.Dim, false, SKTextAlign.Center);
        if (Locked) return;
        if (media)
        {
            var k = track!; c.Box(new SKRect(24, 260, 776, 372), Draw.Panel, 16); if (k.Art is not null) { c.Save(); using var rr = new SKRoundRect(new SKRect(36, 272, 124, 360), 8); c.ClipRoundRect(rr, antialias: true); c.AppIcon(k.Art, k.Title, new SKRect(36, 272, 124, 360), Draw.Accent); c.Restore(); }
            float x = k.Art is null ? 48 : 144; c.Label(k.Title, x, 310, 22, Draw.Text, true, max: 570 - x); c.Label(k.Artist, x, 340, 18, Draw.Dim, max: 570 - x);
            c.Glyph(Icons.Previous, 610, 316, 26, Draw.Text); c.DrawCircle(676, 316, 32, Draw.Fill(Draw.Accent)); c.Glyph(k.Playing ? Icons.Pause : Icons.Play, 676, 316, 26, Draw.OnAccent); c.Glyph(Icons.Skip, 742, 316, 26, Draw.Text);
        }
        if (Idle) return;
        if (E.TimerEnds > 0) { c.Box(new SKRect(24, 404, 416, 460), Draw.Accent); c.Label($"{TimeSpan.FromSeconds(Math.Ceiling(E.TimerLeft)):h\\:mm\\:ss}   tap to cancel", 220, 440, 22, Draw.OnAccent, true, SKTextAlign.Center); }
        else for (int i = 0; i < 4; i++) { var r = Timer(i); c.Box(r, Draw.Raised); c.Label($"{minutes[i]} min", r.MidX, r.MidY + 7, 18, Draw.Text, true, SKTextAlign.Center); }
        c.Box(new SKRect(440, 404, 600, 460), Draw.Raised); c.Label("Lights", 520, 439, 18, Draw.Text, true, SKTextAlign.Center); c.Box(new SKRect(616, 404, 776, 460), Draw.Raised); c.Label("Close", 696, 439, 18, Draw.Text, true, SKTextAlign.Center);
    }
    void PaintLook(SKCanvas c)
    {
        var g = Config.Current; c.Label("Colour", 24, 92, 19, Draw.Dim, true); c.Glyph(Icons.Close, 756, 40, 24, Draw.Text); c.Label("Lights and colours", 24, 48, 26, Draw.Text, true);
        for (int i = 0; i < Themes.All.Length; i++) { var th = Themes.All[i]; var r = Look(i); c.Box(r, th.Colour); if (th.Name == g.Theme) c.Glyph(Icons.Check, r.MidX, r.MidY - 10, 24, Draw.OnAccent); c.Label(th.Name, r.MidX, r.Bottom - 12, 16, Draw.OnAccent, true, SKTextAlign.Center); }
        c.Label("Light strip", 24, 246, 19, Draw.Dim, true); for (int i = 0; i < Themes.Strips.Length; i++) { var r = Strip(i); bool on = Themes.Strips[i] == g.LightStrip; c.Box(r, on ? Draw.Accent : Draw.Raised); c.Label(Themes.Strips[i], r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        c.Label("Screen brightness", 24, 366, 19, Draw.Dim, true); c.Label($"{g.ScreenBrightness}%", 776, 366, 19, Draw.Text, true, SKTextAlign.Right); c.Box(Dim, Draw.Raised, 12); c.Box(new SKRect(Dim.Left, Dim.Top, Dim.Left + Dim.Width * (g.ScreenBrightness - 25) / 75f + 4, Dim.Bottom), Draw.Accent, 12);
        c.Label(Config.Current.LightStrip == "Windows" ? "Follows Dynamic Lighting in Windows Settings. Red while your mic is muted" : "The strip turns red while your mic is muted", 24, 454, 17, Draw.Dim);
    }
    bool dimming;
    public override void Touch(TouchEvent t)
    {
        if (look && (dimming || t.Phase == TouchPhase.Down && t.Y is > 376 and < 432))
        {
            dimming = t.Phase != TouchPhase.Up; int v = (int)Math.Clamp(25 + (t.X - Dim.Left) / Dim.Width * 75, 25, 100); if (v != Config.Current.ScreenBrightness) { Config.Current.ScreenBrightness = v; E.Deck.Send(Protocol.Display((byte)v)); E.Redraw(); }
            if (!dimming) Config.Save(); return;
        }
        if (t.Phase != TouchPhase.Down) return; E.Redraw();
        if (Idle || Locked) { if (!Locked) E.Back(); return; }
        if (look)
        {
            if (t.X > 700 && t.Y < 80) { look = false; return; }
            for (int i = 0; i < Themes.All.Length; i++) if (Look(i).Contains(t.X, t.Y)) { Config.Current.Theme = Themes.All[i].Name; Config.Save(); }
            for (int i = 0; i < Themes.Strips.Length; i++) if (Strip(i).Contains(t.X, t.Y)) { Config.Current.LightStrip = Themes.Strips[i]; Config.Save(); }
            E.Lights(); return;
        }
        if (track is not null && t.Y is > 260 and < 372 && t.X > 575) { if (t.X < 640) Media.Previous(); else if (t.X < 712) Media.PlayPause(); else Media.Next(); mediaAt = Engine.Now - 2.4; }
        else if (t.Y > 396) { if (t.X > 610) E.Back(); else if (t.X > 430) look = true; else if (E.TimerEnds > 0) E.StartTimer(0); else E.StartTimer(minutes[Math.Clamp((t.X - 24) / 100, 0, 3)] * 60); }
    }
}
static class Themes
{
    public static readonly (string Name, SKColor Colour, SKColor Led)[] All = [("Amber", new(0xFF, 0xB4, 0x54), new(0xFF, 0x80, 0x10)), ("Coral", new(0xFF, 0x8A, 0x7A), new(0xFF, 0x30, 0x18)), ("Mint", new(0x6B, 0xDB, 0xA6), new(0x00, 0xFF, 0x60)),
        ("Ice", new(0x7C, 0xC8, 0xFF), new(0x00, 0x80, 0xFF)), ("Violet", new(0xB9, 0xA2, 0xFF), new(0x70, 0x20, 0xFF)), ("Paper", new(0xEE, 0xE8, 0xDC), new(0xFF, 0xC8, 0x90))];
    public static readonly string[] Strips = ["Colour", "Pulse", "Rainbow", "Windows", "Off", "Leave as is"];
    public static (string Name, SKColor Colour, SKColor Led) Current => All.FirstOrDefault(t => t.Name.Equals(Config.Current.Theme, StringComparison.OrdinalIgnoreCase), All[0]);
}
