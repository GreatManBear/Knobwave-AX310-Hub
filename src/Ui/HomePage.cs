using AX310Hub.Data; using AX310Hub.Deck;
using SkiaSharp;
namespace AX310Hub.Ui;

/// Home Assistant tiles. Tap to switch, drag sideways to dim or change volume, use - and + on a thermostat.
sealed class HomePage(Engine e) : Page(e)
{
    readonly PinPad pad = new(e); public override string Name => "Home"; public override bool FullScreen => pad.Open; public override bool Reselect() { if (!pad.Open) return false; pad.Close(); return true; }
    IReadOnlyList<Entity> seen = []; string status = "", room = "", confirm = ""; double confirmAt; int scroll, scrollFrom, chips, chipsFrom, downX, downY; Entity? held; double level = -1; bool sliding;
    const int Cols = 3, TileH = 92, Gap = 8; const float TileW = 253; const int ListTop = 118;
    ISmartHome H => HomeAssistant.Configured ? E.Home : E.Google; bool google;
    public override void Enter() { google = !HomeAssistant.Configured; if (google) E.Google.Use(true); }
    public override void Leave() { pad.Close(); if (google) E.Google.Use(false); google = false; }
    IEnumerable<Entity> All => H.Entities.Where(x => x.Domain != "live");
    List<string> Rooms => ["All", .. All.Select(x => x.Area).OfType<string>().Distinct().Order()];
    List<Entity> Shown => room == "" ? [.. All] : All.Where(x => x.Area == room).ToList();
    public override int WaitMs => pad.Open ? pad.WaitMs : confirm != "" ? 500 : 60000;
    public override bool Tick()
    {
        bool c = !ReferenceEquals(seen, H.Entities) || status != H.Status; seen = H.Entities; status = H.Status;
        if (confirm != "" && Engine.Now - confirmAt > 4) { confirm = ""; c = true; }
        if (pad.Open) return pad.Tick() || c;
        if (google && E.Google.NeedsAnswer) { E.Google.Answered(); if (!pad.Asked()) E.AskGoogle(); c = true; }
        return c;
    }
    int MaxScroll => Math.Max(0, (Shown.Count + Cols - 1) / Cols * (TileH + Gap) - (480 - ListTop) + 8);
    SKRect Tile(int i) => SKRect.Create(12 + i % Cols * (TileW + Gap), ListTop + i / Cols * (TileH + Gap) - scroll, TileW, TileH);
    IEnumerable<(SKRect R, string Room)> Chips() { float x = 12 - chips; foreach (var r in Rooms) { float w = Draw.Measure(r, 17, true) + 36; yield return (SKRect.Create(x, 64, w, 42), r == "All" ? "" : r); x += w + 8; } }

