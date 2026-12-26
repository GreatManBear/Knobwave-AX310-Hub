using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// The quick panel, one tap on the clock away: time, what is playing, brightness, timers and the things used most. When the deck is left alone it is
/// the screen saver instead (see Saver). Then the first touch only wakes it, and a locked PC shows nothing but the time.
sealed class ClockPage(Engine e) : Page(e)
{
    public override string Name => "Clock"; public override bool FullScreen => true;
    public bool Idle, Locked; double mediaAt; Track? track; int lastSecond = -1; readonly Saver saver = new(e.Data, e); readonly Photos photos = new(e); public Photos Photos => photos; bool feeding, sliding;
    /// It covers the deck by itself: nobody opened it.
    public bool Resting => Idle || Locked;
    static readonly int[] minutes = [5, 15, 25, 60];
    public override void Enter() { mediaAt = 0; sliding = false; }
    public override void Leave() { photos.Run(false); if (feeding) E.Data.Wanted = E.Data.Passing = feeding = false; }
    public override int WaitMs => Math.Min(E.TimerEnds > 0 ? 200 : 3000, photos.WaitMs);
    /// An animation keeps moving on a dimmed deck, only slower.
    public override bool Film => photos.Moves; public override double Rest => photos.Moves ? 1 / 15.0 : base.Rest;
    bool Saving => Idle && !Locked;
    public override bool Tick()
    {
        if (!Locked && Engine.Now - mediaAt > 2.9) { mediaAt = Engine.Now; _ = Media.Current().ContinueWith(t => { if (t.Status == TaskStatus.RanToCompletion && t.Result?.Title != track?.Title | t.Result?.Playing != track?.Playing) E.Post(() => { track = t.Result; E.Redraw(); }); }); }
        bool feed = Resting && E.Shade != Shade.Dark; if (feed != feeding) { E.Data.Passing = feed; E.Data.Wanted = feeding = feed; } // prices and headlines, but not for a dark screen
        photos.Run(feed && !Locked && Config.Current.SaverPhotos); if (photos.Tick()) return true;
        if (Resting && saver.Tick()) return true;
        int left = (int)E.TimerLeft; if (E.TimerEnds > 0 && left != lastSecond) { lastSecond = left; return true; }
        return false;
    }

