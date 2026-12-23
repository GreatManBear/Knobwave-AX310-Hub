using AX310Hub.Data; using AX310Hub.Deck; using AX310Hub.Video;
using SkiaSharp;
namespace AX310Hub.Ui;

/// The live cameras with the locks, garage doors, floodlights and camera switches beside them, all from Google Home.
/// Websites from the settings (a camera maker's own page, for what Google does not offer) get a button of their own.
sealed class SecurityPage(Engine e) : Page(e)
{
    static readonly SKRect Picture = new(12, 64, 551, 468); const int SideX = 563, SideW = 225;
    readonly SiteView site = new(e, e.Sites), raw = new(e, e.Google.Web, pauses: false); GoogleHome G => E.Google;
    WindowCapture? capture; int seen, camera; bool big; double retryAt, confirmAt; string confirm = ""; IReadOnlyList<Entity> last = []; string status = ""; bool live;
    static List<Site> Sites => Config.Current.SecuritySites;
    readonly PinPad pad = new(e); public override string Name => "Security"; bool Browsing => site.Open || raw.Open; public override bool FullScreen => Browsing || big || pad.Open;
    List<Entity> Cameras => G.Entities.Where(x => x.Domain == "live").Concat(G.Entities.Where(x => x.Domain == "camera")).ToList();
    static Site? Maker => Sites.FirstOrDefault();
    Entity? Chosen => Cameras is { Count: > 0 } c ? c[camera % c.Count] : null;
    static bool Streams(Entity? c) => c is { Domain: "live" } or { Domain: "camera", On: true, DeviceClass: "stream" };
    void ShowMaker() { if (Maker is not { } m) return; StopCapture(); big = false; G.ShowCamera(null); site.Show(m); }
    static bool Floodlight(Entity x) => x.Domain == "light" && x.Name == "Floodlight";
    List<Entity> Side => (HomeAssistant.Configured ? E.Home.Entities : G.Entities).Where(x => x.Sensitive || Floodlight(x)).OrderBy(x => x.Domain switch { "lock" => 0, "cover" => 1, "light" => 2, _ => 3 }).Take(4).ToList();
    public override int WaitMs => site.Open ? site.WaitMs : raw.Open ? raw.WaitMs : pad.Open ? pad.WaitMs : confirm != "" ? 500 : capture is null && G.CameraLive ? 200 : 60000;
    public override void Enter() { G.Use(true); retryAt = 0; site.Enter(); raw.Enter(); }
    public override void Leave() { pad.Close(); StopCapture(); site.Leave(); raw.Close(); big = false; confirm = ""; G.Use(false); }
    void StopCapture() { capture?.Dispose(); capture = null; seen = 0; }
    public void ShowGoogle() { StopCapture(); G.ShowCamera(null); big = false; raw.Show(new Site("Google Home", "")); }

    public override bool Tick()
    {
        if (site.Open) return site.Tick(); if (raw.Open) return raw.Tick();
        if (pad.Open) return pad.Tick();
        if (G.NeedsAnswer) { G.Answered(); if (!pad.Asked()) ShowGoogle(); return true; }
        bool c = !ReferenceEquals(last, G.Entities) || status != G.Status || live != G.CameraLive; last = G.Entities; status = G.Status; live = G.CameraLive;
        if (confirm != "" && Engine.Now - confirmAt > 4) { confirm = ""; c = true; }
        var chosen = Chosen; G.ShowCamera(Streams(chosen) ? chosen!.Name : null); bool ready = live && Streams(chosen);
        if (capture is { Closed: true } || capture is not null && !ready) { StopCapture(); c = true; }
        if (capture is null && ready && Engine.Now >= retryAt) { retryAt = Engine.Now + .4; try { capture = new WindowCapture(G.Web.CaptureHandle, E.Wake); } catch (Exception x) { Log.Write("camera capture: " + x.Message); } }
        if (capture is not null && capture.FrameId != seen) { seen = capture.FrameId; c = true; }
        return c;
    }
    static SKRect Tile(int i) => SKRect.Create(SideX, 64 + i * 86, SideW, 78);
    static SKRect Link(int i, int n) { float w = (SideW - 8 * (n - 1)) / (float)n; return SKRect.Create(SideX + i * (w + 8), 412, w, 56); }
    static IEnumerable<(SKRect R, string Name)> Tabs(List<Entity> cams) { float x = 24; foreach (var n in cams.Take(4)) { float w = Math.Min(200, Draw.Measure(n.Name, 17, true) + 32); if (x + w > 545) yield break; yield return (SKRect.Create(x, 416, w, 40), n.Name); x += w + 8; } }
    static IEnumerable<string> Links => new[] { "Google" }.Concat((Maker is { } m ? [m.Name] : Array.Empty<string>()));

