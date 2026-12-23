using System.Diagnostics;
using AX310Hub.Deck; using AX310Hub.Video;
using SkiaSharp;
namespace AX310Hub.Ui;

/// Video on the deck: the built-in player with its own touch controls, or any window on the PC.
sealed class VideoPage(Engine e) : Page(e)
{
    public override string Name => "Video";
    enum Mode { Pick, Search, Web, Mirror }
    Mode mode = Mode.Pick; WindowCapture? capture; int seen; bool overlay, fill, typing; double overlayAt, retryAt; nint target; string message = "", query = "", watching = "";
    List<PcWindow> windows = []; int scroll, scrollFrom; double listAt; readonly Keyboard keys = new();
    int downX, downY; double downAt, lastTap = -1, seekTo = -1; bool consumed, onKeys; int tapX;
    static readonly SKRect Bar = new(24, 350, 776, 358);

    public override bool FullScreen => mode is Mode.Web or Mode.Mirror;
    bool Player => mode == Mode.Web && E.Web.State is { Filled: true };
    public override void Enter() { listAt = 0; retryAt = 0; }
    public override void Leave() => StopCapture(); // the player keeps playing
    void StopCapture() { capture?.Dispose(); capture = null; seen = 0; }

    // New frames, player events and Chrome all wake the engine; only these need a timer.
    public override int WaitMs => mode == Mode.Pick ? 2500 : capture is null && FullScreen ? 300 : overlay ? 250 : 60000;

    public void Play(string url, double time) { E.Web.Open(WebPlayer.Normalise(url, time)); StartWeb(); overlay = false; }
    public void OpenCopied() => E.Web.CopiedLink(u => E.Post(() => { if (u is null) E.Toast("Copy a link on your PC first"); else Play(u, 0); }));
    void StartWeb() { if (mode == Mode.Mirror) StopCapture(); mode = Mode.Web; retryAt = 0; message = ""; typing = false; E.Redraw(); }

    public override bool Tick()
    {
        bool changed = false;
        if (mode is Mode.Pick or Mode.Search)
        {
            string now = E.Chrome.Now?.Title ?? ""; if (now != watching) { watching = now; changed = true; }
            if (mode == Mode.Pick && Engine.Now - listAt >= 2.4)
            {
                listAt = Engine.Now; var w = WindowList.Get();
                if (!w.Select(x => (x.Handle, x.Title)).SequenceEqual(windows.Select(x => (x.Handle, x.Title)))) { windows = w; changed = true; }
            }
            return changed;
        }
        var s = E.Web.State;
        if (mode == Mode.Web)
        {
            bool t = s is { Typing: true, Filled: false }; if (t != typing) { typing = t; keys.Reset(); changed = true; }
        }
        if (overlay) { changed = true; if (Engine.Now - overlayAt > 5 && !(Player && s!.Paused)) overlay = false; }
        if (capture is { Closed: true }) { StopCapture(); if (mode == Mode.Mirror) { ToPicker(); message = "That window was closed"; return true; } }
        if (capture is null && Engine.Now >= retryAt)
        {
            retryAt = Engine.Now + .4; nint h = mode == Mode.Web ? (E.Web.Ready ? E.Web.CaptureHandle : 0) : target;
            if (h != 0) try { capture = new WindowCapture(h, E.Wake); } catch (Exception ex) { Log.Write("capture start: " + ex.Message); if (mode == Mode.Mirror) { ToPicker(); message = "Windows will not let that window be shown"; } }
            changed = true;
        }
        if (capture is not null && capture.FrameId != seen) { seen = capture.FrameId; changed = true; }
        return changed;
    }

    public override void Paint(SKCanvas c)
    {
        if (mode == Mode.Pick) { PaintPicker(c); return; }
        if (mode == Mode.Search) { PaintSearch(c); return; }
        if (capture is null || seen == 0) c.Label(mode == Mode.Web ? (E.Web.Error is { } x ? "Player failed: " + x : "Starting the player…") : "Waiting for the window…", 400, 246, 22, Draw.Dim, false, SKTextAlign.Center, 760);
        else capture.Draw(c, mode == Mode.Mirror && fill);
        if (mode == Mode.Mirror && WindowList.IsIconic(target)) { c.Box(new SKRect(170, 200, 630, 280), Draw.Panel); c.Label("Restore the window on your PC to see it here", 400, 247, 20, Draw.Text, true, SKTextAlign.Center); }
        if (typing) keys.Paint(c, "Search"); else if (overlay) { if (Player) PaintPlayer(c, E.Web.State!); else PaintBar(c); }
        if (!Player || overlay || E.Web.State!.Ad) PaintCorner(c);
    }