    // From top to bottom: the time, what plays, brightness, timers, buttons.
    static readonly SKRect Shut = new(716, 12, 788, 76), Player = new(12, 92, 788, 196), Offered = new(400, 120, 552, 168), Bright = new(12, 208, 788, 268), Bar = new(72, 230, 700, 246);
    static SKRect Timer(int i) => SKRect.Create(12 + i * 196, 280, 188, 60); static readonly SKRect Cancel = new(12, 280, 788, 340);
    static SKRect Tile(int i) => SKRect.Create(12 + i * 111.8f, 352, 105, 116);
    List<(string Glyph, string Name, bool On, Action Do)> Tiles()
    {
        bool mute = E.Audio.State.Mic is { Muted: true }; var g = Config.Current;
        return [(mute ? Icons.MicOff : Icons.Mic, mute ? "Mic is off" : "Mic is on", mute, () => Actions.Run(E, "mutemic")), (Icons.Volume, "Output", false, () => Actions.Run(E, "output")), (Icons.Bulb, "Lights", false, E.OpenLights), (Icons.Tv, "Display", false, E.OpenDisplay),
            (Icons.Apps, "Tabs", false, () => E.OpenTabs()), ("\uEB9F", "Photos", g.SaverPhotos, Switch), (Icons.Moon, "Saver", false, E.Save)];
    }
    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); if (Saving) { if (photos.Any) { photos.Paint(c); saver.Over(c); } else saver.Paint(c, track); return; }
        if (Locked) { saver.Paint(c, null, true); return; }
        var now = DateTime.Now; string time = Local.BigClock(now); c.Label(time, 20, 68, 60, Draw.Text, true); float x = 20 + Draw.Measure(time, 60, true) + 20; c.Label(now.ToString("dddd, MMMM d"), x, 42, 20, Draw.Text, max: 700 - x);
        if (E.Data.Sky is { } s) c.Label($"{Local.Degrees(s.Now)}  {WeatherArt.Name(s.Code, s.Day)}", x, 68, 18, Draw.Dim, max: 700 - x); c.Box(Shut, Draw.Raised); c.Glyph(Icons.Close, Shut.MidX, Shut.MidY, 22, Draw.Text);

        c.Box(Player, Draw.Panel);
        if (track is { } k)
        {
            var art = SKRect.Create(24, 104, 80, 80); if (k.Art is not null) { c.Save(); using var rr = new SKRoundRect(art, 8); c.ClipRoundRect(rr, antialias: true); c.AppIcon(k.Art, k.Title, art, Draw.Accent); c.Restore(); }
            float left = k.Art is null ? 32 : 120, end = 560; if (E.Offer is not null) { Saver.TakeOver(c, Offered); end = Offered.Left - 12; } c.Label(k.Title, left, k.Artist == "" ? 151 : 140, 21, Draw.Text, true, max: end - left); c.Label(k.Artist, left, 168, 17, Draw.Dim, max: end - left);
        }
        else { c.Label("Nothing is playing", 32, 150, 19, Draw.Dim, max: 350); if (E.Offer is not null) Saver.TakeOver(c, Offered); }
        var ink = track is null ? Draw.Dim : Draw.Text; c.Glyph(Icons.Previous, 604, 144, 26, ink); c.DrawCircle(672, 144, 32, Draw.Fill(track is null ? Draw.Raised : Draw.Accent)); c.Glyph(track is { Playing: true } ? Icons.Pause : Icons.Play, 672, 144, 26, track is null ? Draw.Dim : Draw.OnAccent); c.Glyph(Icons.Skip, 740, 144, 26, ink);

        int b = Config.Current.ScreenBrightness; c.Box(Bright, Draw.Panel); c.Glyph("\uE706", 42, 238, 24, Draw.Accent); c.Box(Bar, Draw.Line, 8); float at = Bar.Left + Bar.Width * (b - 25) / 75f; c.Box(new SKRect(Bar.Left, Bar.Top, Math.Max(at, Bar.Left + 16), Bar.Bottom), Draw.Accent, 8); c.DrawCircle(at, Bar.MidY, 15, Draw.Fill(Draw.Text)); c.Label($"{b}%", 772, 245, 19, Draw.Text, true, SKTextAlign.Right);

        if (E.TimerEnds > 0) { c.Box(Cancel, Draw.Accent); c.Label($"{TimeSpan.FromSeconds(Math.Ceiling(E.TimerLeft)):h\\:mm\\:ss}   tap to cancel", Cancel.MidX, Cancel.MidY + 8, 22, Draw.OnAccent, true, SKTextAlign.Center); }
        else for (int i = 0; i < 4; i++) { var r = Timer(i); c.Box(r, Draw.Raised); c.Glyph("\uE916", r.Left + 48, r.MidY, 20, Draw.Accent); c.Label($"{minutes[i]} min", r.Left + 72, r.MidY + 7, 19, Draw.Text, true); }
        var tiles = Tiles(); for (int i = 0; i < tiles.Count; i++) { var r = Tile(i); var (glyph, name, on, _) = tiles[i]; c.Box(r, on ? Draw.Accent : Draw.Raised); c.Glyph(glyph, r.MidX, r.Top + 46, 32, on ? Draw.OnAccent : Draw.Accent); c.Label(name, r.MidX, r.Bottom - 17, 16, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 8); }
    }
    void Switch()
    {
        var g = Config.Current; g.SaverPhotos = !g.SaverPhotos; Config.Save(); if (!g.SaverPhotos) { E.Toast("Screen saver: clock"); return; }
        try { Directory.CreateDirectory(Photos.Folder); if (!Photos.Has) E.Toast("Add photos to " + Photos.FolderName, 6); else E.Toast("Screen saver: photos"); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { E.Toast("The photo folder cannot be opened", 4); }
    }
    public override void Touch(TouchEvent t)
    {
        if (!Resting && (sliding || t.Phase == TouchPhase.Down && Bright.Contains(t.X, t.Y)))
        {
            sliding = t.Phase != TouchPhase.Up; if (!sliding) { Config.Save(); return; }
            int v = 25 + (int)Math.Round(Math.Clamp((t.X - Bar.Left) / Bar.Width, 0, 1) * 15) * 5; if (v != Config.Current.ScreenBrightness) { Config.Current.ScreenBrightness = v; E.Brightness(); E.Redraw(); } return;
        }
        if (t.Phase != TouchPhase.Down) return; E.Redraw();
        if (Resting) { if (Saving && saver.Takes(t.X, t.Y)) E.TakeOver(); else if (!Locked) E.Back(); return; }
        if (Shut.Contains(t.X, t.Y) || t.Y < 88 && t.X > 700) E.Back();
        else if (Player.Contains(t.X, t.Y)) { if (E.Offer is not null && Offered.Contains(t.X, t.Y)) E.TakeOver(); else if (t.X > 570) { if (t.X < 638) Media.Previous(); else if (t.X < 706) Media.PlayPause(); else Media.Next(); mediaAt = Engine.Now - 2.4; } }
        else if (Cancel.Contains(t.X, t.Y)) { if (E.TimerEnds > 0) E.StartTimer(0); else for (int i = 0; i < 4; i++) if (Timer(i).Contains(t.X, t.Y)) E.StartTimer(minutes[i] * 60); }
        else { var tiles = Tiles(); for (int i = 0; i < tiles.Count; i++) if (Tile(i).Contains(t.X, t.Y)) { tiles[i].Do(); return; } }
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
