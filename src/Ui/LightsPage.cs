using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Light strip, buttons and knob rings: an effect, a colour, speed and brightness for each. And the display: how bright, and when it dims.
sealed class LightsPage(Engine e) : Page(e)
{
    public override string Name => "Lights"; public override bool FullScreen => true;
    public override bool Tick() => false;
    static readonly string[] zones = ["Strip", "Buttons", "Knobs", "Display"]; int zone; public void Show(bool display) { if (display) zone = 3; else if (zone == 3) zone = 0; } string drag = "";
    /// Empty = the theme colour. Strong LED colours, not screen colours.
    static readonly string[] colours = ["", "#FF0000", "#FF5000", "#FFB000", "#00FF30", "#00FFC0", "#0080FF", "#2000FF", "#A000FF", "#FFFFFF"];
    static SKRect Zone(int i) => SKRect.Create(24 + i * 158, 14, 150, 50);
    static SKRect Effect(int i) => SKRect.Create(24 + i % 5 * 152, 100 + i / 5 * 58, 144, 50);
    static SKRect Swatch(int i) => SKRect.Create(24 + i * 76, 250, 68, 52);
    static SKRect Theme(int i) => SKRect.Create(24 + i * 60, 396, 52, 56);
    static readonly (string Name, double Minutes)[] waits = [("Never", 0), ("30 s", .5), ("1 min", 1), ("2 min", 2), ("5 min", 5), ("10 min", 10)];
    static SKRect Wait(int i) => SKRect.Create(24 + i * 126, 176, 118, 46);
    static readonly SKRect Speed = new(24, 348, 392, 384), Bright = new(408, 348, 776, 384), Full = new(24, 104, 776, 138), Low = new(24, 262, 776, 296), Red = new(24, 408, 776, 460), InUse = new(24, 318, 396, 370), Off = new(404, 318, 776, 370), Tune = new(392, 396, 580, 452), Wipe = new(588, 396, 776, 452);

