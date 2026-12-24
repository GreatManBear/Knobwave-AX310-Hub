namespace Knobwave.Deck;

/// Wire format of the AX310 control interface (07CA:1310).
/// Protocol facts from https://github.com/christianparpart/ax310 (Apache-2.0), see NOTICE.md.
static class Protocol
{
    public const int Vendor = 0x07CA, Product = 0x1310;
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
        return Command(0x01, 0x10, address, (byte)values.Length, values);
    }
    public static byte[] Get(byte address, byte length) => Command(0x81, 0x10, address, length);
    /// Headphone socket, line-out socket, microphone gain.
    public static byte LevelAddress(DeckLevel l) => l switch { DeckLevel.Headphones => 0x3C, DeckLevel.LineOut => 0x3D, _ => 0x1F };
    /// The deck's own volume for each knob's track, 0 to 20. A knob moves it by itself and says nothing more once it is at an end.
    public static byte[] KnobLevel(int knob, int level) => Set((byte)(0x27 + knob), (byte)Math.Clamp(level, 0, 20));
    /// The microphone's is kept in a second place too.
    public static byte[] MicLevel(int level) => Set(0x35, (byte)Math.Clamp(level, 0, 20));
    static byte[] Identity => Command(0x81, 0x01, 0, 0);
    static byte[] Serial => Command(0x81, 0xA0, 0, 1);
    static byte[] Commit { get { var b = new byte[65]; b[1] = 0xFE; b[3] = 5; b[4] = 0xB2; b[5] = 0xB7; return b; } }

    /// 25..100, or 0xFF to switch the panel off.
    public static byte[] Display(byte level) => Command(0x01, 0x0A, level, 0);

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
    /// it paints the ring in it by itself, nearly always with all ten lights.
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
        yield return Display(0xAA);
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
public record KnobTurned(int Knob, int Delta) : DeckEvent;
public record KnobPushed(int Knob) : DeckEvent;
/// 0 top-left, 1 top-right, 2 bottom-left, 3 bottom-right
public record ButtonPressed(int Button) : DeckEvent;
public record ButtonReleased(int Button) : DeckEvent;
public record DeckConnected : DeckEvent;
public record DeckSoundRead : DeckEvent;

/// Turns raw 58-byte input reports into events.
public sealed class ReportDecoder(Action<DeckEvent> emit, Action<int, int>? setLevel = null)
{
    // What a knob reports is the deck's own volume for its track, 0 to 20, and at either end it reports nothing more. So that volume is put back near the
    // top every few clicks: the knob never gets to an end, and what the deck plays stays as loud as it was. A report keeps the old number until the
    // next click, which counts from the new one.
    public const int Home = 18, Low = 15, High = 20; readonly int[] put = [-1, -1, -1, -1, -1, -1], rising = [-1, -1, -1, -1, -1, -1]; long rose;
    void Put(int i, int level) { if (setLevel is null) return; put[i] = level; setLevel(i, level); }
    /// The levels as the deck holds them after connecting. Low ones come up a step at a time, so nothing is suddenly loud.
    public void Levels(ReadOnlySpan<byte> now) { for (int i = 0; i < 6; i++) { int v = now[i] & 31; put[i] = v; if (v >= High) Put(i, Home); else if (v <= Low) rising[i] = v; } }
    public void Rise(long now)
    {
        if (now - rose < 200) return; rose = now;
        for (int i = 0; i < 6; i++) if (rising[i] >= 0) { Put(i, ++rising[i]); if (rising[i] >= Home) rising[i] = -1; }
    }

    static readonly byte[] ButtonBit = [0x08, 0x04, 0x02, 0x01];
    bool seeded, touching; int tx, ty; byte buttons, push; readonly byte[] knobs = new byte[6]; long lastTouch;

    public void Reset() { Release(); seeded = false; buttons = push = 0; put.AsSpan().Fill(-1); rising.AsSpan().Fill(-1); }

    void Release() { if (touching) { touching = false; emit(new TouchEvent(TouchPhase.Up, tx, ty)); } }

    /// Safety net: a held finger repeats ~11x/s, so silence means it lifted.
    public void Tick() { if (touching && Environment.TickCount64 - lastTouch > 600) Release(); }

    public void Feed(ReadOnlySpan<byte> r)
    {
        if (r.Length < 58 || r.IndexOfAnyExcept((byte)0) < 0) return; // idle filler
        byte sum = 0; foreach (var b in r[..0x39]) sum += b;
        if (sum != r[0x39]) return;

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
        for (int i = 0; i < 6; i++)
        {
            if ((r[6] & ~push & 1 << i) != 0) emit(new KnobPushed(i));
            // The bits above the level change on pushes. A change without a finger on the knob is not a turn.
            int v = r[8 + i] & 31, was = knobs[i] & 31, d = v - was; knobs[i] = r[8 + i]; if (d == 0) continue;
            if (put[i] >= 0 && Math.Abs(v - put[i]) <= Math.Abs(d)) d = v - put[i]; put[i] = -1; // or it was turned just before the level was put back
            if (v > Low) rising[i] = -1;
            if (rising[i] >= 0) { rising[i] = v; if (v <= 2) Put(i, rising[i] = 5); } // still on its way up
            else if (v is <= Low or >= High) Put(i, Home);
            if (d != 0 && (r[7] & 1 << i) != 0) emit(new KnobTurned(i, d));
        }
        push = r[6];
    }
}