    // Always there, so there is one obvious way out: ... opens the controls, X goes back to the sources.
    public const int CornerX = 676, CornerH = 60;
    public static void PaintCorner(SKCanvas c, bool more = true)
    {
        c.Box(new SKRect(more ? CornerX + 4 : 736, 6, 794, 54), new SKColor(0x1D, 0x20, 0x25, 0xE6), 24);
        if (more) c.Glyph(Icons.More, 706, 30, 22, Draw.Text); c.Glyph(Icons.Close, 764, 30, 20, Draw.Text);
    }

    // ---- choosing something to watch
    static readonly SKRect YouTube = new(16, 68, 264, 144), SearchTile = new(276, 68, 524, 144), Copied = new(536, 68, 784, 144);
    int ListTop => watching != "" ? 262 : 194;
    void PaintPicker(SKCanvas c)
    {
        Tile(c, YouTube, Icons.Play, E.Web.State is { HasVideo: true } ? "Back to player" : "YouTube"); Tile(c, SearchTile, Icons.Search, "Search"); Tile(c, Copied, Icons.Link, "Copied link");
        if (watching != "")
        {
            var r = new SKRect(16, 156, 784, 212); c.Box(r, Draw.Accent); c.Glyph(Icons.Play, 44, 184, 22, Draw.Bg);
            c.Label("Move here from Chrome:  " + watching, 72, 191, 19, Draw.Bg, true, max: 690);
        }
        int top = ListTop; c.Label(message != "" ? message : "Or show a window from your PC", 20, top - 16, 18, message != "" ? Draw.Accent : Draw.Dim, true);
        c.Save(); c.ClipRect(new SKRect(0, top - 4, 800, 480));
        for (int i = 0; i < windows.Count; i++)
        {
            var r = Cell(i); if (r.Bottom < top - 4 || r.Top > 480) continue; c.Box(r, Draw.Panel); c.AppIcon(windows[i].Icon, windows[i].Title, SKRect.Create(r.Left + 16, r.MidY - 18, 36, 36), Draw.Accent);
            c.Wrapped(windows[i].Title, r.Left + 66, r.MidY - 4, 17, Draw.Text, r.Width - 80, 2, 22);
        }
        c.Restore();
        if (windows.Count == 0) c.Label("No open windows", 400, 350, 20, Draw.Dim, false, SKTextAlign.Center);
    }
    SKRect Cell(int i) => SKRect.Create(16 + i % 2 * 390, ListTop + i / 2 * 88 - scroll, 378, 78);
    int MaxScroll => Math.Max(0, (windows.Count + 1) / 2 * 88 - (480 - ListTop));
    static void Tile(SKCanvas c, SKRect r, string glyph, string title) { c.Box(r, Draw.Raised); c.Glyph(glyph, r.Left + 38, r.MidY, 26, Draw.Accent); c.Label(title, r.Left + 70, r.MidY + 7, 20, Draw.Text, true, max: 170); }

