using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Big clock with what is playing and quick timers, opened from the header clock. When the deck is left alone it is the screen
/// saver instead (see Saver). Then the first touch only wakes it, and a locked PC shows nothing but the time.
sealed class ClockPage(Engine e) : Page(e)
{
    public override string Name => "Clock"; public override bool FullScreen => true;
    public bool Idle, Locked, Asked; double mediaAt; Track? track; int lastSecond = -1; readonly Saver saver = new(e.Data, e); readonly Photos photos = new(e); public Photos Photos => photos; bool feeding;
    static readonly int[] minutes = [5, 15, 25, 60];
    public override void Enter() { mediaAt = 0; }
    public override void Leave() { photos.Run(false); if (feeding) E.Data.Wanted = E.Data.Passing = feeding = false; }
    public override int WaitMs => Math.Min(E.TimerEnds > 0 ? 200 : 3000, photos.WaitMs);
    /// An animation keeps moving on a dimmed deck, only slower.
    public override bool Film => photos.Moves; public override double Rest => photos.Moves ? 1 / 15.0 : base.Rest;
    bool Saving => Idle && !Locked;
    public override bool Tick()
    {
        if (!Locked && Engine.Now - mediaAt > 2.9) { mediaAt = Engine.Now; _ = Media.Current().ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result?.Title != track?.Title | t.Result?.Playing != track?.Playing) E.Post(() => { track = t.Result; E.Redraw(); }); }); }
        bool feed = (Saving || Locked) && E.Shade != Shade.Dark; if (feed != feeding) { E.Data.Passing = feed; E.Data.Wanted = feeding = feed; } // prices and headlines, but not for a dark screen
        photos.Run(feed && !Locked && Config.Current.SaverPhotos); if (photos.Tick()) return true;
        if ((Saving || Locked) && saver.Tick()) return true;
        int left = (int)E.TimerLeft; if (E.TimerEnds > 0 && left != lastSecond) { lastSecond = left; return true; }
        return false;
    }
    static readonly SKRect Offered = new(420, 292, 570, 340);
    static SKRect Timer(int i) => SKRect.Create(24 + i * 100, 404, 92, 56);

    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); if (Saving) { if (photos.Any) { photos.Paint(c); saver.Over(c, Asked); } else saver.Paint(c, track, Asked); return; }
        if (Locked) { saver.Paint(c, null, false, true); return; }
        var now = DateTime.Now; bool media = track is not null; const float y = 180;
        c.Label(Local.BigClock(now), 400, y, 150, Draw.Text, true, SKTextAlign.Center);
        c.Label(now.ToString("dddd, MMMM d") + (E.Data.Temperature is { } t ? "   " + Local.Degrees(t) : ""), 400, y + 48, 26, Draw.Dim, false, SKTextAlign.Center);
        if (media)
        {
            var k = track!; c.Box(new SKRect(24, 260, 776, 372), Draw.Panel, 16); if (k.Art is not null) { c.Save(); using var rr = new SKRoundRect(new SKRect(36, 272, 124, 360), 8); c.ClipRoundRect(rr, antialias: true); c.AppIcon(k.Art, k.Title, new SKRect(36, 272, 124, 360), Draw.Accent); c.Restore(); }
            float x = k.Art is null ? 48 : 144; float end = 570; if (E.Offer is not null) { Saver.TakeOver(c, Offered); end = Offered.Left - 12; } c.Label(k.Title, x, 310, 22, Draw.Text, true, max: end - x); c.Label(k.Artist, x, 340, 18, Draw.Dim, max: end - x);
            c.Glyph(Icons.Previous, 610, 316, 26, Draw.Text); c.DrawCircle(676, 316, 32, Draw.Fill(Draw.Accent)); c.Glyph(k.Playing ? Icons.Pause : Icons.Play, 676, 316, 26, Draw.OnAccent); c.Glyph(Icons.Skip, 742, 316, 26, Draw.Text);
        }
        if (E.TimerEnds > 0) { c.Box(new SKRect(24, 404, 416, 460), Draw.Accent); c.Label($"{TimeSpan.FromSeconds(Math.Ceiling(E.TimerLeft)):h\\:mm\\:ss}   tap to cancel", 220, 440, 22, Draw.OnAccent, true, SKTextAlign.Center); }
        else for (int i = 0; i < 4; i++) { var r = Timer(i); c.Box(r, Draw.Raised); c.Label($"{minutes[i]} min", r.MidX, r.MidY + 7, 18, Draw.Text, true, SKTextAlign.Center); }
        string[] b = ["Lights", "Display", "Close"]; for (int i = 0; i < 3; i++) { var r = SKRect.Create(440 + i * 115, 404, 106, 56); c.Box(r, Draw.Raised); c.Label(b[i], r.MidX, 439, 18, Draw.Text, true, SKTextAlign.Center); }
    }
    void Switch()
    {
        var g = Config.Current; g.SaverPhotos = !g.SaverPhotos; Config.Save(); if (!g.SaverPhotos) return;
        try { Directory.CreateDirectory(Photos.Folder); if (!Photos.Has) E.Toast("Add photos to " + Photos.FolderName, 6); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { E.Toast("The photo folder cannot be opened", 4); }
    }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase != TouchPhase.Down) return; E.Redraw();
        if (Idle || Locked) { if (Saving && saver.Takes(t.X, t.Y)) E.TakeOver(); else if (Saving && Asked && Saver.Timers.Contains(t.X, t.Y)) Idle = Asked = false; else if (Saving && Asked && Saver.Lights.Contains(t.X, t.Y)) E.OpenLights(); else if (Saving && Asked && Saver.Display.Contains(t.X, t.Y)) E.OpenDisplay(); else if (Saving && Asked && E.TimerEnds <= 0 && Saver.Pictures.Contains(t.X, t.Y)) Switch(); else if (!Locked) E.Back(); return; }
        if (track is not null && E.Offer is not null && Offered.Contains(t.X, t.Y)) E.TakeOver();
        else if (track is not null && t.Y is > 260 and < 372 && t.X > 575) { if (t.X < 640) Media.Previous(); else if (t.X < 712) Media.PlayPause(); else Media.Next(); mediaAt = Engine.Now - 2.4; }
        else if (t.Y > 396) { if (t.X > 668) E.Back(); else if (t.X > 550) E.OpenDisplay(); else if (t.X > 430) E.OpenLights(); else if (E.TimerEnds > 0) E.StartTimer(0); else E.StartTimer(minutes[Math.Clamp((t.X - 24) / 100, 0, 3)] * 60); }
    }
}
static class Themes
{
    public static readonly (string Name, SKColor Colour, SKColor Led)[] All = [("Amber", new(0xFF, 0xB4, 0x54), new(0xFF, 0x80, 0x10)), ("Coral", new(0xFF, 0x8A, 0x7A), new(0xFF, 0x30, 0x18)), ("Mint", new(0x6B, 0xDB, 0xA6), new(0x00, 0xFF, 0x60)),
        ("Ice", new(0x7C, 0xC8, 0xFF), new(0x00, 0x80, 0xFF)), ("Violet", new(0xB9, 0xA2, 0xFF), new(0x70, 0x20, 0xFF)), ("Paper", new(0xEE, 0xE8, 0xDC), new(0xFF, 0xC8, 0x90))];
    public static (string Name, SKColor Colour, SKColor Led) Current => All.FirstOrDefault(t => t.Name.Equals(Config.Current.Theme, StringComparison.OrdinalIgnoreCase), All[0]);
    /// The colour the rings start in. Black for none.
    public static SKColor Start => Config.Current.StartLights ? Ring : SKColors.Black; public static SKColor Ring => SKColor.TryParse(Config.Current.RingColour, out var c) ? c : Current.Led;
}
