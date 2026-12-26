using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Whatever the home has, from Google Home and Home Assistant. Tap to switch, drag sideways to dim or change volume,
/// use - and + on a thermostat. Cameras are on the Security page and are never switched off from here.
sealed class HomePage(Engine e) : Page(e)
{
    readonly PinPad pad = new(e); readonly OptionsPage options = new(e); public override string Name => "Home"; public override bool FullScreen => pad.Open || options.Open; public override bool Reselect() { if (options.Open) options.Close(); else if (pad.Open) pad.Close(); else return false; return true; }
    (object, object, bool) seen; string status = "", room = ""; readonly Glide list = new(); double heldAt; int scroll => list.Pos; int chips, chipsFrom, downX, downY; Entity? held; double level = -1; bool sliding, google;
    const int Cols = 3, TileH = 92, Gap = 8; const float TileW = 253; const int ListTop = 118;
    public override void Enter() => Sync();
    /// Google Home may be needed only while Home Assistant is away.
    void Sync() { if (E.UsesGoogle is var want && want != google) E.Google.Use(google = want); }
    public override void Leave() { pad.Leave(); options.Close(); if (google) E.Google.Use(false); google = false; }
    IEnumerable<Entity> All => E.Things.Where(x => x.Domain is not ("live" or "camera"));
    string Status => string.Join("  ", E.Homes.Select(h => h.Status));
    List<string> Rooms => ["All", .. All.Select(x => x.Area).OfType<string>().Distinct().Order()];
    List<Entity> Shown => room == "" ? [.. All] : All.Where(x => x.Area == room).ToList();
    public override int WaitMs => list.Moving ? 12 : held is not null ? 60 : pad.Open ? pad.WaitMs : pad.Confirm != "" ? 500 : 60000;
    public override bool Tick()
    {
        Sync(); bool c = seen != E.ThingsStamp || status != Status; seen = E.ThingsStamp; status = Status; if (room != "" && !Rooms.Contains(room)) room = "";
        if (held is { HasOptions: true } h && !sliding && Engine.Now - heldAt > .5) { held = null; list.Up(); options.Show(h); c = true; }
        c |= list.Tick(MaxScroll); return pad.Tick() || c;
    }
    int MaxScroll => Math.Max(0, (Shown.Count + Cols - 1) / Cols * (TileH + Gap) - (480 - ListTop) + 8);
    SKRect Tile(int i) => SKRect.Create(12 + i % Cols * (TileW + Gap), ListTop + i / Cols * (TileH + Gap) - scroll, TileW, TileH);
    IEnumerable<(SKRect R, string Room)> Chips() { float x = 12 - chips; foreach (var r in Rooms) { float w = Draw.Measure(r, 17, true) + 36; yield return (SKRect.Create(x, 64, w, 42), r == "All" ? "" : r); x += w + 8; } }

