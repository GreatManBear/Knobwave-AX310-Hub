using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// How far a turned knob stands (0..1), and its colour; null once it has been left alone.
public sealed record Dial(float Level, bool Muted, SKColor Colour);
/// What the lights should do right now. Left is the part of the brightness that remains when nobody is there, 0 for off. Page is the button that belongs to the current page, or -1.
public sealed record LightWish(int Page, bool Muted, bool Flash, double Time, float Sound, (bool On, SKColor? Colour, int Effect, int Speed) Windows, SKColor[]? Own = null, Dial?[]? Dials = null, double Left = 1);

/// Works out every light and hands out the orders for the deck one at a time, most urgent first. The deck runs the wave by
/// itself: all 96 lights have a place in it, laid out so that a whole rainbow turns inside each dial while one long one runs along the
/// strip. Lights that show something else, like the ring of a knob in your hand, give up their place until they are done.
/// No hardware in here, so it is tested on its own.
public sealed class LightShow
{
    public static readonly string[] StripEffects = ["Wave", "Steady", "Pulse", "Blink", "Rainbow pulse", "Rainbow blink", "Music", "Windows", "Off", "Leave as is"],
        ButtonEffects = ["Harmony", "Wave", "Page", "Steady", "Pulse", "Music", "Off"], RingEffects = ["Snake", "Wave", "Ripple", "Drift", "Rainbow", "Steady", "Pulse", "Music", "Off"];
    /// Settings from before 1.1, and typing mistakes.
    public static string Known(string effect, string[] all) => effect.ToLowerInvariant() switch { "colour" or "color" => "Steady", "rainbow" when all == StripEffects => "Wave", _ => all.FirstOrDefault(x => x.Equals(effect, StringComparison.OrdinalIgnoreCase)) ?? all[0] };
    public static bool HasColour(string effect) => effect is "Page" or "Steady" or "Pulse" or "Blink" or "Music" or "Ripple";
    public static bool Moves(string effect) => effect is not ("Page" or "Steady" or "Off" or "Leave as is" or "Windows");

