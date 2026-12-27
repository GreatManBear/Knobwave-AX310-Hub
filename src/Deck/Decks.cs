using System.Diagnostics;
using HidSharp;
namespace Knobwave.Deck;

public interface IDeck : IDisposable
{
    event Action<DeckEvent>? Event;
    bool Connected { get; }
    string Status { get; }
    void SendFrame(byte[] jpeg);
    /// Queues a small command (lights, brightness).
    void Send(byte[] feature);
    /// Asked for the next light order each time the deck has taken the last one; null when there is none. Relight asks again.
    /// It is given what the deck then holds in that register, or null if the deck never took the order.
    Func<byte[]?, byte[]?>? NextLight { get => null; set { } }
    void Relight() { }
    /// Where each of the six knobs should stand, 0 to 20; -1 is any place.
    int[] Knobs { get => []; set { } }
    /// True while nobody is looking: then all of them may be set.
    bool Align { get => false; set { } }
    /// Has the deck light its rings in this colour by itself when it powers on. Black for none.
    void StartLights(byte r, byte g, byte b) { }
    /// Leaves this picture up, dimmed, or none and a dark screen; the lights "off", "keep" as they are, or "colour" for the rings. Everything else is ignored until Unrest.
    void Rest(byte[]? jpeg, string lights, byte r, byte g, byte b) { }
    void Unrest() { }
    /// The PC is going off: from now on not even a touch takes back what Rest left.
    bool Ended { get => false; set { } }
    /// The deck's own sockets. Null until ReadSound has been answered; a DeckSoundRead event follows.
    DeckSound? Sound => null; void ReadSound() { }
    void SetSound(DeckLevel level, int value) { }
}
/// The last three: how loud what is plugged into the deck is in the headphones, mixed by the deck itself.
public enum DeckLevel { Headphones, LineOut, MicGain, HearMic, HearLine, HearConsole }
/// 0-20, the microphone's gain 0-56.
public sealed record DeckSound(int Headphones, int LineOut, int MicGain, int HearMic = 0, int HearLine = 0, int HearConsole = 0)
{
    public static int Max(DeckLevel l) => l == DeckLevel.MicGain ? 0x38 : 0x14;
    public int this[DeckLevel l] => l switch { DeckLevel.Headphones => Headphones, DeckLevel.LineOut => LineOut, DeckLevel.HearMic => HearMic, DeckLevel.HearLine => HearLine, DeckLevel.HearConsole => HearConsole, _ => MicGain };
    public DeckSound With(DeckLevel l, int v) { v = Math.Clamp(v, 0, Max(l)); return l switch { DeckLevel.Headphones => this with { Headphones = v }, DeckLevel.LineOut => this with { LineOut = v }, DeckLevel.HearMic => this with { HearMic = v }, DeckLevel.HearLine => this with { HearLine = v }, DeckLevel.HearConsole => this with { HearConsole = v }, _ => this with { MicGain = v } }; }
}

/// The physical deck. Reconnects by itself and stays off the bus while Creator Central runs.
public sealed class UsbDeck : IDeck
{
    public event Action<DeckEvent>? Event;
    public bool Connected { get; private set; }
    public string Status { get; private set; } = "Starting";
    readonly object write = new(), frame = new(); volatile bool resting, ready; public bool KeepPicture; public bool Ended { get; set; }
    public int Reports;
    HidStream? stream; volatile bool stop; readonly Thread thread; readonly ReportDecoder decoder;

    public static bool VendorAppRunning
    {
        get { var p = Process.GetProcessesByName("AVerMedia Creator Central"); foreach (var x in p) x.Dispose(); return p.Length > 0; }
    }

    public UsbDeck()
    {
        decoder = new(e => { if (resting) { if (Ended) return; Unrest(); } Event?.Invoke(e); });
        DeviceList.Local.Changed += Arrived;
        thread = new Thread(Run) { IsBackground = true, Name = "deck" };
        thread.Start(); new Thread(SendFeatures) { IsBackground = true, Name = "deck lights" }.Start();
    }

    readonly AutoResetEvent arrived = new(false); void Arrived(object? _, DeviceListChangedEventArgs e) => arrived.Set();
    void SetStatus(string s) { if (s != Status) { Status = s; Log.Write("deck: " + s); } }

