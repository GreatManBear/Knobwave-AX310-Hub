using Knobwave.Data; using Knobwave.Deck; using Knobwave.Video;
using SkiaSharp;
namespace Knobwave.Ui;

/// The live cameras, with every lock, door, alarm, detector and camera light beside them. Without cameras the tiles get
/// the whole page. Websites from the settings (a camera maker's own page) get a button of their own.
sealed class SecurityPage(Engine e) : Page(e)
{
    static readonly SKRect Picture = new(12, 64, 551, 468); const int SideX = 563, SideW = 225, ListEnd = 404;
    readonly SiteView site = new(e, e.Sites), raw = new(e, e.Google.Web, pauses: false); GoogleHome G => E.Google;
    WindowCapture? capture; SKImage? still; int seen, downX, downY; readonly Glide tiles = new(); int scroll => tiles.Pos; bool bare, replies, talking; string chosen = ""; bool big, moved, live, google, fetching; double retryAt, stillAt; (object, object, bool) last; string status = "";
    static List<Site> Sites => Config.Current.SecuritySites;
    readonly PinPad pad = new(e); public override string Name => "Security"; bool Browsing => site.Open || raw.Open; public override bool FullScreen => Browsing || big || pad.Open;
    /// Each camera once: Home Assistant's picture stands for Google's too, until somebody wants to talk.
    public List<Entity> Cameras { get { var t = E.Things; var twins = t.Select(Twin).OfType<Entity>().Select(x => x.Id).ToHashSet(); return t.Where(Direct).Concat(t.Where(x => x.Domain == "live")).Concat(t.Where(x => x.Domain == "camera" && !Direct(x))).Where(x => !twins.Contains(x.Id)).ToList(); } }
    Entity? Twin(Entity? c) => Direct(c) && E.Home.Connected && Doubles.Twin(c!, E.Things.Where(x => !x.FromGoogle).Concat(G.Entities)) is { } g && Streams(g) ? g : null;
    /// Talking goes through Google Home, which is opened only for that. Until its picture is there, Home Assistant's stays.
    bool CanTalk(Entity? c) => Direct(c) && !silent.Contains(c!.Id) && (Twin(c) is not null || c.Nest && Config.Current.GoogleSeen);
    bool voice, spoke; double voiceAt, liveAt; readonly HashSet<string> silent = []; string showing = ""; // cameras that turned out not to talk
    void Quiet() { if (!voice) return; voice = spoke = false; liveAt = 0; if (google) { G.Talk(false); G.Hear(false); } }
    /// Google Home runs only while this page needs it. A big picture of a doorbell already warms it up: nobody should wait at the door.
    void Sync() { if ((E.UsesGoogle || voice || raw.Open || big && CanTalk(Picked)) is var want && want != google) G.Use(google = want); }
    /// Its live picture comes through Home Assistant.
    static bool Direct(Entity? c) => c is { Domain: "camera", FromGoogle: false, DeviceClass: "webrtc" };
    static string Title(Entity x, List<Entity> all) => x.FromGoogle && all.Any(y => !y.FromGoogle && y.Name.Equals(x.Name, StringComparison.OrdinalIgnoreCase)) ? x.Name + " (Google)" : x.Name;
    public Entity? Picked => Cameras is { Count: > 0 } c ? c.FirstOrDefault(x => x.Id == chosen) ?? c[0] : null;
    /// The one that is showing: Google's side of it while talking to the door.
    Entity? Chosen => Picked is { } p ? voice && G.CameraLive && Twin(p) is { } g ? g : p : null;
    static bool Streams(Entity? c) => c is { Domain: "live" } or { Domain: "camera", DeviceClass: "stream", FromGoogle: true } && c.State != "off";
    List<Entity> Side => E.Things.Where(x => x.Guards).OrderBy(x => x.Alert ? 0 : x.Domain switch { "lock" => 1, "alarm_control_panel" => 2, "cover" => 3, "light" or "switch" => 4, "siren" or "valve" => 5, _ => 6 }).ToList();
    string Status => string.Join("  ", E.Homes.Select(h => h.Status)); bool HasPicture => seen > 0 && capture is not null || still is not null;
    public override int WaitMs => tiles.Moving && !Browsing ? 12 : site.Open ? site.WaitMs : raw.Open ? raw.WaitMs : pad.Open ? pad.WaitMs : voice && !spoke || pad.Confirm != "" || Chosen is { FromGoogle: false, DeviceClass: "stream" } ? 300 : capture is null && (Direct(Chosen) ? E.Live.Live : G.CameraLive) ? 200 : 60000;
    public override void Enter() { Sync(); retryAt = 0; site.Enter(); raw.Enter(); }
    public override void Leave() { Shut(); E.Live.Show(null); pad.Leave(); StopCapture(); site.Leave(); raw.Close(); if (google) G.Use(false); google = false; }
    void StopCapture() { capture?.Dispose(); capture = null; seen = 0; still?.Dispose(); still = null; }
    void ShowGoogle() { Shut(); StopCapture(); E.Live.Show(null); if (!google) G.Use(google = true); G.ShowCamera(null); raw.Show(new Site("Google Home", "")); }
    void ShowSite(Site s) { Shut(); StopCapture(); E.Live.Show(null); G.ShowCamera(null); site.Show(s); }

