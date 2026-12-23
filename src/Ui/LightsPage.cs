using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Light strip, buttons, knob rings and screen: an effect, a colour, speed and brightness for each.
sealed class LightsPage(Engine e) : Page(e)
{
    public override string Name => "Lights"; public override bool FullScreen => true;
    public override bool Tick() => false;
    static readonly string[] zones = ["Strip", "Buttons", "Knobs", "Screen"]; int zone; string drag = "";
    /// Empty = the theme colour. Strong LED colours, not screen colours.
    static readonly string[] colours = ["", "#FF0000", "#FF5000", "#FFB000", "#00FF30", "#00FFC0", "#0080FF", "#2000FF", "#A000FF", "#FFFFFF"];
    static SKRect Zone(int i) => SKRect.Create(24 + i * 158, 14, 150, 50);
    static SKRect Effect(int i) => SKRect.Create(24 + i % 5 * 152, 100 + i / 5 * 58, 144, 50);
    static SKRect Swatch(int i) => SKRect.Create(24 + i * 76, 250, 68, 52);
    static SKRect Theme(int i) => SKRect.Create(24 + i * 126, 100, 118, 84);
    static readonly SKRect Speed = new(24, 348, 392, 384), Bright = new(408, 348, 776, 384), Panel = new(24, 250, 776, 286), Red = new(24, 408, 776, 460), Tune = new(24, 330, 776, 392);