    // ---- The wave: 96 places, coloured as three times the same rainbow. The strip has the first 32 and runs on alone while others change.
    const int Places = 96, Period = 32;
    static readonly int[] around = [0, 1, 3, 2]; // the buttons, clockwise
    static readonly byte[] rainbow = Homes(), snake = Path(), square = Path(true); byte[] home = rainbow; static readonly int[] order = [.. Enumerable.Range(0, 32).Select(n => n * 13 % 32), .. Enumerable.Range(0, 64).Select(n => 32 + n * 37 % 64)]; // spread out, so a change of colour fades in everywhere at once
    static byte[] Homes()
    {
        var all = new byte[Places]; int[] shift = [0, 2, 3, 5, 7, 8]; // the rings do not all start with the same colour
        for (int i = 0; i < Period; i++) all[i] = Protocol.StripLight(i);
        for (int i = 0; i < 4; i++) all[71 + i * 8] = Protocol.ButtonLight(around[i]);
        var free = Enumerable.Range(Period, 64).Where(i => i < 71 || (i - 71) % 8 != 0).OrderBy(i => i % Period).ThenBy(i => i);
        var lights = Enumerable.Range(0, 60).OrderBy(n => ((n % 10 + shift[n / 10]) % 10 * 3.2 + n / 10 * .533) % Period).Select(n => Protocol.RingLight(n / 10, n % 10));
        foreach (var (place, light) in free.Zip(lights)) all[place] = light; return all;
    }
    /// Snake: one path through all lights, clockwise round the first knob, on to the next, then the buttons, the strip and back to the start.
    /// The colours move towards lower places, so the path is laid out backwards.
    /// With square, the buttons are no part of its body: they sit in the gaps between the first five knobs, neighbours a third of the colours apart.
    static byte[] Path(bool square = false)
    {
        var all = new byte[Places]; for (int i = 0; i < Period; i++) all[i] = Protocol.StripLight(i);
        int[] gaps = square ? [10, 21, 43, 32] : [60, 61, 62, 63]; for (int i = 0; i < 4; i++) all[95 - gaps[i]] = Protocol.ButtonLight(around[i]);
        for (int n = 0, at = 0; n < 60; at++) if (!gaps.Contains(at)) { all[95 - at] = Protocol.RingLight(n / 10, n % 10); n++; } return all;
    }
    /// Its body swells and thins out softly: strong differences make every step of the deck visible.
    static double Body(int place) => .45 + .55 * (.5 + .5 * Math.Cos((place - 10) * Math.PI / 16));
    /// Colours of equal power: on LEDs a plain rainbow is twice as bright at yellow, cyan and magenta, which looks like stripes.
    static SKColor Blend(double turns)
    {
        double at = (turns - Math.Floor(turns)) * 3, x = Math.Pow(Math.Sin((at - Math.Floor(at)) * Math.PI / 2), 2); byte up = (byte)Math.Round(255 * x), down = (byte)Math.Round(255 * (1 - x));
        return (int)at switch { 0 => new(down, up, 0), 1 => new(0, down, up), _ => new(up, 0, down) };
    }
    /// The painter's colour wheel, tuned to LEDs: red, orange, yellow, green, blue, purple. Opposites on it go together, which they do not on the
    /// rainbow a screen uses. Mixed colours light two LEDs, so they are held back a little to look as bright as the pure ones.
    /// The places are chosen so that colours a quarter apart look clearly different everywhere on it.
    static readonly SKColor[] wheel = [new(255, 0, 0), new(255, 70, 0), new(255, 150, 0), new(0, 220, 30), new(0, 50, 255), new(150, 0, 255)]; static readonly double[] placed = [0, .12, .23, .35, .6, .84, 1];
    static SKColor Paint(double turns)
    {
        double at = turns - Math.Floor(turns); int i = 0; while (i < 5 && at >= placed[i + 1]) i++; double x = (at - placed[i]) / (placed[i + 1] - placed[i]); SKColor a = wheel[i], b = wheel[(i + 1) % 6]; double r = a.Red + (b.Red - a.Red) * x, g = a.Green + (b.Green - a.Green) * x, l = a.Blue + (b.Blue - a.Blue) * x, k = Math.Sqrt(280 / (r + g + l));
        return new((byte)Math.Min(255, r * k), (byte)Math.Min(255, g * k), (byte)Math.Min(255, l * k));
    }
    /// Harmony: the four buttons are a square, and so are their colours: a quarter of the wheel apart, neighbours in clear contrast and opposites
    /// across. They flow round from button to button at an even pace and never stand still. Next to a wave they ride along in it, a part
    /// of its colours apart: the deck takes 10 ms for most orders but up to 48 for some, and each late one made the snake miss a step (2026-12-23).
    const double Tick = .08;
    static SKColor Harmony(int button, double time, int speed) => Paint(time * speed / 56 + Array.IndexOf(around, button) * .25);
    /// Lights by number: 0-59 rings, 60-63 buttons, 64-95 strip.
    static readonly int[] ringOf = [.. Enumerable.Range(0, 60).Select(n => Enumerable.Range(0, 6).First(r => Enumerable.Range(0, 10).Any(k => Protocol.RingLight(r, k) == n)))];
    static int Group(int light) => light < 60 ? ringOf[light] : light < 64 ? 6 : 7;

    /// The deck counts time for its wave in ticks of 50 ms, 11 - speed of them for a step, and every order starts the tick over. Orders in an
    /// even, quick rhythm stop the wave for good (2026-12-23), and with little time to spare it stalls now and then. So moving colours come
    /// once for every step, as few as possible, and the rest of the step is quiet: long enough for the ticks it needs, with room on both sides.
    static (double Every, int Speed) Rhythm(int orders, int speed)
    {
        double busy = orders * .0115, step = (11 - speed) * .05; int ticks = Math.Clamp((int)((step - busy - .012) / .05), 1, 10); if (orders < 4) return (busy + ticks * .05 + .018, 11 - ticks);
        double least = busy + .062; ticks = Math.Clamp((int)Math.Round(step / least), 1, 10); return (Math.Clamp(step / ticks, least, busy + .09), 11 - ticks); // many: smooth colours matter more
    }
    double moved = -1; // when the moving colours last moved