    public override void Paint(SKCanvas c)
    {
        if (options.Open) { options.Paint(c); return; } if (pad.Open) { pad.Paint(c); return; }
        if (!All.Any())
        {
            c.Glyph(Icons.Home, 400, 140, 56, Draw.Accent); c.Label(status, 400, 224, 26, Draw.Text, true, SKTextAlign.Center, 740);
            c.Wrapped(google && !E.Google.SignedOut ? "What you have in Google Home appears here in a few seconds." : "Right-click the Knobwave tray icon to sign in to Google Home or connect Home Assistant.", 100, 270, 19, Draw.Dim, 600, 3, 27);
            return;
        }
        foreach (var (r, name) in Chips()) { bool on = name == room; c.Box(r, on ? Draw.Accent : Draw.Raised, 21); c.Label(name == "" ? "All" : name, r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        c.Save(); c.ClipRect(new SKRect(0, ListTop - 4, 800, 480)); var shown = Shown;
        for (int i = 0; i < shown.Count; i++) { var r = Tile(i); if (r.Bottom > ListTop - 4 && r.Top < 480) PaintTile(c, r, shown[i], pad.Confirm == shown[i].Id, held?.Id == shown[i].Id && sliding ? level : null, true); }
        c.Restore();
        if (!E.Homes.Any(h => h.Connected)) { c.Box(new SKRect(200, 420, 600, 468), Draw.Raised); c.Label("Reconnecting…", 400, 450, 18, Draw.Text, true, SKTextAlign.Center); }
    }
    /// drag is the level under the finger while dimming.
    public static void PaintTile(SKCanvas c, SKRect r, Entity e, bool ask, double? drag, bool more = false)
    {
        bool alert = e.Alert, lit = e.On && !e.Readable || alert || e.Moving && e.State != "checking"; var tone = alert ? Draw.Down : Draw.Accent; double? lv = drag ?? (lit ? e.Level : null); float max = r.Width - 66; more &= e.HasOptions && !ask; c.Box(r, ask ? Draw.Accent : Draw.Panel); if (ask) lit = false;
        if (lit || drag is not null) { c.Save(); using var rr = new SKRoundRect(r, 12); c.ClipRoundRect(rr, antialias: true); c.DrawRect(r.Left, r.Top, r.Width * (float)(lv ?? 1), r.Height, Draw.Fill(tone.WithAlpha(0x48))); c.Restore(); }
        c.Glyph(Glyph(e), r.Left + 30, r.Top + 32, 24, ask ? Draw.OnAccent : lit ? tone : Draw.Dim);
        if (more) { c.Glyph(Icons.More, r.Right - 20, r.Top + 18, 16, Draw.Dim); max -= 20; }
        if (e.Domain == "climate" && e.Target is { } t)
        {
            c.Label(e.Name, r.Left + 56, r.Top + 30, 17, Draw.Text, true, max: max); if (e.Current is { } cur) c.Label($"Now {cur:0.#}°", r.Left + 56, r.Top + 49, 14, Draw.Dim);
            c.Label("−", r.Left + 34, r.Bottom - 14, 32, Draw.Text, true, SKTextAlign.Center); c.Label($"{t:0.#}°", r.MidX, r.Bottom - 14, 24, Draw.Text, true, SKTextAlign.Center); c.Label("+", r.Right - 34, r.Bottom - 14, 32, Draw.Text, true, SKTextAlign.Center); return;
        }
        c.Wrapped(e.Name, r.Left + 56, r.Top + 30, 17, ask ? Draw.OnAccent : Draw.Text, max, 1, 20, true);
        string s = ask ? PinPad.Ask(e) : lv is { } p && p < 1 && !e.Moving ? $"{p * 100:0}%" : e.Words;
        c.Label(s, r.Left + 56, r.Top + 62, 18, ask ? Draw.OnAccent : alert ? Draw.Down : lit ? Draw.Accent : Draw.Dim, ask || alert, max: max);
    }
    public static string Glyph(Entity e) => e.Domain switch
    {
        "light" => Icons.Bulb, "scene" or "script" or "button" or "input_button" => Icons.Play, "climate" => Icons.Thermo, "media_player" => e.DeviceClass == "tv" ? Icons.Tv : Icons.Volume, "lock" => e.On ? Icons.Unlock : Icons.Lock, "alarm_control_panel" or "siren" => Icons.Shield,
        "cover" => Icons.Window, "camera" or "live" => Icons.Camera, "vacuum" or "lawn_mower" => Icons.Robot, "fan" or "humidifier" => Icons.Fan, "sensor" => e.DeviceClass is "temperature" ? Icons.Thermo : e.DeviceClass is "alert" or "safety" ? Icons.Shield : Icons.Gauge,
        "binary_sensor" => e.DeviceClass is "door" or "window" or "opening" or "garage_door" ? Icons.Window : e.DeviceClass == "lock" ? Icons.Lock : Icons.Shield, _ => Icons.PowerGlyph
    };

    public override void Touch(TouchEvent t)
    {
        if (options.Open) { options.Touch(t); return; } if (pad.Open) { pad.Touch(t); return; }
        if (t.Phase == TouchPhase.Down)
        {
            downX = t.X; downY = t.Y; heldAt = Engine.Now; if (t.Y > ListTop) list.Down(); chipsFrom = chips; sliding = false; held = null; var l = Shown;
            if (t.Y > ListTop) for (int i = 0; i < l.Count; i++) if (Tile(i).Contains(t.X, t.Y)) held = l[i];
            return;
        }
        int dx = t.X - downX, dy = t.Y - downY;
        if (t.Phase == TouchPhase.Move)
        {
            if (downY < ListTop) { float total = Chips().Sum(x => x.R.Width + 8); chips = (int)Math.Clamp(chipsFrom - dx, 0, Math.Max(0, total - 776)); }
            else if (sliding || held is { Level: not null, On: true, Careful: false } && Math.Abs(dx) > 16 && Math.Abs(dx) > Math.Abs(dy)) { sliding = true; level = Math.Clamp((held!.Level ?? 0) + dx / TileW, 0, 1); }
            else if (Math.Abs(dy) > 10) { held = null; list.Move(-dy, MaxScroll); }
            E.Redraw(); return;
        }
        if (downY > ListTop) list.Up(); if (sliding) E.HomeOf(held!).SetLevel(held!, level);
        else if (Math.Abs(dx) < 20 && Math.Abs(dy) < 20)
        {
            if (downY < ListTop) { foreach (var (r, name) in Chips()) if (r.Contains(downX, downY)) { room = name; list.Reset(); break; } }
            else if (held is { } h && !h.Readable)
            {
                var r = Tile(Shown.FindIndex(x => x.Id == h.Id));
                double step = h.Target > 45 ? 1 : .5; // Fahrenheit goes in whole degrees
                if (h is { Domain: "climate", Target: { } target } && !(downX > r.Right - 44 && downY < r.Top + 40)) { if (downY > r.Top + 46 && downX < r.Left + 84) E.HomeOf(h).SetTarget(h, target - step); else if (downY > r.Top + 46 && downX > r.Right - 84) E.HomeOf(h).SetTarget(h, target + step); }
                else if (h.HasOptions && downX > r.Right - 44 && downY < r.Top + 40) options.Show(h); else pad.Press(h);
            }
        }
        sliding = false; held = null; E.Redraw();
    }
}
