using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Tiles for programs, websites, shortcut keys, timers and more. Tap to run, hold to move or remove, + to add.
sealed class AppsPage(Engine e) : Page(e)
{
    public override string Name => "Apps"; const int Cols = 5, W = 156, H = 138, Top = 62, RowH = 66;
    readonly Glide list = new(), pick = new(); int downX, downY; double downAt = -1; bool moved; int editing = -1; bool adding, actions; List<Shell.App> apps = []; int second = -1;
    static List<Tile> Tiles => Config.Current.Tiles ?? [];
    public override bool FullScreen => adding;
    int Max => Math.Max(0, (Tiles.Count / Cols + 1) * H - (editing >= 0 ? 342 : 416));
    IReadOnlyList<(string Name, string Do)> Choices => actions ? [.. Actions.All.Select(a => (a.Name, a.Do))] : [.. apps.Select(a => (a.Name, a.Do))];
    int PickMax => Math.Max(0, (Choices.Count + 1) / 2 * RowH - 400);

    public override void Enter()
    {
        editing = -1; adding = false; list.Reset(); if (Config.Current.Tiles is not null) return; Config.Current.Tiles = [];
        // the first time: what is pinned to the taskbar, and a few useful ones
        _ = Shell.Pinned().ContinueWith(t => E.Post(() =>
        {
            if (Tiles.Count > 0) return; var l = t.Status == TaskStatus.RanToCompletion ? t.Result.Take(8).Select(a => new Tile(a.Name, a.Do)).ToList() : [];
            foreach (var k in new[] { "screenshot", "timer:5", "stopwatch", "output", "mutemic", "lights" }) l.Add(new(Actions.All.First(a => a.Do == k).Name, k)); Config.Current.Tiles = l; Config.Save(); E.Redraw();
        }));
    }
    public override int WaitMs => list.Moving || pick.Moving ? 25 : downAt > 0 ? 60 : Actions.Ticking || E.TimerEnds > 0 ? 200 : 60000;
    public override bool Tick()
    {
        bool c = adding ? pick.Tick(PickMax) : list.Tick(Max);
        if (downAt > 0 && !moved && !adding && Engine.Now - downAt > .55) { downAt = -1; if (At(downX, downY) is var i && i < Tiles.Count && i >= 0) { editing = i; c = true; } }
        if (Actions.Ticking || E.TimerEnds > 0) { int s = (int)(Engine.Now * 4); if (s != second) { second = s; c = true; } } return c;
    }
    SKRect Cell(int i) => SKRect.Create(12 + i % Cols * W, Top + i / Cols * H - list.Pos, W - 8, H - 8);
    int At(int x, int y) { if (x < 12 || x >= 12 + Cols * W || y < Top) return -1; return (y - Top + list.Pos) / H * Cols + (x - 12) / W; }

