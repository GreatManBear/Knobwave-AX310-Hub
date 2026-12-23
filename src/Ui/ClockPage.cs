using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Big clock with what is playing and quick timers. Opened from the header clock, and shown when the deck is left alone
/// or the PC is locked. Then the first touch only wakes it, and a locked PC shows nothing but the time.
sealed class ClockPage(Engine e) : Page(e)
{
    public override string Name => "Clock"; public override bool FullScreen => true;
    public bool Idle, Locked; double mediaAt; Track? track; int lastSecond = -1;
    static readonly int[] minutes = [5, 15, 25, 60];
    public override void Enter() { mediaAt = 0; }
    public override int WaitMs => E.TimerEnds > 0 ? 200 : 3000;
    public override bool Tick()
    {
        if (!Locked && Engine.Now - mediaAt > 2.9) { mediaAt = Engine.Now; _ = Media.Current().ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result?.Title != track?.Title | t.Result?.Playing != track?.Playing) E.Post(() => { track = t.Result; E.Redraw(); }); }); }
        int left = (int)E.TimerLeft; if (E.TimerEnds > 0 && left != lastSecond) { lastSecond = left; return true; }
        return false;
    }
    static SKRect Timer(int i) => SKRect.Create(24 + i * 100, 404, 92, 56);

    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg);
        var now = DateTime.Now; bool media = !Locked && track is not null; float y = Locked ? 270 : 180;
        c.Label(Local.BigClock(now), 400, y, 150, Draw.Text, true, SKTextAlign.Center);
        c.Label(now.ToString("dddd, MMMM d") + (E.Data.Temperature is { } t ? "   " + Local.Degrees(t) : ""), 400, y + 48, 26, Draw.Dim, false, SKTextAlign.Center);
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
    public override void Touch(TouchEvent t)
    {
        if (t.Phase != TouchPhase.Down) return; E.Redraw();
        if (Idle || Locked) { if (!Locked) E.Back(); return; }
        if (track is not null && t.Y is > 260 and < 372 && t.X > 575) { if (t.X < 640) Media.Previous(); else if (t.X < 712) Media.PlayPause(); else Media.Next(); mediaAt = Engine.Now - 2.4; }
        else if (t.Y > 396) { if (t.X > 610) E.Back(); else if (t.X > 430) E.OpenLights(); else if (E.TimerEnds > 0) E.StartTimer(0); else E.StartTimer(minutes[Math.Clamp((t.X - 24) / 100, 0, 3)] * 60); }
    }
}
static class Themes
{
    public static readonly (string Name, SKColor Colour, SKColor Led)[] All = [("Amber", new(0xFF, 0xB4, 0x54), new(0xFF, 0x80, 0x10)), ("Coral", new(0xFF, 0x8A, 0x7A), new(0xFF, 0x30, 0x18)), ("Mint", new(0x6B, 0xDB, 0xA6), new(0x00, 0xFF, 0x60)),
        ("Ice", new(0x7C, 0xC8, 0xFF), new(0x00, 0x80, 0xFF)), ("Violet", new(0xB9, 0xA2, 0xFF), new(0x70, 0x20, 0xFF)), ("Paper", new(0xEE, 0xE8, 0xDC), new(0xFF, 0xC8, 0x90))];
    public static (string Name, SKColor Colour, SKColor Led) Current => All.FirstOrDefault(t => t.Name.Equals(Config.Current.Theme, StringComparison.OrdinalIgnoreCase), All[0]);
}