    string[] Effects => zone switch { 0 => LightShow.StripEffects, 1 => LightShow.ButtonEffects, _ => LightShow.RingEffects };
    string Now { get { var g = Config.Current; return LightShow.Known(zone switch { 0 => g.LightStrip, 1 => g.ButtonLights, _ => g.RingLights }, Effects); } }
    string Colour { get { var g = Config.Current; return zone switch { 0 => g.StripColour, 1 => g.ButtonColour, _ => g.RingColour }; } }

    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); var g = Config.Current; c.Glyph(Icons.Close, 756, 40, 24, Draw.Text);
        for (int i = 0; i < 4; i++) { var r = Zone(i); c.Box(r, i == zone ? Draw.Accent : Draw.Raised, 25); c.Label(zones[i], r.MidX, r.MidY + 7, 19, i == zone ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        if (zone == 3)
        {
            for (int i = 0; i < Themes.All.Length; i++) { var th = Themes.All[i]; var r = Theme(i); c.Box(r, th.Colour); if (th.Name == Themes.Current.Name) c.Glyph(Icons.Check, r.MidX, r.MidY - 10, 24, Draw.OnAccent); c.Label(th.Name, r.MidX, r.Bottom - 12, 16, Draw.OnAccent, true, SKTextAlign.Center); }
            Slider(c, Panel, "Screen brightness", $"{g.ScreenBrightness}%", (g.ScreenBrightness - 25) / 75f);
            c.Box(Tune, Draw.Raised); c.Label("Picture timing", 44, 369, 20, Draw.Text, true); c.Label(g.SteadyPictures ? $"Tuned to {g.MaxFps:0.00} a second" : "Lines across moving pictures? Tune them here", 756, 368, 17, Draw.Dim, false, SKTextAlign.Right);
            Switch(c, "Dim when nobody is here, off with the PC's screens", g.RestWhenAway); return;
        }
        c.Label("Effect", 24, 90, 17, Draw.Dim); string now = Now;
        for (int i = 0; i < Effects.Length; i++) { var r = Effect(i); bool on = Effects[i] == now; c.Box(r, on ? Draw.Accent : Draw.Raised); c.Label(Effects[i] == "Page" ? "Show the page" : Effects[i], r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 8); }
        if (LightShow.HasColour(now))
        {
            c.Label("Colour", 24, 240, 17, Draw.Dim);
            for (int i = 0; i < colours.Length; i++) { var r = Swatch(i); c.Box(r, colours[i] == "" ? Draw.Accent : SKColor.Parse(colours[i])); if (colours[i] == Colour) c.Glyph(Icons.Check, r.MidX, r.MidY, 22, colours[i] is "#2000FF" or "#A000FF" or "#FF0000" ? SKColors.White : Draw.OnAccent); else if (colours[i] == "") c.Label("Theme", r.MidX, r.MidY + 5, 15, Draw.OnAccent, true, SKTextAlign.Center); }
        }
        if (now == "Windows") c.Wrapped("Follows Settings > Personalisation > Dynamic Lighting in Windows, together with your other lights.", 24, 262, 18, Draw.Dim, 740, 2, 24);
        else if (now == "Leave as is") c.Wrapped("The strip keeps whatever it was last told.", 24, 262, 18, Draw.Dim, 740, 2, 24);
        if (LightShow.Moves(now) && now != "Music") Slider(c, Speed, "Speed", g.LightSpeed.ToString(), (g.LightSpeed - 1) / 9f);
        if (now is not ("Off" or "Windows" or "Leave as is")) Slider(c, Bright, "Brightness, all lights", $"{g.LightBrightness}%", (g.LightBrightness - 10) / 90f);
        if (zone == 0) Switch(c, "Turn the strip red while the mic is muted", g.RedWhenMuted);
    }
    static void Switch(SKCanvas c, string text, bool on)
    {
        c.Box(Red, Draw.Panel); c.Label(text, 44, 441, 19, Draw.Text); var s = new SKRect(702, 418, 758, 450); c.Box(s, on ? Draw.Accent : Draw.Line, 16); c.DrawCircle(on ? 742 : 718, 434, 12, Draw.Fill(on ? Draw.OnAccent : Draw.Text));
    }
    static void Slider(SKCanvas c, SKRect r, string name, string value, float at)
    {
        c.Label(name, r.Left, r.Top - 10, 17, Draw.Dim); c.Label(value, r.Right, r.Top - 10, 17, Draw.Text, true, SKTextAlign.Right); c.Box(r, Draw.Raised, 12);
        c.Save(); using var rr = new SKRoundRect(r, 12); c.ClipRoundRect(rr, antialias: true); c.DrawRect(r.Left, r.Top, Math.Max(10, r.Width * at), r.Height, Draw.Fill(Draw.Accent)); c.Restore();
    }

    public override void Touch(TouchEvent t)
    {
        E.Redraw(); var g = Config.Current;
        if (t.Phase == TouchPhase.Down)
        {
            bool On(SKRect r) => t.X >= r.Left - 8 && t.X <= r.Right + 8 && t.Y >= r.Top - 12 && t.Y <= r.Bottom + 10; string now = Now;
            drag = zone == 3 ? On(Panel) ? "screen" : "" : On(Speed) && LightShow.Moves(now) && now != "Music" ? "speed" : On(Bright) && now is not ("Off" or "Windows" or "Leave as is") ? "bright" : "";
        }
        if (drag != "")
        {
            var r = drag switch { "speed" => Speed, "bright" => Bright, _ => Panel }; float k = Math.Clamp((t.X - r.Left) / r.Width, 0, 1); if (t.Phase == TouchPhase.Up) { drag = ""; Config.Save(); return; }
            if (drag == "speed") g.LightSpeed = 1 + (int)Math.Round(k * 9); else if (drag == "bright") g.LightBrightness = 10 + (int)Math.Round(k * 18) * 5; else if (25 + (int)Math.Round(k * 75) is var v && v != g.ScreenBrightness) { g.ScreenBrightness = v; E.Deck.Send(Protocol.Display((byte)v)); }
            E.Lights(); return;
        }
        if (t.Phase != TouchPhase.Down) return; if (t.X > 700 && t.Y < 80) { E.Back(); return; }
        for (int i = 0; i < 4; i++) if (Zone(i).Contains(t.X, t.Y)) { zone = i; return; }
        if (zone == 3) { for (int i = 0; i < Themes.All.Length; i++) if (Theme(i).Contains(t.X, t.Y)) g.Theme = Themes.All[i].Name; if (Tune.Contains(t.X, t.Y)) { E.OpenTuning(); return; } if (Red.Contains(t.X, t.Y)) g.RestWhenAway = !g.RestWhenAway; }
        else
        {
            for (int i = 0; i < Effects.Length; i++) if (Effect(i).Contains(t.X, t.Y)) { if (zone == 0) g.LightStrip = Effects[i]; else if (zone == 1) g.ButtonLights = Effects[i]; else g.RingLights = Effects[i]; }
            if (LightShow.HasColour(Now)) for (int i = 0; i < colours.Length; i++) if (Swatch(i).Contains(t.X, t.Y)) { if (zone == 0) g.StripColour = colours[i]; else if (zone == 1) g.ButtonColour = colours[i]; else g.RingColour = colours[i]; }
            if (zone == 0 && Red.Contains(t.X, t.Y)) g.RedWhenMuted = !g.RedWhenMuted;
        }
        Config.Save(); E.Lights();
    }
}