    void Run()
    {
        while (!stop)
        {
            try
            {
                if (VendorAppRunning) SetStatus("Creator Central has the deck");
                else if (Ui.Standby.SignInClockRunning) SetStatus("Waiting for the sign-in clock to finish");
                else if (DeviceList.Local.GetHidDevices(Protocol.Vendor, Protocol.Product).FirstOrDefault() is not { } dev) SetStatus("AX310 not plugged in");
                else if (!dev.TryOpen(out HidStream s)) SetStatus("Could not open the AX310");
                else using (s) Session(s);
            }
            catch (Exception e) { SetStatus("Disconnected"); Log.Write("deck session ended: " + e.Message); }
            ready = false; lock (write) { Connected = false; stream = null; }
            arrived.WaitOne(2000); // or at once when something is plugged in
        }
    }

    void Session(HidStream s)
    {
        s.WriteTimeout = 1000; s.ReadTimeout = 250;
        Wake(s);
        decoder.Reset(); features.Clear();
        lock (write) { stream = s; Connected = true; }
        SetStatus("Connected"); if (!resting) Blank(); TakeKnobs();
        Event?.Invoke(new DeckConnected()); ready = true; queued.Set(); // lights only now: before, they would follow from what an earlier deck had
        var buf = new byte[65]; var silence = Stopwatch.StartNew(); var vendorCheck = Stopwatch.StartNew(); int rewakes = 0;
        while (!stop)
        {
            try
            {
                int n = s.Read(buf, 0, buf.Length);
                silence.Restart(); rewakes = 0; Reports++;
                if (n >= 59) decoder.Feed(buf.AsSpan(1, 58));
            }
            catch (TimeoutException) { }
            decoder.Tick(); if (!resting) { PlaceKnobs(); Raise(); } if (wantSound) AskSound(s);
            if (vendorCheck.ElapsedMilliseconds > 5000) { vendorCheck.Restart(); if (VendorAppRunning) return; }
            // An awake deck reports ~10x/s even when idle. Silence means it fell asleep (e.g. PC resumed).
            if (silence.ElapsedMilliseconds > 5000)
            {
                if (++rewakes > 3) throw new IOException("the deck sends no reports");
                Log.Write("deck silent, waking it");
                Wake(s); if (!resting) Blank(); silence.Restart(); Event?.Invoke(new DeckConnected());
            }
        }
    }

    /// Where each knob should stand, 0 to 20, or -1.
    public int[] Knobs { get; set; } = [-1, -1, -1, -1, -1, -1];
    public bool Align { get; set; }
    void PlaceKnobs() { if (decoder.Due(Knobs, Environment.TickCount64, Align) is not { } six) return; lock (write) { if (stream is null) return; stream.SetFeature(Protocol.KnobLevels(six)); } Log.Write("knobs placed: " + string.Join(' ', six)); Event?.Invoke(new RingsPainted()); }

    public void StartLights(byte r, byte g, byte b)
    {
        if (!Connected) return;
        try
        {
            using var timer = new Ui.PreciseTimer(); bool kept = false;
            lock (giving) // no other light order in between: the deck would store that colour
            {
                Give(Protocol.StartColour(r, g, b), timer); if (Read(0xC3, 3) is not { } c || !c.AsSpan().SequenceEqual([r, g, b])) { Log.Write("start lights: the deck did not take the colour, nothing saved"); return; }
                lock (write) { if (stream is null) return; stream.SetFeature(Protocol.Save); }
                for (int i = 0; i < 20 && !kept; i++) { Thread.Sleep(30); kept = Read(Protocol.Keep, 1) is [0]; }
                Give(Protocol.StartColour(0, 0, 0), timer); // for now: when the PC goes off, the rings should too
            }
            Log.Write(kept ? $"start lights: saved on the deck, {r:X2}{g:X2}{b:X2}" : "start lights: the deck did not confirm");
        }
        catch (Exception e) { Log.Write("start lights: " + e.Message); }
    }

