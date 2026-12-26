namespace Knobwave.Deck;

/// Wire format of the AX310 control interface (07CA:1310).
/// Protocol facts from https://github.com/christianparpart/ax310 (Apache-2.0), see NOTICE.md.
static class Protocol
{
    public const int Vendor = 0x07CA, Product = 0x1310;
    /// The deck throws a larger picture away: it has room for 204,800 bytes, and AVerMedia's own software stops here.
    public const int MostBytes = 200_000;
    const int ChunkSize = 1025, Header = 13, Payload = ChunkSize - Header;

    static byte[] Command(byte kind, byte group, byte address, byte length, params byte[] values)
    {
        var b = new byte[65]; // b[0] is the report id, always 0
        b[1] = kind; b[2] = group; b[3] = address; b[4] = length;
        values.CopyTo(b, 5);
        return b;
    }
    public static byte[] Set(byte address, params byte[] values)
    {
        // 0x16 is known to wedge the deck until it is power cycled.
        if (address == 0x16) throw new InvalidOperationException("refusing to write 0x16");
        // 0x0F: 2 saves the settings, 4 wipes them, 1 turns to another set of registers.
        if (address == 0x0F && values is not [2]) throw new InvalidOperationException("only saving is allowed in 0x0F");
        return Command(0x01, 0x10, address, (byte)values.Length, values);
    }
    public static byte[] Get(byte address, byte length) => Command(0x81, 0x10, address, length);
    /// Headphone socket, line-out socket, microphone gain.
    public static byte LevelAddress(DeckLevel l) => l switch { DeckLevel.Headphones => 0x3C, DeckLevel.LineOut => 0x3D, DeckLevel.HearMic => Heard, DeckLevel.HearLine => Heard + 1, DeckLevel.HearConsole => Heard + 2, _ => 0x1F };
    // The deck mixes its six tracks twice: once for the headphones, and once for a recording. The knobs turn the tracks' volumes, 0 to 20, in one of
    // the two by themselves. Here they get the second, which nobody listens to, so turning a knob does not change what the PC plays.
    public const byte Heard = 0x27, Spare = 0x2E, RingMode = 0x1E;
    public static byte[] KnobLevels(byte[] six) => Set(Spare, [.. six.Select(x => Math.Min(x, (byte)20)), 0]);
    /// The volumes of System, Game and Chat, the three the PC plays through, in what the headphones hear.
    public static byte[] PcLevels(byte system, byte game, byte chat) => Set(Heard + 3, system, game, chat);
    /// Which of the two the knobs turn. On its own, the deck has them turn both.
    public static byte[] KnobsOnSpare(bool on) => Set(0x21, (byte)(on ? 0x01 : 0x80));
    /// The upper half tells the deck to copy the microphone's volume from one mix to the other, which would move knob 1.
    public const byte MicRoute = 0x22; public static byte[] MicOnItsOwn(byte now) => Set(MicRoute, (byte)(now & 0x0F));
    /// The line-out socket plays the same as the headphones.
    public static byte[] LineOutHeard => Set(0x14, 0);
    /// Has the deck draw a knob's level on its ring at every click (bits 1 and 2). Without, it lights the whole ring.
    public static byte[] DrawRings(byte now) => Set(RingMode, (byte)(now & ~0x02 | 0x04));
    static byte[] Identity => Command(0x81, 0x01, 0, 0);
    static byte[] Serial => Command(0x81, 0xA0, 0, 1);
    static byte[] Commit { get { var b = new byte[65]; b[1] = 0xFE; b[3] = 5; b[4] = 0xB2; b[5] = 0xB7; return b; } }

    /// 25..100, or 0xFF to switch the panel off. A level does not switch it on again: only PanelOn does, or a touch.
    public static byte[] Display(byte level) => Command(0x01, 0x0A, level, 0);
    public static byte[] PanelOn => Display(0xAA);