/// The deck cannot tell the PC when its screen refreshes, so a picture that lands in the middle of a refresh shows as a
/// line. Only an eye can see that: this page moves bars across and lets the knobs match the rhythm to the screen.
sealed class TuningPage(Engine e) : Page(e)
{
    public override string Name => "Picture timing"; public override bool FullScreen => true; public override int WaitMs => 10;
    double rate, was; bool wasSteady, kept; int step;
    public override void Enter() { was = Config.Current.MaxFps; wasSteady = Config.Current.SteadyPictures; rate = was; kept = false; Config.Current.SteadyPictures = true; }
    public override void Leave() { if (!kept) { Config.Current.MaxFps = was; Config.Current.SteadyPictures = wasSteady; } }
    public override bool Tick() => true;
    static SKRect Button(int i) => SKRect.Create(24 + i * 191, 408, 179, 56);
    public override void Paint(SKCanvas c)
    {
        step = (step + 14) % 200; c.Clear(new SKColor(0x20, 0x22, 0x26)); for (int x = step - 200; x < 800; x += 200) c.DrawRect(x, 0, 70, 480, Draw.Fill(new SKColor(0xD8, 0xD4, 0xCC)));
        c.Box(new SKRect(90, 24, 710, 166), new SKColor(0x12, 0x14, 0x17), 16); c.Label($"{rate:0.00} pictures a second", 400, 62, 24, Draw.Text, true, SKTextAlign.Center);
        c.Label("Knobs 1 and 2: turn until the break in the bars stands still", 400, 96, 18, Draw.Text, false, SKTextAlign.Center); c.Label("Knob 3: then move the break off the edge", 400, 122, 18, Draw.Text, false, SKTextAlign.Center); c.Label("Knob 1 is coarse, knob 2 is fine", 400, 150, 16, Draw.Dim, false, SKTextAlign.Center);
        string[] b = ["Keep", "Cancel", "Usual 30", "Calm 20"]; for (int i = 0; i < 4; i++) { var r = Button(i); c.Box(r, i == 0 ? Draw.Accent : Draw.Raised); c.Label(b[i], r.MidX, r.MidY + 7, 19, i == 0 ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    public override bool Knob(int knob, int delta)
    {
        if (knob > 2) return false; if (knob == 2) { E.Nudge(delta * .0008); return true; }
        rate = Math.Clamp(rate + delta * (knob == 0 ? .1 : .01), 15, 33); Config.Current.MaxFps = rate; return true;
    }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase != TouchPhase.Down || t.Y < 396) return; int i = Math.Clamp((t.X - 18) / 191, 0, 3);
        if (i != 1) { kept = true; if (i > 1) { Config.Current.MaxFps = i == 2 ? 30 : 20; Config.Current.SteadyPictures = false; } Config.Save(); } E.Back();
    }
}