    // PC sound turned down inside the deck by a knob comes back a step at a time, so nothing is suddenly loud.
    byte[]? raise; long raised;
    void Raise()
    {
        if (raise is not { } v || Environment.TickCount64 - raised < 150) return; raised = Environment.TickCount64; for (int i = 0; i < 3; i++) if (v[i] < 20) v[i]++;
        lock (write) { if (stream is null) return; stream.SetFeature(Protocol.PcLevels(v[0], v[1], v[2])); } if (v.All(x => x >= 20)) raise = null; Event?.Invoke(new RingsPainted());
    }
    /// The deck paints all rings whenever a knob or a mix is set, and that is what follows on connecting: in the colour it last remembered, each
    /// as far as its knob stands. So that colour is made black first, or the dials flash up at random.
    void Blank() { using var timer = new Ui.PreciseTimer(); Give(Protocol.AllRings(0, 0, 0), timer); }
    /// Gives the knobs a mix of their own.
    void TakeKnobs()
    {
        void Tell(byte[] f) { lock (write) stream?.SetFeature(f); Thread.Sleep(40); }
        byte[]? Ask(byte a, byte n) { for (int i = 0; i < 6; i++) if (Read(a, n) is { } r) return r; return null; }
        if (Ask(Protocol.RingMode, 1) is { } mode) Tell(Protocol.DrawRings(mode[0])); Tell(Protocol.KnobsOnSpare(true)); if (Ask(Protocol.MicRoute, 1) is { } route && route[0] > 15) Tell(Protocol.MicOnItsOwn(route[0])); Tell(Protocol.LineOutHeard);
        raise = Ask(Protocol.Heard, 6) is { } h && h.AsSpan(3, 3).IndexOfAnyExceptInRange((byte)20, (byte)20) >= 0 ? [.. h[3..6].Select(x => (byte)Math.Min(x & 31, 20))] : null;
        if (Ask(Protocol.Spare, 6) is { } spare) decoder.Holds(spare); else Log.Write("knobs: the deck did not say where they stand");
    }

    void Wake(HidStream s)
    {
        lock (write)
        {
            if (!resting) { s.SetFeature(Protocol.AllRings(0, 0, 0)); Thread.Sleep(12); }
            foreach (var c in Protocol.Wake()) { s.SetFeature(c); Thread.Sleep(10); }
            s.SetFeature(Protocol.Display((byte)Config.Current.ScreenBrightness)); Thread.Sleep(10);
        }
    }

    public void SendFrame(byte[] jpeg)
    {
        lock (frame) if (!resting) Put(jpeg);
    }
    void Put(byte[] jpeg)
    {
        Data.Traffic.Add("pictures to the deck", jpeg.Length); try { foreach (var c in Protocol.Chunks(jpeg)) lock (write) { if (stream is null) return; stream.Write(c); } }
        catch (Exception e) { Log.Write("frame dropped: " + e.Message); Thread.Sleep(100); }
    }

    public void Rest(byte[]? jpeg, string lights, byte r, byte g, byte b)
    {
        lock (frame)
        {
            if (!Connected) return; resting = KeepPicture = true; features.Clear(); if (jpeg is not null) Put(jpeg);
            try { using var timer = new Ui.PreciseTimer(); foreach (var f in Protocol.Leaving(jpeg is not null, lights, r, g, b)) Give(f, timer); } catch (Exception e) { Log.Write("standby: " + e.Message); }
        }
        Log.Write($"left on the deck: {(jpeg is null ? "dark" : "a picture")}, lights {lights}");
    }
    public void Unrest()
    {
        if (!resting) return; resting = KeepPicture = false; Send(Protocol.Display((byte)Config.Current.ScreenBrightness)); Send(Protocol.PanelOn); Event?.Invoke(new DeckConnected());
    }

