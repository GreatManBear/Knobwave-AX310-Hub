using System.Runtime.InteropServices;
using Knobwave.Deck;
namespace Knobwave.Ui;

enum Shade { Bright, Dim, Dark }

/// Dims the deck when nobody is around and switches it off together with the PC's screens. It fades like LumaGuard Desktop
/// does, 0.6 s down and 0.12 s up, and follows its Good night and Good morning. Windows often switches the screens off
/// first, or LumaGuard is not there at all, so that counts as well.
sealed class Rest
{
    /// Seconds since the PC was last used. Tests replace it.
    public static Func<double> PcIdle = static () => { var i = new LASTINPUTINFO { size = 8 }; return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.time) / 1000.0 : 0; };
    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public uint size, time; }
    [DllImport("user32")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);

    /// Good night only counts while the program that said it is running. Tests replace it.
    public static Func<bool> NightKept = static () => FindWindowW("LumaGuardMain", null) != 0;
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint FindWindowW(string kind, string? title);

    /// Something plays a video on the PC: players and browsers ask Windows to keep the screen on for as long as it runs, and only
    /// then; music does not. Asking takes a few microseconds. Tests replace it.
    public static Func<bool> Video = static () => CallNtPowerInformation(16 /* SystemExecutionState */, 0, 0, out uint kept, 4) == 0 && (kept & 2 /* ES_DISPLAY_REQUIRED */) != 0;
    [DllImport("powrprof")] static extern uint CallNtPowerInformation(int what, nint input, uint size, out uint output, uint room);

    public const double Down = .6, Up = .12, Awake = 60;
    bool screensOff, night; double offSince, looked = -1, watched = -1e9; /// When a video last ran on the PC or the deck.
    public double Watched => watched; public Shade Now { get; private set; } double level = -1, stepAt; int told = -1;
    /// The part of the usual brightness that is left, for the lights.
    public double Lights => Now switch { Shade.Bright => 1, Shade.Dim => Config.Current.DimToPercent / 100.0, _ => 0 };
    public bool Fading => told != Goal;
    public void Screens(bool off, double now) { if (off && !screensOff && !night) offSince = now; screensOff = off; }
    public void Night(bool on, double now) { if (on && !night) offSince = now; night = on; }
    /// The deck was started again, so it is as bright as it gets.
    public void Forget() { told = -1; level = -1; }

    /// touched = when the deck was last used; playing = moving pictures over the whole screen.
    /// Seconds since anyone used the PC or the deck, or a video ran on either.
    double Idle(double now, double touched) => Math.Min(Math.Min(PcIdle(), now - touched), now - watched);
    public Shade Decide(double now, double touched, bool playing)
    {
        var g = Config.Current; if (!g.RestWhenAway) return Now = Shade.Bright; if (night && !NightKept()) night = false;
        if (playing) watched = now; else if (now - looked >= 1) { looked = now; if (Video()) watched = now; }
        bool held = touched > offSince && now - touched < Awake; // a touch in the night lights it for a minute
        if ((night || screensOff && !playing) && !held) return Now = Shade.Dark;
        return Now = g.DimAfterMinutes > 0 && Idle(now, touched) >= g.DimAfterMinutes * 60 ? Shade.Dim : Shade.Bright;
    }
    /// Milliseconds until it is worth looking again. A dimmed deck looks often, so it is back at once.
    public int WaitMs(double now, double touched)
    {
        var g = Config.Current; if (Fading) return 25; if (!g.RestWhenAway) return 60000; if (Now == Shade.Dark) return 1000; if (Now == Shade.Dim) return 200;
        if (night || screensOff) return 1000; return g.DimAfterMinutes == 0 ? 60000 : (int)Math.Clamp((g.DimAfterMinutes * 60 - Idle(now, touched)) * 1000 + 50, 200, 60000);
    }
    static int Full => Config.Current.ScreenBrightness; const int Off = 0xFF, Least = 25;
    int Goal => Now switch { Shade.Bright => Full, Shade.Dim => Math.Max(Least, Full * Config.Current.DimToPercent / 100), _ => Off };
    /// One step of the fade; hands out a brightness when it is time for one.
    public void Step(double now, Action<byte[]> send)
    {
        if (told == Goal) { stepAt = 0; return; } if (level < 0) level = Full; double dt = stepAt == 0 ? .025 : Math.Min(.05, now - stepAt); stepAt = now; double to = Now == Shade.Dark ? Least : Goal;
        level = level > to ? Math.Max(to, level - dt * 100 / Down) : Math.Min(to, level + dt * 100 / Up); int next = level == to ? Goal : (int)level;
        if (next != told) send(Protocol.Display((byte)(told = next)));
    }
}