    string[] Effects => zone switch { 0 => LightShow.StripEffects, 1 => LightShow.ButtonEffects, _ => LightShow.RingEffects };
    string Now { get { var g = Config.Current; return LightShow.Known(zone switch { 0 => g.LightStrip, 1 => g.ButtonLights, _ => g.RingLights }, Effects); } }
    string Colour { get { var g = Config.Current; return zone switch { 0 => g.StripColour, 1 => g.ButtonColour, _ => g.RingColour }; } }

    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); var g = Config.Current; c.Glyph(Icons.Close, 756, 40, 24, Draw.Text);
        for (int i = 0; i < 4; i++) { var r = Zone(i); c.Box(r, i == zone ? Draw.Accent : Draw.Raised, 25); c.Label(zones[i], r.MidX, r.MidY + 7, 19, i == zone ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        if (zone == 3) { Display(c); return; }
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
        if (zone == 0) Switch(c, "Turn the strip red while the mic is muted", g.RedWhenMuted); if (zone == 2) Switch(c, "Light up by itself when the deck powers on", g.StartLights);
    }
    static int Dimmed(Config g) => Math.Max(25, g.ScreenBrightness * g.DimToPercent / 100); // the deck goes no lower than 25
    void Display(SKCanvas c)
    {
        var g = Config.Current; Slider(c, Full, "Brightness", $"{g.ScreenBrightness}%", (g.ScreenBrightness - 25) / 75f);
        c.Label("Dim when not used for", 24, 166, 17, Draw.Dim);
        for (int i = 0; i < waits.Length; i++) { var r = Wait(i); bool on = waits[i].Minutes == g.DimAfterMinutes; c.Box(r, on ? Draw.Accent : Draw.Raised); c.Label(waits[i].Name, r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        Slider(c, Low, "Dimmed to", $"{Dimmed(g)}%", Math.Clamp((g.DimToPercent - 10) / 90f, 0, 1));
        Switch(c, "Dim while I use the PC too", g.DimWhileInUse, InUse); Switch(c, "Off with the PC's screens", g.RestWhenAway, Off);
        for (int i = 0; i < Themes.All.Length; i++) { var th = Themes.All[i]; var r = Theme(i); c.Box(r, th.Colour); if (th.Name == Themes.Current.Name) c.Glyph(Icons.Check, r.MidX, r.MidY, 24, Draw.OnAccent); }
        c.Box(Tune, Draw.Raised); c.Label("Picture timing", Tune.MidX, g.SteadyPictures ? 419 : 424, 18, Draw.Text, true, SKTextAlign.Center); c.Label(g.SteadyPictures ? $"{g.MaxFps:0.00} a second" : "for lines in moving pictures", Tune.MidX, g.SteadyPictures ? 440 : 443, 13, Draw.Dim, false, SKTextAlign.Center);
        c.Box(Wipe, Draw.Raised); c.Label("Clean screen", Wipe.MidX, 424, 18, Draw.Text, true, SKTextAlign.Center); c.Label("no touch for 20 seconds", Wipe.MidX, 443, 13, Draw.Dim, false, SKTextAlign.Center);
    }
    static void Switch(SKCanvas c, string text, bool on, SKRect? at = null)
    {
        var r = at ?? Red; c.Box(r, Draw.Panel); c.Label(text, r.Left + 20, r.MidY + 7, at is null ? 19 : 17, Draw.Text); var s = new SKRect(r.Right - 74, r.MidY - 16, r.Right - 18, r.MidY + 16); c.Box(s, on ? Draw.Accent : Draw.Line, 16); c.DrawCircle(on ? s.Right - 16 : s.Left + 16, r.MidY, 12, Draw.Fill(on ? Draw.OnAccent : Draw.Text));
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
            drag = zone == 3 ? On(Full) ? "screen" : On(Low) ? "low" : "" : On(Speed) && LightShow.Moves(now) && now != "Music" ? "speed" : On(Bright) && now is not ("Off" or "Windows" or "Leave as is") ? "bright" : "";
        }
        if (drag != "")
        {
            var r = drag switch { "speed" => Speed, "bright" => Bright, "low" => Low, _ => Full }; float k = Math.Clamp((t.X - r.Left) / r.Width, 0, 1); if (t.Phase == TouchPhase.Up) { if (drag == "low") E.Brightness(); drag = ""; Config.Save(); return; }
            if (drag == "speed") g.LightSpeed = 1 + (int)Math.Round(k * 9); else if (drag == "bright") g.LightBrightness = 10 + (int)Math.Round(k * 18) * 5; else if (drag == "low") { int p = 10 + (int)Math.Round(k * 18) * 5; if (p != g.DimToPercent) { g.DimToPercent = p; E.Deck.Send(Protocol.Display((byte)Dimmed(g))); } return; } /* the screen shows it while you slide */ else if (25 + (int)Math.Round(k * 75) is var v && v != g.ScreenBrightness) { g.ScreenBrightness = v; E.Deck.Send(Protocol.Display((byte)v)); }
            E.Lights(); return;
        }
        if (t.Phase != TouchPhase.Down) return; if (t.X > 700 && t.Y < 80) { E.Back(); return; }
        for (int i = 0; i < 4; i++) if (Zone(i).Contains(t.X, t.Y)) { zone = i; return; }
        if (zone == 3) { for (int i = 0; i < Themes.All.Length; i++) if (Theme(i).Contains(t.X, t.Y)) g.Theme = Themes.All[i].Name; if (Tune.Contains(t.X, t.Y)) { E.OpenTuning(); return; } if (Wipe.Contains(t.X, t.Y)) { E.Clean(); return; } for (int i = 0; i < waits.Length; i++) if (Wait(i).Contains(t.X, t.Y)) g.DimAfterMinutes = waits[i].Minutes; if (InUse.Contains(t.X, t.Y)) g.DimWhileInUse = !g.DimWhileInUse; if (Off.Contains(t.X, t.Y)) g.RestWhenAway = !g.RestWhenAway; }
        else
        {
            for (int i = 0; i < Effects.Length; i++) if (Effect(i).Contains(t.X, t.Y)) { if (zone == 0) g.LightStrip = Effects[i]; else if (zone == 1) g.ButtonLights = Effects[i]; else g.RingLights = Effects[i]; }
            if (LightShow.HasColour(Now)) for (int i = 0; i < colours.Length; i++) if (Swatch(i).Contains(t.X, t.Y)) { if (zone == 0) g.StripColour = colours[i]; else if (zone == 1) g.ButtonColour = colours[i]; else g.RingColour = colours[i]; }
            if (zone == 0 && Red.Contains(t.X, t.Y)) g.RedWhenMuted = !g.RedWhenMuted;
            if (zone == 2 && Red.Contains(t.X, t.Y)) { g.StartLights = !g.StartLights; var s = Themes.Start; Task.Run(() => E.Deck.StartLights(s.Red, s.Green, s.Blue)); }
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
    static SKRect Button(int i) => SKRect.Create(24 + i * 191, 408, 179, 56); static readonly SKRect More = new(250, 200, 550, 256);
    public override void Paint(SKCanvas c)
    {
        step = (step + 14) % 200; c.Clear(new SKColor(0x20, 0x22, 0x26)); for (int x = step - 200; x < 800; x += 200) c.DrawRect(x, 0, 70, 480, Draw.Fill(new SKColor(0xD8, 0xD4, 0xCC)));
        c.Box(new SKRect(90, 24, 710, 166), new SKColor(0x12, 0x14, 0x17), 16); c.Label($"{rate:0.00} pictures a second", 400, 62, 24, Draw.Text, true, SKTextAlign.Center);
        c.Label("Knobs 1 and 2: turn until the break in the bars stands still", 400, 96, 18, Draw.Text, false, SKTextAlign.Center); c.Label("Knob 3: then move the break off the edge", 400, 122, 18, Draw.Text, false, SKTextAlign.Center); c.Label("Knob 1 is coarse, knob 2 is fine", 400, 150, 16, Draw.Dim, false, SKTextAlign.Center);
        c.Box(More, Draw.Raised); c.Label("Compare text and shades", More.MidX, More.MidY + 7, 19, Draw.Text, true, SKTextAlign.Center);
        string[] b = ["Keep", "Cancel", "Usual 30", "Calm 20"]; for (int i = 0; i < 4; i++) { var r = Button(i); c.Box(r, i == 0 ? Draw.Accent : Draw.Raised); c.Label(b[i], r.MidX, r.MidY + 7, 19, i == 0 ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    public override bool Knob(int knob, int delta)
    {
        if (knob > 2) return false; if (knob == 2) { E.Nudge(delta * .0008); return true; }
        rate = Math.Clamp(rate + delta * (knob == 0 ? .1 : .01), 15, 33); Config.Current.MaxFps = rate; return true;
    }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down && More.Contains(t.X, t.Y)) { E.OpenCompare(); return; } if (t.Phase != TouchPhase.Down || t.Y < 396) return; int i = Math.Clamp((t.X - 18) / 191, 0, 3);
        if (i != 1) { kept = true; if (i > 1) { Config.Current.MaxFps = i == 2 ? 30 : 20; Config.Current.SteadyPictures = false; } Config.Save(); } E.Back();
    }
}

/// The same small coloured text and dark shades, compressed in four ways: whether one looks better on the deck only an eye can tell.
/// The bar keeps pictures moving, so the line at the top says how long the deck takes for each.
sealed class ComparePage(Engine e) : Page(e)
{
    public override string Name => "Compare pictures"; public override bool FullScreen => true; public override int WaitMs => 10;
    static readonly string[] names = ["Usual", "Sharper text", "Smoother shades", "Both"]; const double Most = 12;
    bool sharp, smooth, kept; int at, step; double since, asked; string pace = "";
    static readonly (string Name, string Value, SKColor Colour)[] rows = [("AMD", "214.37  +1.24%", Draw.Up), ("USD / CAD", "1.3812  -0.31%", Draw.Down), ("Office light", "On, 60%", new(0x5A, 0xB4, 0xFF)), ("Front door", "Locked", new(0xC8, 0x8C, 0xFF)), ("Driveway", "Motion 2 min ago", new(0xFF, 0xB0, 0x40))];
    public override void Enter() { var g = Config.Current; sharp = g.SharpColours; smooth = g.SmoothShades; at = (sharp ? 1 : 0) + (smooth ? 2 : 0); kept = false; since = asked = Environment.TickCount64 / 1000.0; pace = ""; E.Pace.Take(); }
    public override void Leave() { Say(); if (!kept) { Config.Current.SharpColours = sharp; Config.Current.SmoothShades = smooth; } }
    void Say() { if (pace != "") Log.Write($"compare, {names[at]}: {pace}"); pace = ""; }
    void Choose(int i) { Say(); at = i; Config.Current.SharpColours = (i & 1) != 0; Config.Current.SmoothShades = i > 1; E.Pace.Take(); since = Environment.TickCount64 / 1000.0; }
    public override bool Tick()
    {
        double now = Environment.TickCount64 / 1000.0; if (now - since >= 2) { since = now; pace = $"{E.Pace.Take()}, {E.Bytes / 1000} KB"; }
        if (at != 0 && now - asked > Most) Choose(0); return true; // nobody touched it: perhaps the deck cannot show it at all
    }
    static SKRect Button(int i) => SKRect.Create(24 + i * 191, 412, 179, 52); static readonly SKRect Keep = new(560, 14, 716, 58);
    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); c.Glyph(Icons.Close, 756, 36, 24, Draw.Text); c.Box(Keep, Draw.Raised); c.Label("Keep this", Keep.MidX, Keep.MidY + 6, 18, Draw.Text, true, SKTextAlign.Center);
        c.Label(names[at], 24, 40, 24, Draw.Text, true); c.Label(!pace.Contains("transfer") ? "Measuring" : $"{pace.Split(',')[0]}, {pace[(pace.IndexOf("transfer") + 9)..].Split(" (")[0]} each, {E.Bytes / 1000} KB", 24, 66, 15, Draw.Dim);
        for (int i = 0; i < rows.Length; i++)
        {
            float y = 84 + i * 58; c.Box(new(24, y, 392, y + 50), Draw.Panel); c.Label(rows[i].Name, 38, y + 21, 15, rows[i].Colour, true); c.Label(rows[i].Value, 38, y + 41, 14, rows[i].Colour);
            c.Box(new(262, y + 9, 380, y + 41), rows[i].Colour, 8); c.Label("Red on it", 321, y + 30, 15, new(0xB0, 0x10, 0x20), true, SKTextAlign.Center);
        }
        Shade(c, new(408, 84, 776, 222), new(0x0A, 0x0C, 0x12), new(0x2C, 0x5A, 0x72)); Shade(c, new(408, 236, 776, 374), new(0x20, 0x20, 0x28), new(0x60, 0x3A, 0x30));
        step = (step + 6) % 752; c.DrawRect(24, 388, 752, 8, Draw.Fill(Draw.Panel)); c.DrawRect(24 + Math.Min(step, 692), 388, 60, 8, Draw.Fill(Draw.Accent));
        for (int i = 0; i < 4; i++) { var r = Button(i); c.Box(r, i == at ? Draw.Accent : Draw.Raised); c.Label(names[i], r.MidX, r.MidY + 7, 18, i == at ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    static void Shade(SKCanvas c, SKRect r, SKColor a, SKColor b)
    {
        using var s = SKShader.CreateLinearGradient(new(r.Left, r.Top), new(r.Right, r.Bottom), [a, b], SKShaderTileMode.Clamp); var p = Draw.Fill(SKColors.White); p.Shader = s; c.DrawRect(r, p); p.Shader = null; if (Draw.Grainy) c.DrawRect(r, Draw.Grain);
    }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase != TouchPhase.Down) return; asked = Environment.TickCount64 / 1000.0; if (t.X > 725 && t.Y < 72) { E.Back(); return; }
        if (Keep.Contains(t.X, t.Y)) { kept = true; Config.Save(); E.Toast(names[at] + ", kept"); E.Back(); return; }
        if (t.Y >= 400) Choose(Math.Clamp((t.X - 18) / 191, 0, 3));
    }
}