    // Small commands have a thread of their own. Lights are asked for one by one, so what is sent is never out of date.
    readonly System.Collections.Concurrent.ConcurrentQueue<byte[]> features = new();
    public void Send(byte[] feature) { if (Connected && !resting && features.Count < 50) { features.Enqueue(feature); queued.Set(); } }
    public Func<byte[]?, byte[]?>? NextLight { get; set; } public void Relight() => queued.Set();
    readonly AutoResetEvent queued = new(false); readonly object ask = new(), giving = new();
    void SendFeatures()
    {
        using var timer = new Ui.PreciseTimer(); long since = 0; int from = 0; byte[]? answer = null;
        while (!stop)
        {
            try
            {
                if (ready && !resting && (features.TryDequeue(out var f) || (f = NextLight?.Invoke(answer)) is not null)) { if (since == 0) (since, from) = (Stopwatch.GetTimestamp(), Orders); var held = Give(f, timer); if (Protocol.Taken(f) >= 0) answer = held; continue; }
                if (since != 0 && Orders - from > 90) Log.Write($"lights: {Orders - from} orders in {Stopwatch.GetElapsedTime(since).TotalSeconds:0.0} s, {Late} sent again"); since = 0;
            }
            catch (Exception e) { Log.Write("light command dropped: " + e.Message); Thread.Sleep(100); }
            queued.WaitOne();
        }
    }
    /// Sends a command and, for lights, waits until the deck shows that very order as taken. It returns what the deck then holds.
    /// An older answer must not count: the next order would replace this one, and a light would be left standing.
    byte[]? Give(byte[] f, Ui.PreciseTimer timer)
    {
        int bit = Protocol.Taken(f); var answer = new byte[65];
        lock (giving) for (int tries = 0; tries < 3; tries++)
        {
            lock (write) { if (stream is null) return null; stream.SetFeature(f); } if (bit < 0) { timer.Wait(.012); return null; }
            timer.Wait(.004);
            for (long start = Stopwatch.GetTimestamp(); Stopwatch.GetElapsedTime(start).TotalMilliseconds < 100; timer.Wait(.001))
                lock (ask)
                {
                    lock (write) { if (stream is null) return null; stream.SetFeature(Protocol.Get(f[3], 10)); }
                    timer.Wait(.003); lock (write) { if (stream is null) return null; stream.GetFeature(answer); }
                    if (answer[1] == 0x81 && answer[3] == f[3] && (answer[5 + bit] & 0x80) == 0 && (bit == 0 ? answer.AsSpan(6, 5).SequenceEqual(f.AsSpan(6, 5)) : answer.AsSpan(5, 9).SequenceEqual(f.AsSpan(5, 9)))) { Orders++; return answer[5..15]; }
                }
            Late++;
        }
        return null;
    }
    /// Light orders taken, and times one had to be sent again.
    public int Orders, Late;
    public DeckSound? Sound { get; private set; } volatile bool wantSound; public void ReadSound() => wantSound = true;
    public void SetSound(DeckLevel level, int value) { if (Sound is not { } s) return; Sound = s.With(level, value); Send(Protocol.Set(Protocol.LevelAddress(level), (byte)Sound[level])); if (level >= DeckLevel.HearMic) Event?.Invoke(new RingsPainted()); }
    /// What a register holds right now, or null.
    public byte[]? Read(byte address, byte length)
    {
        lock (ask) lock (write) { if (stream is not { } s) return null; var r = new byte[65]; try { s.SetFeature(Protocol.Get(address, length)); Thread.Sleep(15); s.GetFeature(r); } catch (Exception e) { Log.Write("read: " + e.Message); return null; } return r[1] == 0x81 && r[3] == address ? r[5..(5 + length)] : null; }
    }
    void AskSound(HidStream s)
    {
        wantSound = false; var v = new int[6];
        for (int i = 0; i < 6; i++)
        {
            byte a = Protocol.LevelAddress((DeckLevel)i); var r = new byte[65]; lock (ask) lock (write) { s.SetFeature(Protocol.Get(a, 1)); Thread.Sleep(12); s.GetFeature(r); }
            if (r[1] != 0x81 || r[3] != a) { Log.Write($"deck did not answer for {(DeckLevel)i}"); return; } v[i] = i < 3 ? r[5] : Math.Min(r[5] & 31, 20);
        }
        Sound = new DeckSound(v[0], v[1], v[2], v[3], v[4], v[5]); Event?.Invoke(new DeckSoundRead());
    }