    // The deck has 96 lights: a strip of 32, six rings of ten, four buttons. Register 0xC0 sets lights directly and 0xE0 feeds
    // the deck's own wave. Each holds one order at a time and clears a bit once it has taken it, usually after 10 ms and
    // sometimes only after 40. An order sent before that replaces the one that was waiting.
    static readonly byte[] Buttons = [0x3C, 0x3D, 0x3F, 0x3E]; // clockwise on the hardware
    /// The numbers of the ten lights in each ring, in the order the deck fills them.
    static readonly byte[][] Rings = [[9, 7, 5, 3, 0, 1, 2, 4, 6, 8], [10, 11, 19, 17, 15, 13, 12, 14, 16, 18], [20, 21, 22, 23, 27, 24, 25, 26, 28, 29], [30, 31, 32, 33, 34, 35, 36, 37, 38, 39], [41, 43, 45, 46, 47, 44, 42, 40, 48, 49], [51, 53, 55, 57, 58, 59, 56, 54, 52, 50]];
    public static byte ButtonLight(int button) => Buttons[button];
    public static byte RingLight(int ring, int place) => Rings[ring][place];
    public static byte StripLight(int place) => (byte)(place < 24 ? 0x48 + place : 0x28 + place);

    public static byte[] Light(byte light, byte r, byte g, byte b) => Set(0xC0, 0, light, 1, r, g, b, 0, 0x1D, 0x1F, 0x80);
    /// One ring, 0 to 5, with the first `lit` of its lights on. The deck remembers the colour: at every click of that knob
    /// it draws the knob's level in it by itself (see DrawRings).
    public static byte[] Ring(int ring, int lit, byte r, byte g, byte b) => Set(0xC0, 1, (byte)ring, (byte)lit, r, g, b, 0, 0, 0x1F, 0x80);
    public static byte[] AllRings(byte r, byte g, byte b) => Set(0xC0, 1, 0xC0, 10, r, g, b, 0xF8, 0, 0x1F, 0x80);
    /// Where the strip, the rings and the buttons begin when lights are set in one go.
    public const byte StripBlock = 0, RingBlock = 32, ButtonBlock = 92;
    public const byte Steady = 0x1F, Pulsing = 0x17, Blinking = 0x0F, RainbowPulse = 0x27, RainbowBlink = 0x2F;
    /// Many lights in one order. For anything but Steady the speed is 1 to 4.
    public static byte[] Block(byte first, int count, byte effect, int speed, byte r, byte g, byte b) => Set(0xC0, 2, first, (byte)count, r, g, b, (byte)(effect == Steady ? 0 : 0xC0 | speed), 0, effect, 0x80);
    /// One light that fades in and out by itself. About every tenth of a second the deck moves it `speed` steps between 0
    /// (dark) and 19, then back.
    public static byte[] Fade(byte light, int speed, int step, bool up, byte r, byte g, byte b) => Set(0xC0, 0, light, 1, r, g, b, (byte)(up ? 0xC0 | speed : 0x40 | speed), (byte)step, Pulsing, 0x80);
    /// Fills one of the 96 places of the wave with a light and a colour. Each step, the light of every place takes the colour
    /// of the next one, for the first `count` places. Paused, the deck leaves all lights alone. An order for another place than the
    /// last one only turns to that place, so it has to be sent twice.
    public static byte[] Wave(bool run, int count, int speed, int place, byte light, byte r, byte g, byte b) => Set(0xE0, 0x81, (byte)(run ? 0x04 : 0x1C), 1, (byte)count, (byte)speed, (byte)place, light, r, g, b);
    /// The byte of a light order whose top bit clears once the deck has taken it, or -1 for anything else.
    public static int Taken(byte[] order) => order[2] != 0x10 ? -1 : order[3] switch { 0xC0 => 9, 0xE0 => 0, _ => -1 };

    public static IEnumerable<byte[]> LightsOff() => [Wave(false, 32, 1, 0, StripLight(0), 0, 0, 0), AllRings(0, 0, 0), Block(0, 96, Steady, 0, 0, 0, 0)];

    /// The orders for a deck that is left alone. The colour of the rings comes last: the deck falls back on it when the USB signal goes.
    public static IEnumerable<byte[]> Leaving(bool picture, string lights, byte r, byte g, byte b) => [.. lights == "keep" ? [] : LightsOff(), .. lights == "colour" ? new[] { AllRings(r, g, b) } : [], .. picture ? new[] { Display(35), PanelOn } : [Display(0xFF)]];

