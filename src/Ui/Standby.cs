using System.Diagnostics;
using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// What the deck shows when the hub is not there to draw. The deck cannot run anything itself, but it keeps the last
/// picture it was sent for as long as it has power, so the hub leaves one behind.
static class Standby
{
    static SKColor Mix(SKColor a, SKColor b, float t) => new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    /// Night hills in the theme colour.
    static void Scene(SKCanvas c)
    {
        var night = new SKColor(0x0A, 0x0C, 0x12); var glow = Mix(night, Draw.Accent, .55f);
        using var p = new SKPaint { IsAntialias = true }; using (var sky = SKShader.CreateLinearGradient(new(0, 0), new(0, 390), [night, Mix(night, Draw.Accent, .12f), glow], [0, .55f, 1], SKShaderTileMode.Clamp)) { p.Shader = sky; c.DrawRect(0, 0, 800, 480, p); p.Shader = null; } if (Draw.Grainy) c.DrawRect(0, 0, 800, 480, Draw.Grain);
        var r = new Random(11); for (int i = 0; i < 80; i++) { float y = r.Next(300); p.Color = SKColors.White.WithAlpha((byte)(r.Next(50, 190) * (1 - y / 330))); c.DrawCircle(r.Next(800), y, r.Next(6, 15) / 10f, p); }
        using (var moon = new SKPath()) using (var bite = new SKPath()) { moon.AddCircle(704, 84, 30); bite.AddCircle(690, 76, 27); using var crescent = moon.Op(bite, SKPathOp.Difference); p.Color = Draw.Text; c.DrawPath(crescent, p); }
        for (int k = 0; k < 3; k++)
        {
            using var hill = new SKPath(); hill.MoveTo(0, 480); for (int x = 0; x <= 800; x += 8) hill.LineTo(x, 352 + k * 36 + (float)(Math.Sin(x * (.0075 + k * .002) + k * 2.1) * (26 - k * 5) + Math.Sin(x * .021 + k * 4) * 7)); hill.LineTo(800, 480); hill.Close();
            p.Color = Mix(night, Draw.Accent, .26f - k * .1f); c.DrawPath(hill, p);
        }
    }
    static byte[] Render(Action<SKCanvas> paint)
    {
        using var s = SKSurface.Create(new SKImageInfo(800, 480, SKColorType.Bgra8888, SKAlphaType.Opaque)); paint(s.Canvas); s.Canvas.Flush();
        using var pix = s.PeekPixels(); using var j = pix.Encode(new SKJpegEncoderOptions(90, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)); return j.ToArray();
    }

    public static readonly (string Name, string Value)[] Screens = [("Off", "dark"), ("Night picture", "picture"), ("One of my photos", "photo"), ("My own picture", "own")], Lamps = [("Off", "off"), ("Rings in one colour", "colour"), ("Keep the pattern", "keep")];
    static readonly string[] own = ["standby.jpg", "standby.png"]; public static bool HasOwn => own.Any(n => File.Exists(Path.Combine(Config.Dir, n)));
    /// Takes a copy, so the original may be moved.
    public static bool Own(string file)
    {
        string to = Path.GetExtension(file).ToLowerInvariant() == ".png" ? own[1] : own[0];
        try { using (var img = SKImage.FromEncodedData(File.ReadAllBytes(file))) if (img is null) return false; File.Copy(file, Path.Combine(Config.Dir, to), true); File.Delete(Path.Combine(Config.Dir, to == own[0] ? own[1] : own[0])); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("own picture: " + e.Message); return false; }
    }

    static int turn;
    /// Leaves the deck the way it was asked for: when the PC goes off or to sleep, at signing out and at closing.
    public static void Leave(IDeck deck, string why)
    {
        Interlocked.Increment(ref turn); var g = Config.Current; var c = Themes.Ring; deck.Rest(g.WhenOff == "dark" ? null : Picture(why), g.LightsWhenOff, c.Red, c.Green, c.Blue);
    }
    /// For good: the PC is going off, or the hub is closing. What the deck shows at its next power-on is stored now, as it also stores whatever
    /// colour a ring had when a knob was used, by itself.
    public static void End(IDeck deck, string why) { if (deck.Ended) return; deck.Ended = true; var s = Themes.Start; deck.StartLights(s.Red, s.Green, s.Blue); Leave(deck, why); }
    /// The same for a few seconds, unless the PC really goes off meanwhile.
    public static async Task Try(IDeck deck, double seconds = 8) { await Task.Run(() => Leave(deck, "PC is off")); int mine = turn; await Task.Delay(TimeSpan.FromSeconds(seconds)); if (mine == turn) deck.Unrest(); }