    public void Dispose()
    {
        stop = true; DeviceList.Local.Changed -= Arrived; arrived.Set(); queued.Set();
        try { lock (write) stream?.SetFeature(Protocol.KnobsOnSpare(false)); } catch { }
        if (!KeepPicture) try { lock (write) stream?.SetFeature(Protocol.Display(0xFF)); } catch { }
        thread.Join(1500);
    }
}

/// On-screen stand-in: mouse = touch, wheel over a column = knob, middle click = knob push, keys 1-4 = buttons.
public sealed class SimDeck : IDeck
{
    public event Action<DeckEvent>? Event;
    public bool Connected => true;
    public string Status => "Simulator";
    readonly Form form; readonly PictureBox box = new() { Dock = DockStyle.Fill };
    public SimDeck()
    {
        form = new Form { Text = "AX310 simulator (keys 1-4 = buttons, wheel = knob)", ClientSize = new Size(800, 480), FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, KeyPreview = true, AutoScaleMode = AutoScaleMode.None };
        form.Controls.Add(box);
        box.MouseDown += (_, e) => Raise(e.Button == MouseButtons.Middle ? new KnobPushed(Math.Clamp(e.X * 6 / 800, 0, 5)) : new TouchEvent(TouchPhase.Down, e.X, e.Y));
        box.MouseMove += (_, e) => { if (e.Button == MouseButtons.Left) Raise(new TouchEvent(TouchPhase.Move, Math.Clamp(e.X, 0, 799), Math.Clamp(e.Y, 0, 479))); };
        box.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) Raise(new TouchEvent(TouchPhase.Up, Math.Clamp(e.X, 0, 799), Math.Clamp(e.Y, 0, 479))); };
        form.MouseWheel += (_, e) => Raise(new KnobTurned(Math.Clamp(box.PointToClient(Cursor.Position).X * 6 / 800, 0, 5), Math.Sign(e.Delta)));
        form.KeyDown += (_, e) => { if (e.KeyCode is >= Keys.D1 and <= Keys.D4) { Raise(new ButtonPressed(e.KeyCode - Keys.D1)); Raise(new ButtonReleased(e.KeyCode - Keys.D1)); } };
        form.FormClosing += (_, e) => { if (e.CloseReason == CloseReason.UserClosing) Application.Exit(); };
        form.Show();
    }
    public void Raise(DeckEvent e) => Event?.Invoke(e);
    public void SendFrame(byte[] jpeg)
    {
        try { form.BeginInvoke(() => { var old = box.Image; using var ms = new MemoryStream(jpeg); box.Image = new Bitmap(ms); old?.Dispose(); }); } catch { }
    }
    public void Send(byte[] feature) { }
    public void Dispose() { if (!form.IsDisposed) form.Dispose(); }
}

/// Headless deck used by --shots to check the pages without hardware.
public sealed class ShotDeck : IDeck
{
    public event Action<DeckEvent>? Event;
    public bool Connected => true;
    public string Status => "Screenshots";
    public volatile byte[]? Last; public int Frames; public int[] Knobs { get; set; } = []; public string Start = ""; public void StartLights(byte r, byte g, byte b) => Start += $"{r:X2}{g:X2}{b:X2} "; public DeckSound? Sound { get; private set; } = new(17, 17, 30); public void SetSound(DeckLevel l, int v) => Sound = Sound!.With(l, v);
    public void Raise(DeckEvent e) => Event?.Invoke(e);
    public void SendFrame(byte[] jpeg) { Last = jpeg; Interlocked.Increment(ref Frames); }
    public byte[]? Rested; public string RestLights = ""; public void Rest(byte[]? jpeg, string lights, byte r, byte g, byte b) => (Rested, RestLights) = (jpeg, lights); public void Unrest() => RestLights = ""; public bool Ended { get; set; } public Func<byte[]?, byte[]?>? NextLight { get; set; }
    /// What the eye sees: 255 is a panel that is off, and like on the real deck a brightness does not switch it on.
    public volatile int Level; int set; public void Send(byte[] feature) { if (feature[1] != 1 || feature[2] != 0x0A) return; int v = feature[3]; if (v is not 0xFF and not 0xAA) set = v; if (v is 0xFF or 0xAA || Level != 0xFF) Level = v == 0xFF ? v : set; }
    public void Dispose() { }
}