    public override void Paint(SKCanvas c)
    {
        if (site.Open) { site.Paint(c); return; } if (raw.Open) { raw.Paint(c); return; } if (pad.Open) { pad.Paint(c); return; }
        var cams = Cameras; var cam = Chosen;
        if (big) { if (seen > 0) capture?.Draw(c, false); VideoPage.PaintCorner(c, false); return; }
        c.Box(Picture, Draw.Panel, 14);
        if (seen > 0 && capture is not null)
        {
            c.Save(); using var rr = new SKRoundRect(Picture, 14); c.ClipRoundRect(rr, antialias: true); float k = Picture.Height / 480; c.Translate(Picture.MidX - 400 * k, Picture.Top); c.Scale(k); capture.Draw(c, false); c.Restore();
        }
        else if (cam is { Domain: "camera" })
        {
            c.Glyph(Icons.Camera, Picture.MidX, 190, 44, Draw.Dim); c.Label(!cam.On ? $"{cam.Name} is off" : Streams(cam) ? "Opening the camera…" : "Google has no picture for this camera", Picture.MidX, 258, 21, Draw.Text, true, SKTextAlign.Center, 500);
        }
        else c.Label(cam is null ? G.Entities.Count > 0 ? "No camera with a live picture" : G.Status : cam.State == "live" ? "Opening the camera…" : $"{cam.Name} is off", Picture.MidX, Picture.MidY + 7, 20, Draw.Dim, false, SKTextAlign.Center, 500);
        int k0 = 0; foreach (var (r, name) in Tabs(cams)) { bool on = cam == cams[k0++]; c.Box(r, on ? cams.Count > 1 ? Draw.Accent : new SKColor(0x12, 0x14, 0x17, 0xC8) : new SKColor(0x2B, 0x2F, 0x36, 0xE0), 20); c.Label(name, r.MidX, r.MidY + 6, 17, on && cams.Count > 1 ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 20); }
        var side = Side; for (int i = 0; i < side.Count; i++) HomePage.PaintTile(c, Tile(i), side[i], confirm == side[i].Id, null);
        int n = 0, total = Links.Count(); foreach (var l in Links) { var r = Link(n++, total); c.Box(r, Draw.Raised); c.Label(l, r.MidX, r.MidY + 6, 17, Draw.Text, true, SKTextAlign.Center, r.Width - 12); }
    }
    public override bool Reselect() { if (site.Open) site.Close(); else if (raw.Open) raw.Close(); else if (pad.Open) pad.Close(); else if (big) big = false; else return false; E.Redraw(); return true; }
    public override void Touch(TouchEvent t)
    {
        if (site.Open) { site.Touch(t); return; } if (raw.Open) { raw.Touch(t); return; } if (pad.Open) { pad.Touch(t); return; }
        if (t.Phase != TouchPhase.Down) return; E.Redraw(); if (big) { big = false; return; }
        var cams = Cameras; if (Picture.Contains(t.X, t.Y))
        {
            int k = 0; foreach (var (r, _) in Tabs(cams)) { if (t.Y > 404 && t.X >= r.Left - 4 && t.X <= r.Right + 4) { if (k != camera % cams.Count) { camera = k; StopCapture(); } return; } k++; }
            if (seen > 0) big = true; else if (G.Entities.Count == 0) ShowGoogle(); return;
        }
        var side = Side; for (int i = 0; i < side.Count; i++) if (Tile(i).Contains(t.X, t.Y))
            {   // these open the house or blind a camera, so a brush of the screen must not be enough
                if (!HomeAssistant.Configured && pad.Offer(side[i])) { confirm = ""; return; }
                if (side[i].Sensitive && confirm != side[i].Id) { confirm = side[i].Id; confirmAt = Engine.Now; } else { confirm = ""; ((ISmartHome)(HomeAssistant.Configured ? E.Home : G)).Tap(side[i]); } return;
            }
        int n = Links.Count(); for (int i = 0; i < n; i++) if (Link(i, n).Contains(t.X, t.Y)) { if (i == 0) ShowGoogle(); else ShowMaker(); return; }
    }
}
