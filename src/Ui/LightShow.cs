using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// How far a turned knob stands (0..1), and its colour; null once it has been left alone.
public sealed record Dial(float Level, bool Muted, SKColor Colour);
/// What the lights should do right now. Page is the button that belongs to the current page, or -1.
public sealed record LightWish(int Page, bool Muted, bool Flash, double Time, float Sound, (bool On, SKColor? Colour, int Effect, int Speed) Windows, SKColor[]? Own = null, Dial?[]? Dials = null);

/// Works out every light and sends only what changed. The strip runs its effects by itself. For Wave and Ripple each
/// light of a ring gets a fade of its own, a little later than the one before it: the deck then keeps the wave going
/// round every knob and nothing more has to be sent. Everything else is made here with new colours. The deck takes one
/// order at a time, 25 ms apart, so the lights take turns and a knob in your hand goes first. No hardware in here, so
/// it is tested on its own.
public sealed class LightShow
{
    public static readonly string[] StripEffects = ["Wave", "Steady", "Pulse", "Blink", "Rainbow pulse", "Rainbow blink", "Music", "Windows", "Off", "Leave as is"],
        ButtonEffects = ["Wave", "Page", "Steady", "Pulse", "Music", "Off"], RingEffects = ["Wave", "Ripple", "Drift", "Rainbow", "Steady", "Pulse", "Music", "Off"];
    /// Settings from before 1.1, and typing mistakes.
    public static string Known(string effect, string[] all) => effect.ToLowerInvariant() switch { "colour" or "color" => "Steady", "rainbow" when all == StripEffects => "Wave", _ => all.FirstOrDefault(x => x.Equals(effect, StringComparison.OrdinalIgnoreCase)) ?? all[0] };
    public static bool HasColour(string effect) => effect is "Page" or "Steady" or "Pulse" or "Blink" or "Music" or "Ripple";
    public static bool Moves(string effect) => effect is not ("Page" or "Steady" or "Off" or "Leave as is" or "Windows");

    /// Four buttons, six whole rings, the strip, then the sixty ring lights one by one.
    public const int Rings = 4, Strips = 10, Lights = 11, Count = 71;
    /// Seconds the deck needs for one order, and between two steps of a fade.
    public const double Turn = .026, Step = .12;
    readonly byte[]?[] sent = new byte[Count][], want = new byte[Count][]; readonly byte[]?[] waves = new byte[4][]; int next; double ready; float level;
    /// True while something has to be redrawn all the time, or lights are still waiting for their turn.
    public bool Animated { get; private set; } public bool Listens { get; private set; }
    /// After a reconnect nothing is known about the deck.
    public void Reset() => Array.Clear(sent);

    /// Every state a fade goes through at this speed, from dark to bright and back, the way the deck counts it.
    static readonly (int Step, bool Up)[][] fades = [.. Enumerable.Range(0, 5).Select(Fades)];
    static (int, bool)[] Fades(int speed)
    {
        var all = new List<(int, bool)> { (0, true) }; if (speed == 0) return [.. all]; int at = 0; bool up = true;
        while (true) { at += up ? speed : -speed; if (at >= 19) (at, up) = (19, false); else if (at <= 0) return [.. all]; all.Add((at, up)); }
    }
    static int FadeSpeed(int speed) => speed switch { < 5 => 1, < 8 => 2, < 10 => 3, _ => 4 };
    /// A fade order is kept as [light, speed, place in the wave of 60, colours, r, g, b] until its turn: where it has to begin depends on when it is sent.
    static byte[] Wish(byte light, int speed, int place, bool colours, SKColor c) => [light, (byte)FadeSpeed(speed), (byte)(place % 60), (byte)(colours ? 1 : 0), c.Red, c.Green, c.Blue];
    static byte[] Begin(byte[] f, double time)
    {
        var all = fades[f[1]]; long now = (long)(time / Step) - f[2] * all.Length / 60; var (step, up) = all[(int)((now % all.Length + all.Length) % all.Length)];
        return Protocol.Fade(f[0], f[1], step, up, f[3] == 1, f[4], f[5], f[6]);
    }

    static readonly int[] around = [0, 1, 3, 2]; // the buttons, clockwise
    public static SKColor Dim(SKColor c, double k) => new((byte)(c.Red * k), (byte)(c.Green * k), (byte)(c.Blue * k));
    public static SKColor Colour(string s, SKColor theme) => s != "" && SKColor.TryParse(s, out var c) ? c : theme;
    static SKColor Hue(double turns) => SKColor.FromHsv((float)((turns - Math.Floor(turns)) * 360), 100, 100);
    static byte[] Ring(int i, SKColor c, int lit = 10) => Protocol.Ring(i, lit, c.Red, c.Green, c.Blue);