    /// The picture that stays up.
    public static byte[] Picture(string caption) => Render(c =>
    {
        string kind = Config.Current.WhenOff;
        if (kind == "own") foreach (var n in own)
            try
            {
                string f = Path.Combine(Config.Dir, n); if (!File.Exists(f) || SKImage.FromEncodedData(File.ReadAllBytes(f)) is not { } img) continue;
                using (img) { float k = Math.Max(800f / img.Width, 480f / img.Height), w = img.Width * k, h = img.Height * k; c.Clear(SKColors.Black); c.DrawImage(img, SKRect.Create((800 - w) / 2, (480 - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); return; }
            }
            catch (Exception e) { Log.Write($"{n}: {e.Message}"); }
        if (kind == "photo" && Photos.Leave() is { } left && SKImage.FromEncodedData(left) is { } photo) using (photo) { c.DrawImage(photo, 0, 0); return; }
        Scene(c); c.Label(caption, 400, 236, 34, Draw.Text, true, SKTextAlign.Center);
    });

    /// Before anyone has signed in: the usual screen saver, so there is only one.
    public static byte[] SignIn(HubData d) => Render(c => { c.Clear(Draw.Bg); new Saver(d).Paint(c, null, true); });

    /// The lights the hub will show, already before it runs: the same pattern, so nothing changes when it takes over.
    public static LightShow Lights(IDeck deck)
    {
        var show = new LightShow(); deck.NextLight = held => show.Next(Engine.Now, held); deck.Event += e => { if (e is DeckConnected) show.Reset(); else if (e is KnobTurned t) show.Turned(t.Knob, Engine.Now); }; Shine(show, deck); return show;
    }
    static void Shine(LightShow show, IDeck deck) { show.Update(new(-1, false, false, Engine.Now, 0, (false, null, 0, 0)), Config.Current, Themes.Current.Led); deck.Relight(); }

    static bool Running(string name, Func<int, bool> session) { bool any = false; foreach (var p in Process.GetProcessesByName(name)) using (p) try { any |= session(p.SessionId); } catch (InvalidOperationException) { } return any; }
    /// The sign-in clock below, which must let go of the deck before the hub takes it.
    public static bool SignInClockRunning => Process.GetCurrentProcess().SessionId != 0 && Running("Knobwave", s => s == 0);

    /// Runs before anyone has signed in, from a scheduled task that uses the owner's account without admin rights.
    /// It shows nothing private, and leaves as soon as the real hub starts.
    public static void SignInClock()
    {
        static bool Hub() => Running("Knobwave", s => s != 0);
        for (int i = 0; i < 30 && Hub(); i++) Thread.Sleep(1000); // signing out: the old hub is still closing
        if (Hub()) return;
        Log.Write("sign-in clock started");
        using var data = new HubData(signedIn: false) { Wanted = true }; using var deck = new UsbDeck(); int minute = -1, version = -1; double desktop = -1, looked = -1; bool lit = false; int frames = 0; var show = Lights(deck);
        while (true)
        {
            Shine(show, deck); if (Engine.Now - looked < 1) { Thread.Sleep(show.Animated ? (int)Math.Clamp(show.Every * 1000, 20, 250) : 250); continue; } looked = Engine.Now; if (Hub()) break;
            // Signed in, but the hub was not set to start: leave the picture and stop.
            if (Running("explorer", s => s != 0)) { if (desktop < 0) desktop = Engine.Now; else if (Engine.Now - desktop > 60) { Leave(deck, "Knobwave is closed"); break; } } else desktop = -1;
            if (!deck.Connected) { lit = false; minute = -1; }
            else
            {
                if (!lit) { lit = true; deck.Send(Protocol.Display((byte)Math.Max(25, Config.Current.ScreenBrightness * 6 / 10))); }
                if (DateTime.Now.Minute != minute || version != data.Version) { minute = DateTime.Now.Minute; version = data.Version; deck.SendFrame(SignIn(data)); frames++; }
            }
        }
        deck.KeepPicture = true; Log.Write($"sign-in clock stopped after {frames} pictures");
    }
}