    /// The deck stores its settings for the next power-on. It clears the register when it has.
    public const byte Keep = 0x0F; public static byte[] Save => Set(Keep, 2);
    /// Lights nothing now. The deck takes the last colour it was sent for its rings when it powers on, and when the PC goes away.
    public static byte[] StartColour(byte r, byte g, byte b) => Block(0, 0, Steady, 0, r, g, b);

    /// The vendor start-up sequence with every write that carries somebody's audio settings
    /// (mic gain, phantom, mix levels, line-out, DSP) left out, so connecting never changes the sound.
    public static IEnumerable<byte[]> Wake()
    {
        yield return Identity; yield return Commit;
        yield return Get(0x1E, 1); yield return Get(0x20, 1); yield return Get(0x3D, 1); yield return Get(0x3C, 1);
        yield return Get(0x22, 1); yield return Get(0x21, 1); yield return Get(0x27, 7); yield return Get(0x2E, 7);
        yield return Get(0x35, 7); yield return Get(0x11, 1); yield return Get(0x12, 1); yield return Get(0x13, 1);
        yield return Command(0x81, 0x0A, 0, 0);
        yield return Serial; yield return Identity; yield return Commit;
        yield return Command(0x01, 0x09, 0x02, 0);
        yield return Command(0x01, 0xA0, 0x00, 4);
        yield return PanelOn;
        yield return Set(0x11, 0, 0, 0);
        yield return Command(0x01, 0x03, 0x01, 0);
        yield return Identity; yield return Commit;
    }

    /// Splits a JPEG into output reports. It is one buffer filled again each time: write it before taking the next.
    public static IEnumerable<byte[]> Chunks(byte[] jpeg)
    {
        int count = (jpeg.Length + Payload - 1) / Payload; var p = new byte[ChunkSize];
        for (int i = 0; i < count; i++)
        {
            int off = i * Payload, len = Math.Min(Payload, jpeg.Length - off);
            p[1] = (byte)i;
            if (i == count - 1) p[2] = p[3] = 1; // end of frame
            p[9] = (byte)len; p[10] = (byte)(len >> 8);
            ushort sum = 0;
            for (int k = 0; k < len; k++) { byte v = jpeg[off + k]; p[Header + k] = v; sum += v; }
            p.AsSpan(Header + len).Clear();
            p[11] = (byte)sum; p[12] = (byte)(sum >> 8);
            yield return p;
        }
    }
}

public enum TouchPhase { Down, Move, Up }
public abstract record DeckEvent;
public record TouchEvent(TouchPhase Phase, int X, int Y) : DeckEvent;
/// Step is where the knob stands now, 0 to 20, or -1 where only the change is known. Gap is the time one click took, in ms.
public record KnobTurned(int Knob, int Delta, int Step = -1, double Gap = 60) : DeckEvent;
public record KnobPushed(int Knob, int Step = -1) : DeckEvent;
/// 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right
public record ButtonPressed(int Button) : DeckEvent;
public record ButtonReleased(int Button) : DeckEvent;
public record DeckConnected : DeckEvent;
public record DeckSoundRead : DeckEvent;
/// The deck painted over all rings by itself.
public record RingsPainted : DeckEvent;