    public void Update(LightWish w, Config g, SKColor theme, Action<byte[]> send)
    {
        string strip = Known(g.LightStrip, StripEffects), buttons = Known(g.ButtonLights, ButtonEffects), rings = Known(g.RingLights, RingEffects);
        double bright = g.LightBrightness / 100.0, rate = .03 + g.LightSpeed * .025 /* turns a second */; int speed = g.LightSpeed, speedOf = speed; SKColor stripColour = Colour(g.StripColour, theme);
        if (strip == "Windows") { (strip, stripColour, speed) = !w.Windows.On ? ("Off", stripColour, speed) : (w.Windows.Effect switch { 0 => "Steady", 1 => "Pulse", _ => "Wave" }, w.Windows.Colour ?? theme, w.Windows.Speed); }
        level = Math.Max(w.Sound, level * .72f); double beat = .06 + .94 * Math.Sqrt(Math.Clamp(level, 0, 1)), breath = .1 + .9 * (.5 - .5 * Math.Cos(w.Time * rate * 4 * Math.PI));
        bool own = w.Own is not null, turning = w.Dials?.Any(d => d is not null) == true; Listens = !own && (buttons == "Music" || rings == "Music" || strip == "Music");
        bool moving = !own && (buttons is "Pulse" or "Music" || rings is "Drift" or "Rainbow" or "Pulse" or "Music" || strip == "Music");

        SKColor b = Colour(g.ButtonColour, theme), r = Colour(g.RingColour, theme);
        for (int i = 0; i < 4; i++)
        {
            var c = own ? w.Own![i] : Dim(buttons switch { "Page" => i == w.Page ? b : Dim(b, .125), "Pulse" => Dim(b, breath), "Music" => Dim(b, beat), "Off" => SKColors.Black, _ => b }, bright);
            want[i] = Protocol.ButtonColour(i, c.Red, c.Green, c.Blue);
        }
        // Wave goes round the four buttons, with the one of the open page the brightest. All four start together, or their colours would not match.
        if (!own && buttons == "Wave")
        {
            for (int i = 0; i < 4; i++) want[i] = Wish(Protocol.ButtonLight(i), speedOf, Array.IndexOf(around, i) * 15, true, Dim(SKColors.White, (w.Page < 0 || i == w.Page ? 1 : .3) * bright));
            for (int i = 0; i < 4; i++) if (waves[i] is null || !waves[i]!.AsSpan().SequenceEqual(want[i])) { Array.Clear(sent, 0, 4); Array.Copy(want, waves, 4); break; }
        }
        else Array.Clear(waves);
        for (int i = 0; i < 6; i++)
            want[Rings + i] = w.Dials?[i] is { } d ? Ring(i, d.Muted ? SKColors.Red : Dim(d.Colour, Math.Max(.4, bright)), d.Level <= .004f ? 0 : Math.Clamp((int)Math.Round(d.Level * 10), 1, 10))
                : own ? Ring(i, w.Own![4])
                : rings is "Wave" or "Ripple" ? null!
                : Ring(i, Dim(rings switch { "Drift" => Hue(w.Time * rate - i / 8.0), "Rainbow" => Hue(w.Time * rate), "Pulse" => Dim(r, breath), "Music" => Dim(r, beat), "Off" => SKColors.Black, _ => r }, bright));
        for (int i = 0; i < 6; i++) for (int k = 0; k < 10; k++)
            want[Lights + i * 10 + k] = want[Rings + i] is not null ? null! : Wish(Protocol.RingLight(i, k), speedOf, k * 6 + i * 10, rings == "Wave", Dim(rings == "Wave" ? SKColors.White : r, bright));
        var s = Dim(stripColour, bright); var white = Dim(SKColors.White, bright);
        want[Strips] = w.Flash ? Strip(Protocol.Blinking, 8, theme) : strip == "Leave as is" && !own ? null! : w.Muted && g.RedWhenMuted ? Strip(Protocol.Solid, 0, SKColors.Red) : own ? Strip(Protocol.Solid, 0, w.Own![5]) : strip switch
        {
            "Wave" => Strip(Protocol.Rainbow, speed, white), "Rainbow pulse" => Strip(Protocol.RainbowPulse, speed, white), "Rainbow blink" => Strip(Protocol.RainbowBlink, speed, white),
            "Pulse" => Strip(Protocol.Pulsing, speed, s), "Blink" => Strip(Protocol.Blinking, speed, s), "Music" => Strip(Protocol.Solid, 0, Dim(s, beat)), "Off" => Strip(Protocol.Solid, 0, SKColors.Black), _ => Strip(Protocol.Solid, 0, s),
        };

        if (Waits(Strips)) Put(Strips); // the strip has a register of its own
        ready = Math.Max(ready, w.Time - 2 * Turn); int room = (int)Math.Floor((w.Time - ready) / Turn + 1.001); // time not used is kept for a moment
        void Take(int i) { if (room > 0 && Waits(i)) { Put(i); room--; ready += Turn; } }
        if (w.Dials is not null) for (int i = 0; i < 6; i++) if (w.Dials[i] is not null) Take(Rings + i);
        for (int k = 0; k < Strips && room > 0; k++) { int i = (next + k) % Strips; if (Waits(i)) { Take(i); if (room == 0) next = i + 1; } }
        for (int i = Lights; i < Count && room > 0; i++) Take(i);
        Animated = moving || turning || Enumerable.Range(0, Count).Any(Waits);
        bool Waits(int i) => want[i] is { } x && !(sent[i] is { } was && was.AsSpan().SequenceEqual(x));
        void Put(int i)
        {
            sent[i] = want[i]; send(want[i] is { Length: 7 } fade ? Begin(fade, w.Time) : want[i]!);
            if (i >= Lights) sent[Rings + (i - Lights) / 10] = null; else if (i is >= Rings and < Strips) Array.Clear(sent, Lights + (i - Rings) * 10, 10); // one replaces the other
        }
    }
    static byte[] Strip(byte mode, int rate, SKColor c) => Protocol.Strip(mode, (byte)rate, c.Red, c.Green, c.Blue);
}