    public override void Paint(SKCanvas c)
    {
        if (adding) { PaintAdd(c); return; }
        c.Save(); c.ClipRect(new SKRect(0, 56, 800, editing >= 0 ? 400 : 480)); var tiles = Tiles;
        for (int i = 0; i <= tiles.Count; i++)
        {
            var r = Cell(i); if (r.Bottom < 56 || r.Top > 480) continue;
            if (i == tiles.Count) { c.Box(r, Draw.Panel); c.Glyph(Icons.Add, r.MidX, r.MidY, 30, Draw.Dim); continue; }
            var t = tiles[i]; var (big, small, on) = Actions.Live(E, t); var ink = on ? Draw.OnAccent : Draw.Text; if (i == editing) c.Box(new SKRect(r.Left - 3, r.Top - 3, r.Right + 3, r.Bottom + 3), Draw.Accent, 15); c.Box(r, on ? Draw.Accent : Draw.Raised);
            if (big is not null) c.Label(big, r.MidX, r.Top + 66, big.Length > 6 ? 27 : 34, ink, true, SKTextAlign.Center, r.Width - 12);
            else if (Actions.IsProgram(t.Do) && Actions.Glyph(t.Do) == "") c.AppIcon(Shell.Icon(t.Do, E.Redraw), t.Name, SKRect.Create(r.MidX - 29, r.Top + 18, 58, 58), Draw.Accent);
            else c.Glyph(Actions.Glyph(t.Do) is { Length: > 0 } g ? g : Icons.Apps, r.MidX, r.Top + 47, 38, on ? Draw.OnAccent : Draw.Accent);
            c.Label(small ?? t.Name, r.MidX, r.Bottom - 16, 16, ink, true, SKTextAlign.Center, r.Width - 12);
        }
        c.Restore();
        if (Max > 0 && editing < 0) { float h = 416f * 416 / (416 + Max); c.Box(SKRect.Create(794, Top + (416 - h) * list.Pos / Max, 4, h), Draw.Line, 2); }
        if (editing < 0) return;
        string[] b = ["Move left", "Move right", "Remove", "Done"]; for (int i = 0; i < 4; i++) { var r = SKRect.Create(12 + i * 195, 410, 187, 60); c.Box(r, i == 3 ? Draw.Accent : Draw.Raised); c.Label(b[i], r.MidX, r.MidY + 7, 18, i == 3 ? Draw.OnAccent : i == 2 ? Draw.Down : Draw.Text, true, SKTextAlign.Center); }
    }
    void PaintAdd(SKCanvas c)
    {
        c.Clear(Draw.Bg); var l = Choices; c.Save(); c.ClipRect(new SKRect(0, 72, 800, 480));
        if (l.Count == 0) c.Label("Reading your programs…", 400, 260, 20, Draw.Dim, false, SKTextAlign.Center);
        for (int i = 0; i < l.Count; i++)
        {
            var r = SKRect.Create(12 + i % 2 * 390, 76 + i / 2 * RowH - pick.Pos, 382, RowH - 8); if (r.Bottom < 72 || r.Top > 480) continue; bool have = Tiles.Any(t => t.Do == l[i].Do); c.Box(r, Draw.Raised);
            if (Actions.Glyph(l[i].Do) is { Length: > 0 } g) c.Glyph(g, r.Left + 34, r.MidY, 26, Draw.Accent); else c.AppIcon(Shell.Icon(l[i].Do, E.Redraw), l[i].Name, SKRect.Create(r.Left + 14, r.Top + 9, 40, 40), Draw.Accent);
            c.Label(l[i].Name, r.Left + 68, r.MidY + 7, 18, have ? Draw.Dim : Draw.Text, true, max: 262); if (have) c.Glyph(Icons.Check, r.Right - 24, r.MidY, 18, Draw.Accent);
        }
        c.Restore(); foreach (var (x, name, on) in new[] { (12, "Programs", !actions), (182, "Actions", actions) }) { var r = SKRect.Create(x, 12, 162, 48); c.Box(r, on ? Draw.Accent : Draw.Raised, 24); c.Label(name, r.MidX, r.MidY + 7, 18, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        c.Label("Websites and keys: tray icon", 724, 43, 16, Draw.Dim, false, SKTextAlign.Right); c.Glyph(Icons.Close, 764, 37, 22, Draw.Text);
    }

    public override void Touch(TouchEvent t)
    {
        E.Redraw(); var g = adding ? pick : list; int max = adding ? PickMax : Max;
        if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; moved = false; downAt = editing < 0 ? Engine.Now : -1; g.Down(); return; }
        if (!moved && Math.Abs(t.Y - downY) > 14) { moved = true; downAt = -1; } if (moved) g.Move(downY - t.Y, max); if (t.Phase != TouchPhase.Up) return; g.Up(); bool held = downAt < 0 && editing < 0 && !adding; downAt = -1; if (moved || held) return;
        if (adding)
        {
            if (downY < 68) { if (downX > 730) adding = false; else if (downX < 352) { actions = downX > 178; pick.Reset(); } return; }
            int n = (downY - 76 + pick.Pos) / RowH * 2 + (downX >= 402 ? 1 : 0); if (n < 0 || n >= Choices.Count) return; var pickd = Choices[n];
            var l = Tiles.ToList(); int have = l.FindIndex(x => x.Do == pickd.Do); if (have >= 0) l.RemoveAt(have); else l.Add(new(pickd.Name, pickd.Do)); Save(l); return;
        }
        if (editing >= 0)
        {
            var l = Tiles.ToList(); if (editing >= l.Count) { editing = -1; return; }
            if (downY < 404) { int k = At(downX, downY); if (k >= 0 && k < l.Count) editing = k; return; }
            int b = Math.Clamp((downX - 12) / 195, 0, 3); if (b == 3) { editing = -1; return; } if (b == 2) { l.RemoveAt(editing); editing = l.Count == 0 ? -1 : Math.Min(editing, l.Count - 1); Save(l); return; }
            int to = editing + (b == 0 ? -1 : 1); if (to < 0 || to >= l.Count) return; (l[to], l[editing]) = (l[editing], l[to]); editing = to; Save(l); return;
        }
        int i = At(downX, downY); if (i < 0) return; if (i == Tiles.Count) { adding = true; pick.Reset(); _ = Shell.Apps.ContinueWith(a => { if (a.Status == TaskStatus.RanToCompletion) E.Post(() => { apps = a.Result; E.Redraw(); }); }); return; }
        if (i < Tiles.Count) { Actions.Run(E, Tiles[i].Do); }
    }
    static void Save(List<Tile> l) { Config.Current.Tiles = l; Config.Save(); }
}