/// How far a click turns a volume: about 1% when turned carefully, more the faster and the longer it is turned. The deck counts a knob's clicks only from
/// 0 to 20, so in a long turn the steps grow until the volume reaches its end together with that count. A careful turn runs out of count first, but clicks
/// past its end are reported too. Measured 2026-12-24: 40-75 ms a click in an ordinary turn, under 35 in a quick one.
public sealed class KnobFeel
{
    public const double Careful = 110; const double Pause = 700;
    double run, last = double.NegativeInfinity; int way; public float Volume { get; private set; } = -1;
    /// The volume after a turn, from the one it has now.
    public float Turn(float now, KnobTurned t, double at)
    {
        int n = Math.Abs(t.Delta), dir = Math.Sign(t.Delta); double before = at - last; bool same = dir == way && before < Pause + t.Gap * n; if (!same) run = 0; way = dir; last = at;
        if (before > 1500 || Volume < 0 || Math.Abs(now - Volume) > .25f && before > 400) Volume = now; // a slow program may still tell the one before
        // the first click after a pause says nothing about the speed
        double gap = same ? t.Gap : n > 1 ? Math.Min(t.Gap, 60) : Careful, pace = Math.Clamp(.5 * Math.Pow(60 / Math.Max(gap, 5), 1.25), .2, 1.6); float v = Volume;
        for (int i = n - 1; i >= 0; i--)
        {
            double p = KnobScale.Place(v), left = dir > 0 ? 20 - p : p, step = pace; run++;
            if (t.Step >= 0 && gap < Careful) { int room = 1 + (dir > 0 ? 20 - t.Step : t.Step) + i; step = Math.Max(step, Math.Min(1, Math.Max(run / 8, 2.0 / room)) * Math.Min(left / room, 2)); }
            float next = MathF.Round(KnobScale.At(p + dir * step) * 100) / 100; if (Math.Abs(next - v) < .0099f) next = MathF.Round(v * 100 + dir) / 100; v = Math.Clamp(next, 0, 1);
        }
        return Volume = v;
    }
}

/// The 20 steps of a knob as volumes: small ones where it is quiet, larger ones where it is loud.
public static class KnobScale
{
    static readonly int[] percent = [0, 1, 2, 4, 6, 9, 12, 16, 20, 25, 30, 36, 42, 48, 55, 62, 69, 76, 84, 92, 100];
    public static float Volume(int step) => percent[Math.Clamp(step, 0, 20)] / 100f;
    /// The same between the steps, and back.
    public static float At(double place) { place = Math.Clamp(place, 0, 20); int i = Math.Min((int)place, 19); return (float)(percent[i] + (percent[i + 1] - percent[i]) * (place - i)) / 100f; }
    public static double Place(float volume) { double v = Math.Clamp(volume, 0, 1) * 100; int i = 0; while (i < 19 && percent[i + 1] < v) i++; return Math.Min(20, i + (v - percent[i]) / (percent[i + 1] - percent[i])); }
    /// Where a knob should stand for a volume, with clicks left either way.
    public static int Stand(float volume) => volume <= .001f ? 0 : volume >= .999f ? 20 : Math.Clamp(Step(volume), 3, 17);
    public static int Step(float volume) { int best = 0; for (int i = 1; i <= 20; i++) if (Math.Abs(percent[i] - volume * 100) < Math.Abs(percent[best] - volume * 100)) best = i; return best; }
}

/// Turns raw 58-byte input reports into events.
public sealed class ReportDecoder(Action<DeckEvent> emit)
{
    // What a knob reports is a count inside the deck, 0 to 20. A click past either end leaves the number alone, but a report still comes for it (measured 2026-12-25).
    // Setting the count stalls the deck for a third of a second and makes it paint all six rings, so that is never done for a knob in use, only while nobody is
    // looking (Due). After setting it, a report keeps the old number until the next click.
    readonly int[] level = [-1, -1, -1, -1, -1, -1]; long used, set, since; int[] wanted = [-1, -1, -1, -1, -1, -1]; readonly double[] turned = new double[6]; bool aligned, beat;
    /// The time in ms; a test brings its own.
    public Func<double> Clock = () => System.Diagnostics.Stopwatch.GetTimestamp() * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    /// What the deck holds, as read from it.
    public void Holds(ReadOnlySpan<byte> now) { for (int i = 0; i < 6; i++) level[i] = now[i] & 31; }
    /// The six levels to give the deck now so that each knob stands where its volume is (-1: any), or null when there is nothing to do or it is not the time.
    /// Setting them makes the deck paint all rings anew, which shows. So it is done once after connecting, and when asked to (align), which is while nobody is looking.
    public byte[]? Due(int[] want, long now, bool align = false)
    {
        if (!want.AsSpan().SequenceEqual(wanted)) { wanted = [.. want]; since = now; }
        if (level[0] < 0) return null;
        if (aligned && !align || now - used < 1500 || now - since < 400 || now - set < 1500) return null;
        bool Off(int i) => wanted[i] >= 0 && Math.Abs(wanted[i] - level[i]) > 3;
        bool any = false; for (int i = 0; i < 6; i++) if (Off(i)) { level[i] = wanted[i]; any = true; } if (!any) return null;
        set = now; aligned = true; return [.. level.Select(x => (byte)x)];
    }
    static readonly byte[] ButtonBit = [0x08, 0x04, 0x02, 0x01];
    bool seeded, touching; int tx, ty; byte buttons, push; readonly byte[] knobs = new byte[6]; long lastTouch;