    public override bool Tick()
    {
        Sync(); if (site.Open) return site.Tick(); if (raw.Open) return raw.Tick();
        bool c = pad.Tick(); if (pad.Open) return c;
        c |= last != E.ThingsStamp || status != Status || live != G.CameraLive || near != (E.Live.Live, E.Live.Hearing, E.Live.Problem); near = (E.Live.Live, E.Live.Hearing, E.Live.Problem); last = E.ThingsStamp; status = Status; live = G.CameraLive;
        c |= tiles.Tick(MaxScroll(Side.Count)) | call != G.Call; call = G.Call;
        var cam = Chosen; if (google) G.ShowCamera(voice && Twin(Picked) is { } other ? other.Id : Streams(cam) ? cam!.Id : null); if (showing != (cam?.Id ?? "")) { showing = cam?.Id ?? ""; StopCapture(); retryAt = 0; c = true; } bool direct = Direct(cam); E.Live.Show(direct ? cam!.Id : null); bool ready = direct ? E.Live.Live : live && Streams(cam);
        if (voice && G.CameraLive && G.Call.Talk) spoke = true;
        else if (voice && !spoke)
        {
            if (G.CameraLive && liveAt == 0) liveAt = Engine.Now;
            if (liveAt > 0 && Engine.Now - liveAt > 5) { silent.Add(Picked?.Id ?? ""); Quiet(); c = true; E.Toast("This camera cannot talk", 2.5); }
            else if (liveAt == 0 && Engine.Now - voiceAt > 30) { string why = G.SignedOut ? G.Status : "Google Home did not answer"; Quiet(); c = true; E.Toast(why, 3); }
        }
        if (capture is { Closed: true } || capture is not null && !ready) { StopCapture(); c = true; }
        if (capture is null && ready && Engine.Now >= retryAt) { retryAt = Engine.Now + .4; try { capture = new WindowCapture(direct ? E.Live.Web.CaptureHandle : G.Web.CaptureHandle, E.Wake); } catch (Exception x) { Log.Write("camera capture: " + x.Message); } }
        if (capture is not null && capture.FrameId != seen) { seen = capture.FrameId; c = true; }
        if (cam is { FromGoogle: false, DeviceClass: "stream" } && !fetching && Engine.Now - stillAt > 1) { fetching = true; stillAt = Engine.Now; _ = Task.Run(() => Fetch(cam)); }
        return c;
    }
    /// Home Assistant hands out single pictures: a new one each second while this page is open.
    async Task Fetch(Entity cam)
    {
        SKImage? got = null; try { got = SKImage.FromEncodedData(await HomeAssistant.Picture(cam)); } catch (Exception x) when (x is HttpRequestException or TaskCanceledException or UriFormatException) { stillAt = Engine.Now + 5; Log.Write("camera picture: " + x.Message); }
        E.Post(() => { fetching = false; if (got is null) return; if (Chosen?.Id != cam.Id || E.Page != this) { got.Dispose(); return; } still?.Dispose(); still = got; E.Redraw(); });
    }
    bool Wide => Cameras.Count == 0; int Cols => Wide ? 3 : 1; float RowH => Wide ? 100 : 86;
    SKRect Tile(int i) => Wide ? SKRect.Create(12 + i % 3 * 261, 64 + i / 3 * RowH - scroll, 253, 92) : SKRect.Create(SideX, 64 + i * RowH - scroll, SideW, 78);
    int MaxScroll(int n) => (int)Math.Max(0, (n + Cols - 1) / Cols * RowH - (ListEnd - 56));
    static SKRect Link(int i, int n) { float w = (SideW - 8 * (n - 1)) / (float)n; return SKRect.Create(SideX + i * (w + 8), 412, w, 56); }
    List<(string Name, Action Open)> Links { get { var l = Sites.Take(2).Select(s => (s.Name, (Action)(() => ShowSite(s)))).ToList(); if (E.UsesGoogle) l.Insert(0, ("Google", ShowGoogle)); return l; } }
    /// As many names as fit, always with the one that is showing.
    static List<(SKRect R, Entity Cam)> Tabs(List<Entity> cams, Entity? on)
    {
        for (int from = 0; ; from++)
        {
            float x = 24; var l = new List<(SKRect, Entity)>(); foreach (var n in cams.Skip(from)) { float w = Math.Min(200, Draw.Measure(Title(n, cams), 17, true) + 32); if (x + w > 545) break; l.Add((SKRect.Create(x, 416, w, 40), n)); x += w + 8; }
            if (on is null || from >= cams.Count - 1 || l.Any(t => t.Item2.Id == on.Id)) return l;
        }
    }
    void DrawPicture(SKCanvas c) { if (still is null) { capture!.Draw(c, false); return; } float k = Math.Min(800f / still.Width, 480f / still.Height), w = still.Width * k, h = still.Height * k; c.DrawImage(still, SKRect.Create((800 - w) / 2, (480 - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); }

    public override void Paint(SKCanvas c)
    {
        if (site.Open) { site.Paint(c); return; } if (raw.Open) { raw.Paint(c); return; } if (pad.Open) { pad.Paint(c); return; }
        var cams = Cameras; var cam = Chosen; var side = Side;
        if (big) { if (HasPicture) DrawPicture(c); else c.Label(cam is null ? "" : "Opening the camera…", 400, 236, 24, Draw.Text, true, SKTextAlign.Center); if (!bare) PaintControls(c, cam); return; }
        if (!Wide)
        {
            c.Box(Picture, Draw.Panel, 14);
            if (HasPicture) { c.Save(); using var rr = new SKRoundRect(Picture, 14); c.ClipRoundRect(rr, antialias: true); float k = Picture.Height / 480; c.Translate(Picture.MidX - 400 * k, Picture.Top); c.Scale(k); DrawPicture(c); c.Restore(); }
            else { c.Glyph(Icons.Camera, Picture.MidX, 190, 44, Draw.Dim); c.Label(cam!.State == "off" ? $"{cam.Name} is off" : Direct(cam) && E.Live.Problem != "" ? E.Live.Problem + ". Tap to try again." : Streams(cam) || !cam.FromGoogle ? "Opening the camera…" : "No live picture for this camera", Picture.MidX, 258, 21, Draw.Text, true, SKTextAlign.Center, 500); }
            foreach (var (r, t) in Tabs(cams, Picked)) { bool on = t.Id == Picked!.Id; c.Box(r, on ? cams.Count > 1 ? Draw.Accent : new SKColor(0x12, 0x14, 0x17, 0xC8) : new SKColor(0x2B, 0x2F, 0x36, 0xE0), 20); c.Label(Title(t, cams), r.MidX, r.MidY + 6, 17, on && cams.Count > 1 ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 20); }
        }
        else if (side.Count == 0) { c.Glyph(Icons.Shield, 400, 150, 56, Draw.Accent); c.Label(E.Things.Count > 0 ? "Nothing to watch yet" : status, 400, 234, 26, Draw.Text, true, SKTextAlign.Center, 740); c.Label("Cameras, locks, doors and detectors appear here by themselves.", 400, 270, 19, Draw.Dim, false, SKTextAlign.Center, 740); }
        c.Save(); c.ClipRect(new SKRect(0, 58, 800, ListEnd)); for (int i = 0; i < side.Count; i++) { var r = Tile(i); if (r.Bottom > 58 && r.Top < ListEnd) HomePage.PaintTile(c, r, side[i], pad.Confirm == side[i].Id, null); } c.Restore();
        if (MaxScroll(side.Count) is > 0 and var max) { float h = ListEnd - 64, bar = h * h / (h + max); c.Box(SKRect.Create(793, 64 + (h - bar) * scroll / max, 4, bar), Draw.Line, 2); }
        var links = Links; for (int i = 0; i < links.Count; i++) { var r = Link(i, links.Count); c.Box(r, Draw.Raised); c.Label(links[i].Name, r.MidX, r.MidY + 6, 17, Draw.Text, true, SKTextAlign.Center, r.Width - 12); }
    }
    public override bool Reselect() { if (site.Open) site.Close(); else if (raw.Open) raw.Close(); else if (pad.Open) pad.Close(); else if (big) Shut(); else return false; E.Redraw(); return true; }
    public override void Touch(TouchEvent t)
    {
        if (site.Open) { site.Touch(t); return; } if (raw.Open) { raw.Touch(t); return; } if (pad.Open) { pad.Touch(t); return; }
        E.Redraw(); if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; moved = false; if (big) Press(t); else tiles.Down(); return; }
        bool list = !big && downY < ListEnd && (Wide || downX >= SideX - 6); if (Math.Abs(t.X - downX) > 18 || Math.Abs(t.Y - downY) > 14) moved = true;
        if (t.Phase == TouchPhase.Move) { if (list && moved) tiles.Move(downY - t.Y, MaxScroll(Side.Count)); return; }
        if (!big) tiles.Up(); if (talking) { talking = false; G.Talk(false); return; } var cams = Cameras;
        if (big && consumed) return;
        if (big && !moved) { if (replies) replies = false; else bare = !bare; return; }
        if (big) { if (Math.Abs(t.X - downX) > 80 && cams.Count > 1) { int at = cams.FindIndex(x => x.Id == Picked!.Id); Choose(cams[(at + (t.X < downX ? 1 : cams.Count - 1)) % cams.Count]); } return; }
        if (!Wide && Picture.Contains(downX, downY))
        {
            if (moved && Math.Abs(t.X - downX) > 80 && cams.Count > 1) { int at = cams.FindIndex(x => x.Id == Picked!.Id); Choose(cams[(at + (t.X < downX ? 1 : cams.Count - 1)) % cams.Count]); return; }
            foreach (var (r, k) in Tabs(cams, Picked)) if (downY > 404 && downX >= r.Left - 4 && downX <= r.Right + 4) { Choose(k); return; }
            if (!HasPicture && Direct(Chosen)) E.Live.Again();
            if (HasPicture) { big = true; bare = replies = false; } return;
        }
        if (moved) return; if (list) { var side = Side; for (int i = 0; i < side.Count; i++) if (Tile(i).Contains(downX, downY)) { pad.Press(side[i]); return; } return; }
        var links = Links; for (int i = 0; i < links.Count; i++) if (Link(i, links.Count).Contains(downX, downY)) { links[i].Open(); return; }
    }
    (bool, bool, bool, bool) call; (bool, bool, string) near; bool consumed;
    /// Leaves the big picture: nothing keeps listening or talking behind it.
    void Shut() { Quiet(); E.Live.Hear(false); if (big && google) { G.Talk(false); G.Hear(false); } big = replies = talking = false; }

    // ---- the controls over the big picture: only what this camera can do
    static readonly SKColor glass = new(0x1D, 0x20, 0x25, 0xE0);
    List<Entity> LightsOf(Entity? cam) => cam is null ? [] : E.Things.Where(x => x.DeviceClass == "camera" && x.Domain is "light" or "switch" && (x.Id.Contains("/" + cam.Name + " ")) || !x.FromGoogle && x.Domain is "light" or "switch" && x.Name.StartsWith(cam.Name + " ", StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
    List<(string Key, string Text, string Icon, bool On)> Controls(Entity? cam)
    {
        var l = new List<(string, string, string, bool)>(); var k = G.Call; bool here = Streams(cam) && G.CameraLive;
        if (Direct(cam) && E.Live is { Live: true, Sound: true, Hearing: var on }) l.Add(("hear", on ? "Sound on" : "Listen", on ? Icons.Volume : Icons.Mute, on)); if (CanTalk(cam)) l.Add(("voice", voice ? "Connecting…" : "Talk or reply", Icons.Mic, voice));
        if (here && k.Sound) l.Add(("hear", k.Hearing ? "Sound on" : "Listen", k.Hearing ? Icons.Volume : Icons.Mute, k.Hearing));
        if (here && k.Talk) { l.Add(("talk", k.Talking ? "Talking" : "Hold to talk", Icons.Mic, k.Talking || talking)); if (Config.Current.Replies.Count > 0) l.Add(("reply", "Reply", Icons.Reply, replies)); }
        foreach (var x in LightsOf(cam)) l.Add((x.Id, x.Name.StartsWith(cam!.Name + " ", StringComparison.OrdinalIgnoreCase) ? x.Name[(cam.Name.Length + 1)..] : x.Name, HomePage.Glyph(x), x.On)); return l;
    }
    static SKRect Control(int i, int n) { float w = Math.Min(240, (776 - 8 * (n - 1)) / (float)n), x = 400 - (w * n + 8 * (n - 1)) / 2; return SKRect.Create(x + i * (w + 8), 404, w, 64); }
    static SKRect ReplyBox(int i, int n) => SKRect.Create(120, 394 - (n - i) * 68, 560, 60);
    void PaintControls(SKCanvas c, Entity? cam)
    {
        VideoPage.PaintCorner(c, false); if (cam is not null) { float w = Draw.Measure(cam.Name, 19, true) + 36; c.Box(SKRect.Create(12, 10, w, 42), glass, 21); c.Label(cam.Name, 30, 38, 19, Draw.Text, true); }
        var l = Controls(cam); for (int i = 0; i < l.Count; i++) { var r = Control(i, l.Count); var ink = l[i].On ? Draw.OnAccent : Draw.Text; c.Box(r, l[i].On ? Draw.Accent : glass, 20); float w = Draw.Measure(l[i].Text, 19, true), x = r.MidX - (w + 34) / 2; c.Glyph(l[i].Icon, x + 12, r.MidY, 24, ink); c.Label(l[i].Text, x + 34, r.MidY + 7, 19, ink, true, max: r.Width - 50); }
        if (replies) { var s = Config.Current.Replies.Take(4).ToList(); for (int i = 0; i < s.Count; i++) { var r = ReplyBox(i, s.Count); c.Box(r, new SKColor(0x2B, 0x2F, 0x36, 0xF4), 18); c.Label(s[i], r.MidX, r.MidY + 7, 20, Draw.Text, true, SKTextAlign.Center, r.Width - 24); } }
    }
    /// A finger came down on the big picture. Talking lasts as long as it stays down.
    void Press(TouchEvent t)
    {
        consumed = true; if (t.X > 730 && t.Y < 64) { Shut(); return; } if (bare) { consumed = false; return; }
        if (replies) { var s = Config.Current.Replies.Take(4).ToList(); for (int i = 0; i < s.Count; i++) if (ReplyBox(i, s.Count).Contains(t.X, t.Y)) { replies = false; string text = s[i]; E.Toast("Saying: " + text, 3); _ = G.Say(text).ContinueWith(x => { Log.Write("reply: " + x.Exception!.InnerException!.Message); E.Toast("Windows has no voice for this"); }, TaskContinuationOptions.OnlyOnFaulted); return; } }
        var cam = Chosen; var l = Controls(cam); for (int i = 0; i < l.Count; i++) if (t.Y > 390 && SKRect.Inflate(Control(i, l.Count), 5, 20).Contains(t.X, t.Y))
            {
                switch (l[i].Key)
                {
                    case "hear": if (Direct(cam)) E.Live.Hear(!E.Live.Hearing); else G.Hear(!G.Call.Hearing); break;
                    case "talk": if (E.Audio.State.Mic is { Muted: true }) E.Toast("Your microphone is muted", 2.5); else { talking = true; G.Talk(true); } break;
                    case "voice": if (voice) Quiet(); else { voice = true; spoke = false; liveAt = 0; voiceAt = Engine.Now; Sync(); } break;
                    case "reply": replies = !replies; break;
                    default: if (LightsOf(cam).FirstOrDefault(x => x.Id == l[i].Key) is { } light) pad.Press(light); break;
                }
                return;
            }
        consumed = t.Y > 390 && l.Count > 0; // a miss beside the buttons does nothing
    }
    /// The doorbell rang: its camera, over the whole screen.
    public void Answer(string cam) { if (Cameras.FirstOrDefault(x => x.Id == cam) is not { } c) return; if (site.Open) site.Close(); if (raw.Open) raw.Close(); if (pad.Open) pad.Close(); Choose(c); big = true; bare = replies = false; E.Redraw(); }
    void Choose(Entity cam) { if (Picked?.Id == cam.Id) return; replies = false; Quiet(); chosen = cam.Id; StopCapture(); stillAt = 0; }
}