    void PaintSearch(SKCanvas c)
    {
        c.Label("Search YouTube", 24, 100, 19, Draw.Dim, true); c.Box(new SKRect(16, 118, 784, 186), Draw.Raised);
        c.Label(query + "|", 36, 161, 26, Draw.Text, max: 730); keys.Paint(c, "Search");
    }
    void SearchKey(string? k)
    {
        if (k is null) return;
        if (k == Keyboard.Back) query = query.Length > 0 ? query[..^1] : "";
        else if (k == Keyboard.Hide) mode = Mode.Pick;
        else if (k == Keyboard.Enter) { if (query.Trim() != "") { E.Web.Open("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query.Trim())); query = ""; StartWeb(); } }
        else if (query.Length < 100) query += k;
    }
    void PageKey(string? k)
    {
        if (k is null) return;
        if (k == Keyboard.Back) E.Web.Press("Backspace", 8); else if (k == Keyboard.Enter) E.Web.Press("Enter", 13);
        else if (k == Keyboard.Hide) typing = false; else E.Web.Type(k);
    }

    // ---- the player's own controls
    (string Glyph, string Name, Action Do)[] PlayerButtons => [
        (Icons.Back, "Browse", () => { E.Web.Call("leave()"); overlay = false; }), (Icons.Captions, E.Web.State is { Captions: true } ? "CC on" : "CC off", () => E.Web.Call("captions()")),
        (Icons.Speed, $"{E.Web.State?.Rate ?? 1:0.##}x", () => E.Web.Call("speed()")), (Icons.Skip, "Next", () => E.Web.Call("next()")), (Icons.Pc, "To PC", ToPc), (Icons.Apps, "Sources", ToPicker)];
    void PaintPlayer(SKCanvas c, PlayerState s)
    {
        c.DrawRect(0, 0, 800, 480, Draw.Fill(new SKColor(0, 0, 0, 0x8C)));
        c.Wrapped(s.Title, 24, 40, 22, Draw.Text, 630, 2, 28, true);
        c.Label("−10", 220, 218, 26, Draw.Text, true, SKTextAlign.Center); c.Label("+10", 580, 218, 26, Draw.Text, true, SKTextAlign.Center);
        c.DrawCircle(400, 208, 50, Draw.Fill(new SKColor(0xF2, 0xEE, 0xE6, 0xF0))); c.Glyph(s.Paused ? Icons.Play : Icons.Pause, 400, 208, 38, Draw.Bg);
        double at = seekTo >= 0 ? seekTo : s.Position; float f = s.Duration > 0 ? (float)Math.Clamp(at / s.Duration, 0, 1) : 0, x = Bar.Left + Bar.Width * f;
        c.Label(Clock(at), 24, 334, 17, Draw.Text, true); c.Label(s.Duration > 0 ? Clock(s.Duration) : "Live", 776, 334, 17, Draw.Text, true, SKTextAlign.Right);
        c.Box(Bar, new SKColor(0xFF, 0xFF, 0xFF, 0x50), 4); c.Box(new SKRect(Bar.Left, Bar.Top, x, Bar.Bottom), Draw.Accent, 4); c.DrawCircle(x, Bar.MidY, seekTo >= 0 ? 15 : 11, Draw.Fill(Draw.Accent));
        Row(c, PlayerButtons);
    }
    static string Clock(double s) { var t = TimeSpan.FromSeconds(Math.Max(0, s)); return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t:mm\\:ss}" : $"{t:m\\:ss}"; }

    (string Glyph, string Name, Action Do)[] BarButtons => mode == Mode.Web
        ? [(Icons.Back, "Back", E.Web.GoBack), (Icons.Home, "Home", () => E.Web.Open(Config.Current.VideoHomePage)), (Icons.Search, "Search", () => { StopCapture(); overlay = false; mode = Mode.Search; keys.Reset(); }), (Icons.Full, "Player", () => E.Web.Call("fill(true)")), (Icons.Pc, "To PC", ToPc), (Icons.Apps, "Sources", ToPicker)]
        : [(Icons.Play, "Play/pause", Media.PlayPause), (Icons.Fit, fill ? "Fit" : "Fill", () => fill = !fill), (Icons.Apps, "Sources", ToPicker)];
    void PaintBar(SKCanvas c) { c.DrawRect(0, 388, 800, 92, Draw.Fill(new SKColor(0x12, 0x14, 0x17, 0xEC))); Row(c, BarButtons); }
    public static void Row(SKCanvas c, (string Glyph, string Name, Action Do)[] b) { float w = 800f / b.Length; for (int i = 0; i < b.Length; i++) { c.Glyph(b[i].Glyph, w * (i + .5f), 420, 26, Draw.Text); c.Label(b[i].Name, w * (i + .5f), 461, 16, Draw.Text, false, SKTextAlign.Center); } }

    void ToPicker() { StopCapture(); overlay = false; mode = Mode.Pick; listAt = 0; message = ""; scroll = 0; }
    void ToPc()
    {
        if (E.Web.State is not { } s || !Uri.TryCreate(WebPlayer.Normalise(s.Url, s.HasVideo ? s.Position : 0), UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return;
        E.Web.Call("pause()"); Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); overlay = false; E.Toast("Opened on your PC");
    }
    void Show(bool on) { overlay = on; overlayAt = Engine.Now; E.Redraw(); }
    /// The Video button always steps out.
    public override bool Reselect() { if (mode != Mode.Pick) ToPicker(); return true; }

    public override void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down)
        {
            downX = t.X; downY = t.Y; downAt = Engine.Now; scrollFrom = scroll; consumed = false; onKeys = (typing || mode == Mode.Search) && t.Y >= Keyboard.Top;
            if (onKeys) { keys.Down(t.X, t.Y); E.Redraw(); return; }
        }
        if (onKeys) { if (t.Phase == TouchPhase.Up) { var k = keys.Up(); if (mode == Mode.Search) SearchKey(k); else PageKey(k); E.Redraw(); } return; }
        bool tap = t.Phase == TouchPhase.Up && Math.Abs(t.X - downX) < 25 && Math.Abs(t.Y - downY) < 25;
        if (mode == Mode.Pick) { TouchPicker(t, tap); return; }
        if (mode == Mode.Search) return;
        // Buttons act on touch-down: the deck reports a lift about a tenth of a second late.
        bool down = t.Phase == TouchPhase.Down;
        if (down && (!Player || overlay || E.Web.State!.Ad) && t.X >= CornerX && t.Y < CornerH) { consumed = true; if (t.X >= 735) ToPicker(); else Show(!overlay); E.Redraw(); return; }
        if (consumed) return;
        if (Player && !E.Web.State!.Ad) TouchPlayer(t, down, E.Web.State);
        else if (overlay && downY >= 388) { if (down) { consumed = true; Press(BarButtons); } }
        else if (mode == Mode.Web) E.Web.Touch(t.Phase, t.X, t.Y); // also ads, so Skip can be tapped
        else if (tap) Show(!overlay);
    }
    void Press((string, string, Action Do)[] b) { overlayAt = Engine.Now; b[Math.Clamp(downX * b.Length / 800, 0, b.Length - 1)].Do(); E.Redraw(); }

    void TouchPlayer(TouchEvent t, bool down, PlayerState s)
    {
        if (overlay && s.Duration > 0 && downY is > 322 and < 386)
        {   // drag along the bar; the video jumps when you let go
            overlayAt = Engine.Now; seekTo = Math.Clamp((t.X - Bar.Left) / Bar.Width, 0, 1) * s.Duration;
            if (t.Phase == TouchPhase.Up) { E.Web.Seek(seekTo); seekTo = -1; }
            E.Redraw(); return;
        }
        if (!down) return; consumed = true;
        // The controls show at once; a second quick tap on the same side skips ten seconds.
        bool twice = lastTap > 0 && Engine.Now - lastTap < .4 && Math.Abs(downX - tapX) < 150 && (downX < 280 || downX > 520); lastTap = Engine.Now; tapX = downX;
        if (twice && downY < 322) { bool on = downX > 400; E.Web.Call(on ? "skip(10)" : "skip(-10)"); overlayAt = Engine.Now; E.Redraw(); return; }
        if (overlay)
        {
            overlayAt = Engine.Now;
            if (downY >= 388) Press(PlayerButtons); else if (downY is > 140 and < 280 && downX is > 320 and < 480) E.Web.Call("toggle()");
            else if (downY is > 140 and < 280 && downX is > 150 and < 290) E.Web.Call("skip(-10)"); else if (downY is > 140 and < 280 && downX is > 510 and < 650) E.Web.Call("skip(10)");
            else overlay = false;
            E.Redraw(); return;
        }
        Show(true);
    }

    void TouchPicker(TouchEvent t, bool tap)
    {
        if (t.Phase == TouchPhase.Move && Math.Abs(t.Y - downY) > 12 && downY > ListTop) { scroll = Math.Clamp(scrollFrom + downY - t.Y, 0, MaxScroll); E.Redraw(); }
        if (!tap) return; E.Redraw();
        if (YouTube.Contains(downX, downY)) { E.Web.OpenHome(); StartWeb(); }
        else if (SearchTile.Contains(downX, downY)) { mode = Mode.Search; keys.Reset(); }
        else if (Copied.Contains(downX, downY)) OpenCopied();
        else if (E.Chrome.Now is { } n && downY is > 152 and < 216) { _ = Media.PauseChrome(); Play(n.Url, n.Position); }
        else if (downY >= ListTop) for (int i = 0; i < windows.Count; i++) if (Cell(i).Contains(downX, downY)) { target = windows[i].Handle; mode = Mode.Mirror; message = ""; retryAt = 0; Show(true); break; }
    }
}