    public void Reset() { Release(); seeded = false; buttons = push = 0; level.AsSpan().Fill(-1); used = set = 0; aligned = beat = false; }

    void Release() { if (touching) { touching = false; emit(new TouchEvent(TouchPhase.Up, tx, ty)); } }

    /// Safety net: a held finger repeats ~11x/s, so silence means it lifted.
    public void Tick() { if (touching && Environment.TickCount64 - lastTouch > 600) Release(); }

    public void Feed(ReadOnlySpan<byte> r)
    {
        if (r.Length < 58 || r.IndexOfAnyExcept((byte)0) < 0) return; // idle filler
        byte sum = 0; foreach (var b in r[..0x39]) sum += b;
        if (sum != r[0x39]) return;

        // Every fifth of a second the deck reports by itself: once with this byte at 1, and right after it once more. Any other report is about something that happened.
        bool own = beat || r[17] != 0, alone = r[0] != 0x10 && (r[0] & 0x0F) == buttons; beat = r[17] != 0;
        if (r[0] == 0x10)
        {
            int x = Math.Clamp(r[2] | r[3] << 8, 0, 799), y = Math.Clamp(r[4] | r[5] << 8, 0, 479);
            lastTouch = Environment.TickCount64;
            if (!touching) { touching = true; tx = x; ty = y; emit(new TouchEvent(TouchPhase.Down, x, y)); }
            else if (x != tx || y != ty) { tx = x; ty = y; emit(new TouchEvent(TouchPhase.Move, x, y)); }
        }
        else
        {
            Release();
            byte now = (byte)(r[0] & 0x0F);
            for (int i = 0; i < 4; i++) if ((now & ~buttons & ButtonBit[i]) != 0) emit(new ButtonPressed(i)); else if ((buttons & ~now & ButtonBit[i]) != 0) emit(new ButtonReleased(i));
            buttons = now;
        }
        if (!seeded) { seeded = true; push = r[6]; r.Slice(8, 6).CopyTo(knobs); return; }
        alone &= r[6] == push; for (int i = 0; i < 6; i++) alone &= r[8 + i] == knobs[i];
        for (int i = 0; i < 6; i++)
        {
            if ((r[7] & 1 << i) != 0) used = Environment.TickCount64;
            if ((r[6] & ~push & 1 << i) != 0) emit(new KnobPushed(i, level[i]));
            // The bits above the level change on pushes. A change without a finger on the knob is not a turn.
            int v = r[8 + i] & 31, was = level[i] < 0 ? knobs[i] & 31 : level[i]; if (v == (knobs[i] & 31))
            {   // nothing changed at all, and only this knob is touched: a click past its end
                knobs[i] = r[8 + i]; if (alone && !own && r[7] == 1 << i && v == was && v is 0 or 20) Turn(i, v == 0 ? -1 : 1, v); continue;
            }
            // Clicked just before it was set: the deck still counts from the old number in this report, and from the new one in the next.
            int old = knobs[i] & 31; bool late = Environment.TickCount64 - set < 600 && Math.Abs(v - was) > 3 && Math.Abs(v - old) <= 3; if (late) (was, v) = (Math.Clamp(was, 3, 17), Math.Clamp(was, 3, 17) + v - old);
            knobs[i] = r[8 + i]; if (!late) level[i] = v; if (v == was || (r[7] & 1 << i) == 0) continue;
            Turn(i, v - was, v);
        }
        push = r[6];
        void Turn(int i, int by, int to) { double t = Clock(), gap = Math.Clamp((t - turned[i]) / Math.Abs(by), 1, 5000); turned[i] = t; emit(new KnobTurned(i, by, to, gap)); }
    }
}