    /// Seconds between two steps of a fade.
    public const double Step = .12;
    readonly object gate = new(); readonly bool[] waving = new bool[8]; // the six rings, the buttons, the strip
    readonly (byte Light, SKColor Colour)[] places = new (byte, SKColor)[Places]; readonly (byte Light, SKColor Colour)?[] had = new (byte, SKColor)?[Places]; // wanted, and on the deck
    readonly bool[] sure = new bool[Places]; byte[]? last; // read back from the deck since it was written; the order the deck is working on
    (bool Run, int Count, int Speed)? engine; int at = -1, speed = 1; bool leave, odd, hold; string laid = "";
    // ---- Everything else: what each should get, and what it got.
    byte[]? strip, stripHad; readonly byte[]?[] buttons = new byte[4][], buttonsHad = new byte[4][], rings = new byte[6][], ringsHad = new byte[6][], fades = new byte[60][], fadesHad = new byte[60][];
    readonly bool[] dial = new bool[6]; readonly double[] again = new double[6]; float level;
    /// True while something has to be worked out all the time.
    public bool Animated { get; private set; } public bool Listens { get; private set; } /// Seconds until the next step.
    public double Every { get; private set; } = .052;

    /// Starts the wave over, so a change on the Lights page also helps when the deck got stuck.
    string chosen = ""; bool fresh, told;
    void Chosen(string now, int pace) { if (now + pace == chosen) return; bool first = chosen == "", other = !chosen.StartsWith(now); chosen = now + pace; if (first) return; if (other) { Array.Clear(had); Array.Clear(sure); at = -1; } fresh = true; }
    /// After a reconnect nothing is known about the deck.
    public void Reset() { lock (gate) { engine = null; at = -1; last = null; stripHad = null; Array.Clear(had); Array.Clear(sure); Array.Fill(inked, true); foreach (var x in new[] { buttonsHad, ringsHad, fadesHad }) Array.Clear(x); } }
    /// The deck painted over a ring by itself, so it needs its lights again: at once, and once more in case the two crossed. But at a click it
    /// draws the knob's count, in the colour last given: a ring that shows just that is left to it, or the two would bounce (2026-12-24). Only an
    /// order that was on its way during the click may have come second and brought back the count before it: then the ring is drawn once more.
    public void Turned(int knob, double time, bool click = false)
    {
        lock (gate)
        {
            if (click && dial[knob]) { if (drawing == knob || time - drew[knob] < .03) crossed[knob] = true; return; }
            Forget(knob); again[knob] = time + .09; clicked[knob] = click;
        }
    }
    int drawing = -1; readonly double[] drew = [-9, -9, -9, -9, -9, -9]; readonly bool[] crossed = new bool[6], clicked = new bool[6]; // the ring in the order on its way, and when each was last drawn
    // The deck remembers the last colour of each ring, and paints all rings in it whenever a knob is set. A ring in the wave is given black, so that never shows as a colour.
    readonly bool[] inked = [true, true, true, true, true, true];
    byte[]? Blot()
    {
        int n = 0, one = -1; for (int i = 0; i < 6; i++) if (inked[i] && waving[i]) { n++; one = i; } if (n == 0) return null;
        if (n == 6) { Array.Clear(inked); return Protocol.AllRings(0, 0, 0); } inked[one] = false; return Protocol.Ring(one, 10, 0, 0, 0);
    }
    void Forget(int ring) { ringsHad[ring] = null; Array.Clear(fadesHad, ring * 10, 10); }

    /// Every state a fade goes through at this speed, from dark to bright and back, the way the deck counts it.
    static readonly (int Step, bool Up)[][] states = [.. Enumerable.Range(0, 5).Select(States)];
    static (int, bool)[] States(int speed)
    {
        var all = new List<(int, bool)> { (0, true) }; if (speed == 0) return [.. all]; int at = 0; bool up = true;
        while (true) { at += up ? speed : -speed; if (at >= 19) (at, up) = (19, false); else if (at <= 0) return [.. all]; all.Add((at, up)); }
    }
    static int FadeSpeed(int speed) => speed switch { < 5 => 1, < 8 => 2, < 10 => 3, _ => 4 };
    /// A fade is kept as [light, speed, place in the ripple of 60, r, g, b] until its turn: where it has to begin depends on when it is sent.
    static byte[] Begin(byte[] f, double time)
    {
        var all = states[f[1]]; long now = (long)(time / Step) - f[2] * all.Length / 60; var (step, up) = all[(int)((now % all.Length + all.Length) % all.Length)];
        return Protocol.Fade(f[0], f[1], step, up, f[3], f[4], f[5]);
    }