    public override void Paint(SKCanvas c)
    {
        if (pad.Open) { pad.Paint(c); return; }
        if (H.Entities.Count == 0)
        {
            c.Glyph(Icons.Home, 400, 140, 56, Draw.Accent); c.Label(H.Status, 400, 224, 26, Draw.Text, true, SKTextAlign.Center, 740);
            c.Wrapped(google && !E.Google.SignedOut ? "Your lights, plugs, locks and thermostat appear here in a few seconds." : "Right-click the AX310 Hub tray icon, choose Sign in to websites, then Google Home.", 100, 270, 19, Draw.Dim, 600, 3, 27);
            return;
        }
        foreach (var (r, name) in Chips()) { bool on = name == room; c.Box(r, on ? Draw.Accent : Draw.Raised, 21); c.Label(name == "" ? "All" : name, r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        c.Save(); c.ClipRect(new SKRect(0, ListTop - 4, 800, 480)); var list = Shown;
        for (int i = 0; i < list.Count; i++) { var r = Tile(i); if (r.Bottom > ListTop - 4 && r.Top < 480) PaintTile(c, r, list[i], confirm == list[i].Id, held?.Id == list[i].Id && sliding ? level : null); }
        c.Restore();
        if (!H.Connected) { c.Box(new SKRect(200, 420, 600, 468), Draw.Raised); c.Label("Reconnecting…", 400, 450, 18, Draw.Text, true, SKTextAlign.Center); }
    }
    /// drag is the level under the finger while dimming.
    public static void PaintTile(SKCanvas c, SKRect r, Entity e, bool ask, double? drag)
    {
        bool lit = e.On && e.Domain is not "sensor"; double? lv = drag ?? (lit ? e.Level : null); float max = r.Width - 66; c.Box(r, Draw.Panel);
        if (lit || drag is not null) { c.Save(); using var rr = new SKRoundRect(r, 12); c.ClipRoundRect(rr, antialias: true); c.DrawRect(r.Left, r.Top, r.Width * (float)(lv ?? 1), r.Height, Draw.Fill(Draw.Accent.WithAlpha(0x48))); c.Restore(); }
        c.Glyph(Glyph(e), r.Left + 30, r.Top + 32, 24, lit ? Draw.Accent : Draw.Dim);
        if (e.Domain == "climate" && e.Target is { } t)
        {
            c.Label(e.Name, r.Left + 56, r.Top + 30, 17, Draw.Text, true, max: max); if (e.Current is { } cur) c.Label($"Now {cur:0.#}°", r.Left + 56, r.Top + 49, 14, Draw.Dim);
            c.Label("−", r.Left + 34, r.Bottom - 14, 32, Draw.Text, true, SKTextAlign.Center); c.Label($"{t:0.#}°", r.MidX, r.Bottom - 14, 24, Draw.Text, true, SKTextAlign.Center); c.Label("+", r.Right - 34, r.Bottom - 14, 32, Draw.Text, true, SKTextAlign.Center); return;
        }
        c.Wrapped(e.Name, r.Left + 56, r.Top + 30, 17, Draw.Text, max, 1, 20, true);
        string s = ask ? e.Domain == "camera" ? "Tap again: " + (e.On ? "off" : "on") : "Tap again to " + Verb(e) : e.Domain == "sensor" ? $"{e.State} {e.Unit}" : e.Domain is "scene" or "script" ? "Tap to run" : lv is { } p && p < 1 ? $"{p * 100:0}%" : e.Domain == "camera" ? "Camera " + e.State : char.ToUpper(e.State[0]) + e.State[1..].Replace('_', ' ');
        c.Label(s, r.Left + 56, r.Top + 62, 18, ask ? Draw.Down : lit ? Draw.Accent : Draw.Dim, ask, max: max);
    }
    static string Verb(Entity e) => e.Domain switch { "lock" => e.On ? "lock" : "unlock", _ => e.On ? "close" : "open" };
    static string Glyph(Entity e) => e.Domain switch { "light" => Icons.Bulb, "scene" or "script" => Icons.Play, "climate" => Icons.Thermo, "media_player" => Icons.Volume, "lock" => e.On ? Icons.Unlock : Icons.Lock, "cover" => Icons.Window, "camera" => Icons.Camera, "sensor" => Icons.Thermo, _ => Icons.PowerGlyph };

    public override void Touch(TouchEvent t)
    {
        if (pad.Open) { pad.Touch(t); return; }
        if (t.Phase == TouchPhase.Down)
        {
            downX = t.X; downY = t.Y; scrollFrom = scroll; chipsFrom = chips; sliding = false; held = null; var l = Shown;
            if (t.Y > ListTop) for (int i = 0; i < l.Count; i++) if (Tile(i).Contains(t.X, t.Y)) held = l[i];
            return;
        }
        int dx = t.X - downX, dy = t.Y - downY;
        if (t.Phase == TouchPhase.Move)
        {
            if (downY < ListTop) { float total = Chips().Sum(x => x.R.Width + 8); chips = (int)Math.Clamp(chipsFrom - dx, 0, Math.Max(0, total - 776)); }
            else if (sliding || held is { Level: not null, On: true } && Math.Abs(dx) > 16 && Math.Abs(dx) > Math.Abs(dy)) { sliding = true; level = Math.Clamp((held!.Level ?? 0) + dx / TileW, 0, 1); }
            else if (Math.Abs(dy) > 10) scroll = Math.Clamp(scrollFrom - dy, 0, MaxScroll);
            E.Redraw(); return;
        }
        if (sliding) H.SetLevel(held!, level);
        else if (Math.Abs(dx) < 20 && Math.Abs(dy) < 20)
        {
            if (downY < ListTop) { foreach (var (r, name) in Chips()) if (r.Contains(downX, downY)) { room = name; scroll = 0; break; } }
            else if (held is { } h && h.Domain != "sensor")
            {
                var r = Tile(Shown.FindIndex(x => x.Id == h.Id));
                if (h is { Domain: "climate", Target: { } target } && downY > r.Top + 46) { if (downX < r.Left + 84) H.SetTarget(h, target - .5); else if (downX > r.Right - 84) H.SetTarget(h, target + .5); }
                else if (google && pad.Offer(h)) confirm = ""; else if (h.Sensitive && confirm != h.Id) { confirm = h.Id; confirmAt = Engine.Now; } else { confirm = ""; H.Tap(h); }
            }
        }
        sliding = false; held = null; E.Redraw();
    }
}