    public static SKColor Dim(SKColor c, double k) => new((byte)(c.Red * k), (byte)(c.Green * k), (byte)(c.Blue * k));
    public static SKColor Colour(string s, SKColor theme) => s != "" && SKColor.TryParse(s, out var c) ? c : theme;
    static SKColor Hue(double turns) => SKColor.FromHsv((float)((turns - Math.Floor(turns)) * 360), 100, 100);
    static byte[] Strip(byte effect, int speed, SKColor c) => Protocol.Block(Protocol.StripBlock, 32, effect, FadeSpeed(speed), c.Red, c.Green, c.Blue);
    static byte[] Ring(int i, SKColor c, int lit = 10) => Protocol.Ring(i, lit, c.Red, c.Green, c.Blue);
    static bool Same(byte[]? a, byte[]? b) => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);

    static readonly SKColor[] dark = [.. Enumerable.Repeat(SKColors.Black, 6)];
    /// Works out what every light should do. Next then has the orders.
    public void Update(LightWish w, Config g, SKColor theme)
    {
        if (w.Left <= 0) w = w with { Own = dark, Dials = null, Flash = false, Muted = false };
        lock (gate)
        {
            told = true; string stripMode = Known(g.LightStrip, StripEffects), buttonMode = Known(g.ButtonLights, ButtonEffects), ringMode = Known(g.RingLights, RingEffects); Chosen($"{stripMode == "Wave"}/{buttonMode == "Wave"}/{(ringMode is "Snake" or "Wave" ? ringMode : "")}/", g.LightSpeed);
            double bright = g.LightBrightness / 100.0 * (w.Left > 0 ? w.Left : 1), rate = .03 + g.LightSpeed * .025 /* turns a second */; int stripSpeed = speed = g.LightSpeed; SKColor stripColour = Colour(g.StripColour, theme);
            if (stripMode == "Windows") { (stripMode, stripColour, stripSpeed) = !w.Windows.On ? ("Off", stripColour, speed) : (w.Windows.Effect switch { 0 => "Steady", 1 => "Pulse", _ => "Wave" }, w.Windows.Colour ?? theme, w.Windows.Speed); }
            level = Math.Max(w.Sound, level * .72f); double beat = .06 + .94 * Math.Sqrt(Math.Clamp(level, 0, 1)), breath = 0;
            bool own = w.Own is not null, red = w.Muted && g.RedWhenMuted; Listens = !own && (buttonMode == "Music" || ringMode == "Music" || stripMode == "Music"); leave = stripMode == "Leave as is" && !own && !red && !w.Flash;
            bool quick = w.Dials?.Any(d => d is not null) == true || !own && (buttonMode is "Pulse" or "Music" || ringMode is "Drift" or "Rainbow" or "Pulse" or "Music" || stripMode == "Music");
            bool ride = buttonMode == "Harmony" && (ringMode is "Snake" or "Wave" || stripMode == "Wave"); Animated = quick || !own && buttonMode == "Harmony" && !ride;

            // Who rides along in the wave. The snake needs short steps: 0.25 s for one light at the slowest, 0.1 in the middle, 0.05 at the fastest.
            bool crawl = ringMode == "Snake"; if (crawl) { ringMode = "Wave"; speed = g.LightSpeed switch { 1 => 6, < 4 => 7, < 6 => 8, < 9 => 9, _ => 10 }; }
            for (int i = 0; i < 6; i++) waving[i] = !own && ringMode == "Wave" && w.Dials?[i] is null;
            waving[6] = !own && (buttonMode == "Wave" || ride); waving[7] = !own && !w.Flash && !red && stripMode == "Wave";
            bool any = waving.Contains(true), held = w.Dials?.Any(d => d is not null) == true; int moving = (buttonMode is "Pulse" or "Music" ? 4 : 0) + (ringMode is "Drift" or "Rainbow" or "Pulse" or "Music" ? 6 : 0) + (stripMode == "Music" ? 1 : 0);
            Every = quick ? .052 : Tick; if (any && Animated && !own) { (double pause, speed) = Rhythm(moving, speed); if (!held) Every = pause; if (moved < 0 || w.Time < moved || w.Time - moved >= pause - .004) moved = w.Time; } else moved = w.Time;
            breath = .1 + .9 * (.5 - .5 * Math.Cos(moved * rate * 4 * Math.PI)); hold = !any && !leave; if (hold) speed = 9; Lay(bright, crawl, ride, own ? SKColors.Black : stripMode == "Off" ? SKColors.Black : Dim(stripColour, bright));

            var s = Dim(stripColour, bright); var white = Dim(SKColors.White, bright);
            strip = w.Flash ? Strip(Protocol.Blinking, 8, theme) : leave || waving[7] ? null : red ? Strip(Protocol.Steady, 0, SKColors.Red) : own ? Strip(Protocol.Steady, 0, w.Own![5]) : stripMode switch
            {
                "Rainbow pulse" => Strip(Protocol.RainbowPulse, stripSpeed, white), "Rainbow blink" => Strip(Protocol.RainbowBlink, stripSpeed, white), "Pulse" => Strip(Protocol.Pulsing, stripSpeed, s), "Blink" => Strip(Protocol.Blinking, stripSpeed, s),
                "Music" => Strip(Protocol.Steady, 0, Dim(s, beat)), "Off" => Strip(Protocol.Steady, 0, SKColors.Black), _ => Strip(Protocol.Steady, 0, s),
            };
            if (strip is null) stripHad = null;

            SKColor b = Colour(g.ButtonColour, theme), r = Colour(g.RingColour, theme);
            for (int i = 0; i < 4; i++)
            {
                var c = own ? w.Own![i] : Dim(buttonMode switch { "Harmony" => Harmony(i, moved, g.LightSpeed), "Page" => i == w.Page ? b : Dim(b, .125), "Pulse" => Dim(b, breath), "Music" => Dim(b, beat), "Off" => SKColors.Black, _ => b }, bright);
                buttons[i] = waving[6] ? null : Protocol.Light(Protocol.ButtonLight(i), c.Red, c.Green, c.Blue); if (waving[6]) buttonsHad[i] = null;
            }
            for (int i = 0; i < 6; i++)
            {
                var d = w.Dials?[i]; dial[i] = d is not null; if (crossed[i]) { crossed[i] = false; Forget(i); }
                if (again[i] > 0 && w.Time >= again[i]) { again[i] = 0; if (d is null || !clicked[i]) Forget(i); } // a ring in hand is the deck's to draw
                bool ripple = !own && d is null && ringMode == "Ripple";
                if (d is not null)
                {   // where the knob stands, in tenths; from there on the deck draws it
                    var c = d.Muted ? SKColors.Red : Dim(d.Colour, Math.Max(.4, bright)); rings[i] = Ring(i, c, (int)Math.Ceiling(Math.Clamp(d.Level, 0, 1) * 10 - .001));
                }
                else rings[i] = waving[i] || ripple ? null : Ring(i, own ? w.Own![4] : Dim(ringMode switch { "Drift" => Hue(Math.Floor(moved * 10) / 10 * rate - i / 8.0) /* six orders a step: ten steps a second is what the deck can take */, "Rainbow" => Hue(moved * rate), "Pulse" => Dim(r, breath), "Music" => Dim(r, beat), "Off" => SKColors.Black, _ => r }, bright));
                if (rings[i] is null) ringsHad[i] = null; var f = Dim(r, bright);
                for (int k = 0; k < 10; k++) { int n = i * 10 + k; fades[n] = ripple ? [Protocol.RingLight(i, k), (byte)FadeSpeed(speed), (byte)((k * 6 + i * 10) % 60), f.Red, f.Green, f.Blue] : null; if (!ripple) fadesHad[n] = null; }
            }
        }
    }
    /// Gives each place of the wave its light and colour. A light that is busy with something else is replaced by the one
    /// nearest in colour, which then simply gets nearly the same order twice.
    /// Colours set directly only show while the deck's wave runs. When nothing takes part in it, it runs over one light of the strip.
    int Used => hold ? Period : Places;
    void Lay(double bright, bool crawl, bool ride, SKColor plain)
    {
        if (hold) { if (laid == "hold" + plain) return; laid = "hold" + plain; for (int i = 0; i < Period; i++) places[i] = (Protocol.StripLight(Period - 1), plain); return; }
        string key = string.Concat(waving.Select(x => x ? '1' : '0')) + bright + crawl + ride; if (key == laid) return; laid = key; home = !crawl ? rainbow : ride ? square : snake;
        for (int i = 0; i < Places; i++)
        {
            int from = i; for (int d = 0; d <= Period / 2 && !waving[Group(home[from])]; d++) foreach (int j in new[] { i + d, i + d + 32, i + d + 64, i - d + 96, i - d + 64, i - d + 32 }) if (waving[Group(home[j % Places])]) { from = j % Places; break; }
            places[i] = (home[from], Dim(Blend(i % Period / (double)Period), bright * (crawl ? Body(i % Period) : 1)));
        }
    }

    /// Every light as it should look at this moment: ten for each ring, the four buttons, the strip. The deck does not tell, so this is worked
    /// out from what it was asked for, for the picture in the settings.
    public SKColor[] Picture(double time)
    {
        var all = new SKColor[Places]; static SKColor C(byte[] o) => new(o[8], o[9], o[10]); double turn = time * (.4 + speed * .1), wave = .5 + .5 * Math.Sin(turn * Math.PI);
        lock (gate)
        {
            long gone = (long)(time / ((11 - speed) * .05)); if (!hold) for (int i = 0; i < Places; i++) if (waving[Group(home[i])]) all[slot[home[i]]] = places[(int)((i + gone) % Places)].Colour;
            for (int i = 0; i < 4; i++) if (buttons[i] is { } b) all[60 + i] = C(b);
            for (int i = 0; i < 6; i++) if (rings[i] is { } r) for (int n = 0; n < r[7] && n < 10; n++) all[i * 10 + n] = C(r);
            for (int i = 0; i < 60; i++) if (fades[i] is { } f) { var s = states[f[1]]; long now = (long)(time / Step) - f[2] * s.Length / 60; all[slot[f[0]]] = Dim(new(f[3], f[4], f[5]), s[(int)((now % s.Length + s.Length) % s.Length)].Step / 19.0); }
            if (strip is { } o) { bool on = turn % 1 < .5; var c = o[13] switch { Protocol.Pulsing => Dim(C(o), wave), Protocol.Blinking => on ? C(o) : SKColors.Black, Protocol.RainbowPulse => Dim(Hue(turn / 12), wave * o[8] / 255.0), Protocol.RainbowBlink => on ? Dim(Hue(Math.Floor(turn) / 8), o[8] / 255.0) : SKColors.Black, _ => C(o) }; Array.Fill(all, c, 64, 32); }
        }
        return all;
    }
    static readonly int[] slot = Slots();
    static int[] Slots() { var s = new int[Places]; for (int i = 0; i < 60; i++) s[Protocol.RingLight(i / 10, i % 10)] = i; for (int i = 0; i < 4; i++) s[Protocol.ButtonLight(i)] = 60 + i; for (int i = 0; i < 32; i++) s[Protocol.StripLight(i)] = 64 + i; return s; }

    /// The most urgent order right now, or null when the deck has everything. Ask again once the deck has taken it, with what
    /// the deck then holds in that register, or null if it never took the order.
    public byte[]? Next(double time, byte[]? held)
    {
        lock (gate)
        {
            if (!told) return null; if (last is not null) Learn(last, held); if (drawing >= 0) drew[drawing] = time; last = Pick(time);
            drawing = last is not null && last[3] == 0xC0 && last[5] == 1 && last[6] < 6 ? last[6] : -1; return last;
        }
    }
    void Learn(byte[] order, byte[]? held)
    {
        bool wave = order[3] == 0xE0;
        if (held is null) { if (wave) { had[order[10]] = null; sure[order[10]] = false; at = -1; engine = null; } else { stripHad = null; Array.Fill(inked, true); foreach (var x in new[] { buttonsHad, ringsHad, fadesHad }) Array.Clear(x); } return; }
        if (!wave) return; int i = held[5]; sure[i] = at != i; at = i; had[i] = held[6] < 96 ? (held[6], new SKColor(held[7], held[8], held[9])) : null; // turning to a place shows what is really in it
    }
    /// A ring just taken in hand still has places in the wave. That is no reason to stop the wave, which would halt all the other lights:
    /// they are replaced in one go, too quickly for it to take a step.
    bool parting; bool Leaving(int light) => !hold && Group(light) is < 6 and var g && dial[g]; bool Leaves() { for (int i = 0; i < Used; i++) if (had[i] is { } h && Leaving(h.Light)) return true; return false; }
    byte[]? Pick(double time)
    {
        // 1. The wave must never paint a light that has something else to show: run it only as far as its places are right.
        bool any = waving.Contains(true) || hold;
        if (any || engine is { Run: true } || engine is null && !leave)
        {
            bool Right(int i) => had[i] is { } h && (hold ? h.Light == places[i].Light : waving[Group(h.Light)] || leave && Group(h.Light) == 7 || Leaving(h.Light));
            if (Leaves()) parting = true; else if (parting) { parting = false; for (int i = 0; i < 6; i++) if (dial[i]) Forget(i); } // in case the wave took a step meanwhile
            int run = 0; while (any && run < Used && Right(run)) run++; run = run == Places ? Places : run >= Period ? Period : 0;
            var want = (run > 0, Math.Max(run, Period), speed); if (engine != want || fresh)
            {   // a running wave whose length changes under it can get stuck (seen once, 2026-12-23, while the deck still called it running): stop it first, then let it start again
                engine = want.Item1 && engine is { Run: true } e && (fresh || e.Count != want.Item2) ? (false, want.Item2, want.Item3) : want; fresh = false; return Fill(Math.Max(0, at));
            }
        }
        // 2. A knob in your hand: only its colour matters, the deck keeps the level.
        for (int i = 0; i < 6; i++) if (dial[i]) { if (ringsHad[i] is { } drawn && drawn.AsSpan(8, 3).SequenceEqual(rings[i].AsSpan(8, 3))) ringsHad[i] = rings[i]; else { inked[i] = true; return ringsHad[i] = rings[i]; } }
        if (Blot() is { } black) return black;
        // 3. Places that still hold the wave up take turns with everything below, or moving rings would keep them waiting.
        if (any && (odd = !odd) && Enumerable.Range(0, Used).Any(Blocks)) return Fill(Wrong());
        // 4. The rest, in one order where all are alike.
        if (!Same(strip, stripHad)) return stripHad = strip;
        if (buttons.Any(x => x is not null) && Enumerable.Range(0, 4).Count(i => !Same(buttons[i], buttonsHad[i])) is > 0 and var n)
        {
            var one = buttons[0]!; if (n > 1 && buttons.All(x => x.AsSpan(8, 3).SequenceEqual(one.AsSpan(8, 3)))) { Array.Copy(buttons, buttonsHad, 4); return Protocol.Block(Protocol.ButtonBlock, 4, Protocol.Steady, 0, one[8], one[9], one[10]); }
            int k = 0; while (Same(buttons[k], buttonsHad[k])) k++; return buttonsHad[k] = buttons[k];
        }
        int late = Enumerable.Range(0, 6).Count(i => rings[i] is not null && !Same(rings[i], ringsHad[i]));
        if (late > 1 && !dial.Contains(true) && rings.All(x => x is not null && x.AsSpan(7, 4).SequenceEqual(rings[0].AsSpan(7, 4)))) { Array.Copy(rings, ringsHad, 6); Array.Fill(inked, true); return Protocol.AllRings(rings[0]![8], rings[0]![9], rings[0]![10]); }
        if (late > 0) for (int i = 0; i < 6; i++) if (rings[i] is not null && !Same(rings[i], ringsHad[i])) { inked[i] = true; return ringsHad[i] = rings[i]; }
        // 5. Places of the wave: first those that hold it up.
        if (any)
        {
            if (Wrong() is >= 0 and var wrong) return Fill(wrong);
            foreach (int i in order) if (i < Used && !sure[i]) return Fill(i != at ? i : (i + 1) % Used); // look at each once more: the deck may have missed one
        }
        for (int i = 0; i < 60; i++) if (fades[i] is { } f && !Same(f, fadesHad[i])) { fadesHad[i] = f; return Begin(f, time); }
        return null;
    }
    /// The place the deck has just turned to comes first: writing there takes one order instead of two.
    int Wrong()
    {
        if (at >= 0 && at < Used && had[at] != places[at]) return at;
        foreach (int i in order) if (i < Used && Blocks(i)) return i;
        foreach (int i in order) if (i < Used && had[i] != places[i]) return i; return -1;
    }
    bool Blocks(int i) => had[i] is not { } h || (hold ? h.Light != places[i].Light : !waving[Group(h.Light)]);
    byte[] Fill(int i)
    {
        var (light, c) = places[i]; // the first order only turns to the place
        return Protocol.Wave(engine!.Value.Run, engine.Value.Count, engine.Value.Speed, i, light, c.Red, c.Green, c.Blue);
    }
}
