using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Knobwave.Audio; using Knobwave.Data; using Knobwave.Deck; using Knobwave.Video;
using SkiaSharp;
namespace Knobwave.Ui;

abstract class Page(Engine e)
{
    protected readonly Engine E = e;
    public abstract string Name { get; }
    public virtual bool FullScreen => false;
    public virtual void Enter() { }
    public virtual void Leave() { }
    /// Longest the engine may sleep before calling Tick again. Pages driven by events leave this high.
    public virtual int WaitMs => 60000;
    /// Seconds between two pictures at least while the deck is dimmed.
    public virtual double Rest => .25;
    /// Whole pictures in motion: small files matter more than sharp colours.
    public virtual bool Film => false;
    /// Called after every wake-up; return true when the picture changed.
    public abstract bool Tick();
    public abstract void Paint(SKCanvas c);
    public abstract void Touch(TouchEvent t);
    /// The page's own button was pressed while it was already showing. False lets the button move on.
    public virtual bool Reselect() => false;
    /// A knob was turned. True if the page used it instead of the volume.
    public virtual bool Knob(int knob, int delta) => false;
    /// A finished picture that is the whole page right now, so nothing has to be drawn.
    public virtual byte[]? Picture => null;
}

/// Runs the pages. The UI thread sleeps until something signals it, draws only when something changed, and hands
/// finished frames to a sender thread so drawing the next one overlaps with the USB transfer.
sealed class Engine : IDisposable
{
    public readonly IDeck Deck; public readonly AudioService Audio; public readonly HubData Data; public readonly WebPlayer Web; public readonly ChromeLink Chrome; public readonly HomeAssistant Home; public readonly WebPlayer Sites; public readonly GoogleHome Google; public readonly LiveCamera Live;
    readonly ConcurrentQueue<Action> work = new(); readonly AutoResetEvent signal = new(false), send = new(false);
    readonly Page[] all; Page[] pages = []; readonly HubPage hub; readonly InboxPage inbox; readonly TabsPage tabsPage; readonly VideoPage video; readonly MixerPage mixer; readonly Thread thread, sender; volatile bool stop, dirty = true; byte[]? pending;
    public readonly PaceStats Pace = new();
    readonly WindowsLighting windows = new();
    readonly LightShow show = new(); double shownAt; readonly LightsPage lightsPage; readonly CleanPage clean; double cleanUntil = -1; bool lifted = true; readonly TuningPage tuning; readonly ComparePage compare;
    public readonly Discord Discord = new(); readonly PriceWatch prices = new(); public readonly Notices Notices = new();
    Page page; bool headerTouch; double toastAt = -10, toastFor = 1.5; string? toastKey; string toastText = "";
    int frames; double drawMs;
    float[] tabEnds = []; double tabHeld = -1; double pressedAt = -1; bool pressing; int pressX, pressY; readonly ClockPage clock; Page? before; SKRect offerAt; double lastUse = Now, heldSince = -1; int heldButton = -1; bool? micMuted;
    public static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    public Engine(IDeck deck, AudioService audio, HubData data, WebPlayer web, ChromeLink chrome, HomeAssistant home, WebPlayer sites, GoogleHome google, LiveCamera live)
    {
        Updates.Found += v => Toast($"Knobwave {v} is available", 6); Discord.Changed += Redraw; home.Rang += cam => Post(() => Rang(cam)); data.Changed += () => Post(() => { if (prices.Check(Data.Watch, Config.Current.PriceAlertPercent, DateTimeOffset.Now) is { } news) Toast(news, 6); });
        Live = live; live.Changed += Wake; home.Said += s => Toast(s, 3);
        Deck = deck; Audio = audio; Data = data; Web = web; Chrome = chrome; Home = home; Sites = sites; Google = google; clock = new ClockPage(this);
        all = [mixer = new MixerPage(this), video = new VideoPage(this), hub = new HubPage(this), new HomePage(this), new SecurityPage(this), new PcPage(this), new AppsPage(this), inbox = new InboxPage(this)]; tabsPage = new(this); lightsPage = new(this); compare = new(this); clean = new(this); tuning = new(this);
        Arrange();
        google.Said += s => Toast(s, 3); _ = Task.Run(WindowCapture.Warm);
        page = all.FirstOrDefault(p => p.Name.Equals(Config.Current.StartPage, StringComparison.OrdinalIgnoreCase)) ?? pages[0]; Notices.Changed += Redraw; Notices.Came += (n, count) => Post(() => Tell(n, count));
        deck.NextLight = held => show.Next(Now, held); deck.Event += e => { if (e is DeckConnected) show.Reset(); Post(() => Handle(e)); };
        audio.Changed += Wake; data.Changed += Wake; web.Changed += Wake; sites.Changed += Wake; google.Changed += Wake; chrome.Changed += Wake; Pc.Changed += Wake; home.Changed += Wake; Config.Changed += Redraw; Config.Changed += () => Post(() => { Arrange(); Lights(); }); windows.Changed += () => Post(Lights);
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSession;
        web.Level = Config.Current.VideoVolume; chrome.Changed += () => { if (chrome.Now?.Volume is { } v && v != heard) { heard = v; Post(() => Loudness(v, "chrome", true)); } };
        chrome.PlayRequested += (v, share) => { if (share) _ = Share(v); else Post(() => PlayOnDeck(v.Url, v.Time)); };
        sender = new Thread(Send) { IsBackground = true, Name = "sender" }; sender.Start();
        thread = new Thread(Run) { IsBackground = true, Name = "ui" }; thread.Start();
    }
    public void Dispose() { Microsoft.Win32.SystemEvents.SessionSwitch -= OnSession; windows.Dispose(); Macros.StopAll(); Notices.Dispose(); Discord.Dispose(); stop = true; signal.Set(); thread.Join(2000); send.Set(); sender.Join(1000); }
    string arranged = "?";
    /// The tabs as chosen, each always in the same place, also while another one is open.
    public void Arrange()
    {
        string now = string.Join(' ', Config.Current.TabOrder) + "|" + string.Join(' ', Config.Current.HiddenTabs); if (now == arranged) return; arranged = now;
        pages = [.. Tabs.Shown(TabNames).Select(n => all.First(p => p.Name == n))]; float w = Math.Clamp(540f / pages.Length, 56, 84); tabEnds = [.. pages.Select((_, i) => 4 + (i + 1) * w)]; TabMids = [.. pages.Select((_, i) => (int)(4 + (i + .5f) * w))]; dirty = true;
    }
    /// The middle of each tab, for the tests.
    public static int[] TabMids { get; private set; } = [];
    public void Wake() => signal.Set();
    public void Redraw() { dirty = true; signal.Set(); }
    /// Runs on the UI thread.
    public void Post(Action a) { work.Enqueue(a); signal.Set(); }
    public void Toast(string text, double seconds = 1.5) => Post(() => { toastKey = null; toastText = text; toastAt = Now; toastFor = seconds; dirty = true; });

    // The smart homes in use. By itself: Home Assistant once it is connected, and Google Home if it was ever signed in to.
    public bool UsesGoogle => Config.Current.SmartHome.ToLowerInvariant() switch { "google" or "both" => true, "homeassistant" => Config.Current.GoogleSeen && HaGone, _ => !HomeAssistant.Configured || Config.Current.GoogleSeen };
    /// Home Assistant is set up but has not answered for a while: a restart takes less.
    public bool HaGone => HomeAssistant.Configured && Home.Away > Patience; public static double Patience = 20;
    bool UsesHa => HomeAssistant.Configured && !Config.Current.SmartHome.Equals("google", StringComparison.OrdinalIgnoreCase);
    public IEnumerable<ISmartHome> Homes { get { if (UsesHa) yield return Home; if (UsesGoogle || !UsesHa) yield return Google; } }
    public ISmartHome HomeOf(Entity x) => x.FromGoogle ? Google : Home;
    public (object, object, bool) ThingsStamp => (UsesHa ? Home.Entities : [], UsesGoogle ? Google.Entities : [], UsesHa && Home.Connected); (object, object, bool) stamp; List<Entity> things = [];
    public List<Entity> Things { get { var now = ThingsStamp; if (now != stamp) { stamp = now; bool instead = HaGone && UsesGoogle && Google.Entities.Count > 0; things = Doubles.Merge(UsesHa && !instead ? Home.Entities : [], UsesGoogle || !UsesHa ? Google.Entities : [], Home.Connected); } return things; } }

    double beatFrom, beatStep;
    /// The first beat at or after a moment.
    double Beat(double after)
    {
        double step = 1.0 / Config.Current.MaxFps; if (step != beatStep) { beatFrom = beatStep == 0 ? after : beatFrom + Math.Floor((after - beatFrom) / beatStep) * beatStep; beatStep = step; } // a new rhythm carries on from the last beat
        double from = beatFrom + Volatile.Read(ref nudged); return from + Math.Ceiling((after - from) / step) * step;
    }
    double nudged; public void Nudge(double seconds) => Volatile.Write(ref nudged, nudged + seconds);
    double due; // when the next picture may leave for the deck
    void Send()
    {
        using var timer = new PreciseTimer();
        while (!stop)
        {
            send.WaitOne();
            // Even steps: a picture that is early waits for its turn, one that is late moves the rhythm along.
            // Tuned to the screen, a late one waits for the next beat too, unless nothing was moving.
            bool beat = Config.Current.SteadyPictures; double early = Volatile.Read(ref due) - Now; if (beat && early is <= 0 and > -.25) early = Beat(Now) - Now; if (early > 0) timer.Wait(early);
            if (Interlocked.Exchange(ref pending, null) is not { } jpeg) continue;
            double step = 1.0 / Config.Current.MaxFps; Volatile.Write(ref due, beat ? Beat(Now + step * .6) : (early > 0 ? due : Now) + step);
            signal.Set(); // the slot is free: draw the next one while this one is on the wire
            double start = Now; Deck.SendFrame(jpeg); Pace.Sent(start, Now);
        }
    }

    void Run()
    {
        using var surface = SKSurface.Create(new SKImageInfo(800, 480, SKColorType.Bgra8888, SKAlphaType.Opaque));
        using var timer = new PreciseTimer(); double cost = .006; page.Enter(); int minute = -1;
        while (!stop)
        {
            int wait = 60000;
            try
            {
                while (work.TryDequeue(out var a)) a();
                if (page.Tick()) dirty = true;
                Background();
                var clock = DateTime.Now; if (clock.Minute != minute) { minute = clock.Minute; dirty = true; }
                if (pressedAt > 0 && !pressing && Now - pressedAt >= .12) { pressedAt = -1; dirty = true; }
                if (cardAt > 0 && Now - cardAt >= CardTime) { cardAt = -1; dirty = true; } if (tabHeld > 0 && Now - tabHeld > .65) { tabHeld = -1; OpenTabs(page.Name); }
                double toastLeft = toastAt + toastFor - Now; if (toastAt > 0 && toastLeft <= 0) { toastAt = -10; dirty = true; }

                if (coarser > 0 && Now - drawnAt > .15) { coarser = 0; dirty = true; } // it stands still again: once more in full
                double gap = Volatile.Read(ref due) - cost - .003 - Now; // as late as possible, so the picture is fresh when it leaves
                if (rest.Now == Shade.Dim) gap = Math.Max(gap, drawnAt + page.Rest - Now); // nobody is looking: four pictures a second at most
                if (dirty && rest.Now != Shade.Dark && Deck.Connected && Volatile.Read(ref pending) is null && gap <= 0)
                {
                    dirty = false; double start = Now; if (start - drawnAt < .5) movingAt = start; quick = start - drawnAt < .06 ? quick + 1 : 0; drawnAt = start;
                    byte[] jpg; if (toastAt <= 0 && pressedAt <= 0 && cardAt <= 0 && page.Picture is { } whole) jpg = whole;
                    else { Paint(surface.Canvas); surface.Canvas.Flush(); using var pix = surface.PeekPixels(); jpg = Compress(pix); }
                    if (!jpg.AsSpan().SequenceEqual(shown) || start - shownFrom > 30) { shownFrom = start; Volatile.Write(ref pending, shown = jpg); send.Set(); } // the deck keeps its picture, so the same one is not sent twice
                    double took = Now - start; drawMs += took * 1000; cost = Math.Min(.018, Math.Max(took, cost * .97));
                    if (++frames % 5000 == 0) { Log.Write($"5000 frames, {drawMs / 5000:0.0} ms to draw each"); drawMs = 0; }
                }
                wait = Math.Min(Math.Min(rest.Now == Shade.Bright ? page.WaitMs : Math.Max((int)(page.Rest * 1000), page.WaitMs), rest.WaitMs(Now, lastUse)), (60 - clock.Second) * 1000 + 20);
                if (pressedAt > 0 && !pressing) wait = Math.Min(wait, 60); if (heldSince > 0) wait = Math.Min(wait, 60); if (TimerEnds > 0) wait = Math.Min(wait, (int)Math.Clamp(TimerLeft * 1000 + 5, 1, 60000)); if (flashUntil > 0) wait = Math.Min(wait, (int)Math.Clamp((flashUntil - Now) * 1000 + 5, 1, 60000));
                if (coarser > 0) wait = Math.Min(wait, 160); if (cardAt > 0) wait = Math.Min(wait, (int)Math.Clamp((cardAt + CardTime - Now) * 1000 + 5, 1, 60000)); if (tabHeld > 0) wait = Math.Min(wait, 60);
                if (show.Animated) wait = Math.Min(wait, (int)Math.Clamp((shownAt + show.Every - Now) * 1000 + 1, 1, 250));
                if (Config.Current.IdleClockMinutes is > 0 and var idle && MaySave) wait = Math.Min(wait, (int)Math.Clamp((lastUse + idle * 60 - Now) * 1000 + 20, 1, 60000));
                if (UsesHa && !Home.Connected && Home.Away is var away && away < Patience) wait = Math.Min(wait, (int)((Patience - away) * 1000) + 20);
                if (watched.Count > 0) wait = Math.Min(wait, 500); if (toastAt > 0) wait = Math.Min(wait, (int)(toastLeft * 1000) + 10);
                if (dirty && rest.Now != Shade.Dark)
                {
                    if (!Deck.Connected) wait = 1000; else if (rest.Now == Shade.Dim) wait = Math.Min(wait, (int)Math.Clamp((drawnAt + page.Rest - Now) * 1000 + 1, 1, 250));
                    else if (Volatile.Read(ref pending) is null) { double left = Volatile.Read(ref due) - cost - .003 - Now; if (left > 0) timer.Wait(signal, Math.Min(left, .1)); continue; }
                    else wait = 100; // the sender signals when it takes the waiting picture
                }
            }
            catch (Exception ex) { Fault(ex); wait = 200; }
            signal.WaitOne(Math.Max(1, wait));
        }
        page.Leave();
    }

    readonly JpegWriter writer = new();
    static byte[] Usual(SKPixmap pix, int q) { using var jpg = pix.Encode(new SKJpegEncoderOptions(q, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)); return jpg.ToArray(); }
    /// Snow, confetti and film grain can make a file larger than the deck takes: then a coarser one.
    internal static byte[] Fitting(byte[] file, SKPixmap pix, int q) { while (file.Length > Protocol.MostBytes && q > 30) file = Usual(pix, q -= 15); return file; }
    // The deck takes about 2 KB a millisecond, so at 30 a second larger files would come late: while a page keeps moving they are made a little coarser.
    const int Quick = 64_000; int quick, coarser; public bool Coarse => coarser > 0;
    unsafe byte[] Compress(SKPixmap pix)
    {
        int q = Config.Current.JpegQuality; if (!Config.Current.FastPictures) return Fitting(Usual(pix, q), pix, q); bool sharp = Config.Current.SharpColours && !page.Film;
        if (quick < 3 || !sharp) coarser = 0; else if (shown?.Length > Quick && q - coarser > 70) coarser += 5;
        return Fitting(writer.Write((byte*)pix.GetPixels(), pix.RowBytes, q - coarser, sharp), pix, q - coarser);
    }
    public unsafe void Bench()
    {
        using var on = SKSurface.Create(new SKImageInfo(800, 480, SKColorType.Bgra8888, SKAlphaType.Opaque)); double paint = 0; const int N = 400; for (int i = 0; i < 50; i++) Paint(on.Canvas);
        double t = Now; for (int i = 0; i < N; i++) { Paint(on.Canvas); on.Canvas.Flush(); } paint = (Now - t) * 1000 / N; using var pix = on.PeekPixels(); string all = $"paint {paint:0.00} ms";
        foreach (int q in new[] { 90, 85, 80 }) { long size = 0; t = Now; for (int i = 0; i < N; i++) { using var j = pix.Encode(new SKJpegEncoderOptions(q, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore)); size = j.Size; } all += $", jpeg {q}: {(Now - t) * 1000 / N:0.00} ms {size / 1024} KB"; }
        var own = new JpegWriter(); int length = 0; t = Now; for (int i = 0; i < N; i++) length = own.Write((byte*)pix.GetPixels(), pix.RowBytes, 90 - i % 2).Length; all += $", own, everything: {(Now - t) * 1000 / N:0.00} ms {length / 1024} KB"; t = Now; for (int i = 0; i < N; i++) length = own.Write((byte*)pix.GetPixels(), pix.RowBytes, 90 - i % 2, true).Length; all += $", sharp colours: {(Now - t) * 1000 / N:0.00} ms {length / 1024} KB";
        double busy = 0; long squares = 0; for (int i = 0; i < N; i++) { Thread.Sleep(5); Paint(on.Canvas); using (var ink = new SKPaint { Color = new((byte)i, 200, 90) }) for (int k = 0; k < 6; k++) on.Canvas.DrawRect(104 + k * 133, 150 + (i * 7 + k * 31) % 200, 4, 220, ink); on.Canvas.Flush(); t = Now; own.Write((byte*)pix.GetPixels(), pix.RowBytes, 90); busy += Now - t; squares += own.Changed; }
        all += $", own, six meters moving: {busy * 1000 / N:0.00} ms, {squares / N} of 1500 squares"; Log.Write(all);
    }
    /// Pages that failed since the start; the install check reads it.
    public static int Faults; string lastFault = "";
    /// A page that breaks must not take the deck with it: note it once and go back to the mixer.
    void Fault(Exception ex)
    {
        Faults++; if (ex.Message != lastFault) Log.Write($"{page.Name} page: {lastFault = ex.Message}\r\n{ex}"); dirty = true; if (page == mixer) return;
        string name = page.Name; try { page.Leave(); } catch (Exception e) { Log.Write("leaving page: " + e.Message); }
        page = mixer; mixer.Enter(); Lights(); Toast(name + " hit a problem");
    }

    void Handle(DeckEvent e)
    {
        if (e is DeckSoundRead) { dirty = true; return; } if (e is RingsPainted) { for (int i = 0; i < 6; i++) show.Turned(i, Now); Lights(); return; } if (cleanUntil > 0 && e is not DeckConnected) return;
        if (!lifted && e is TouchEvent f) { if (f.Phase != TouchPhase.Down) return; lifted = true; } // the cloth is still on it
        if (e is not DeckConnected) lastUse = Now;
        if (page == clock && clock.Locked && e is not (DeckConnected or KnobTurned or KnobPushed)) return;
        if (page == clock && clock.Idle && !clock.Locked && e is ButtonPressed) { Back(); return; } // a knob only shows its volume over it
        if (e is KnobTurned or KnobPushed) show.Turned(e is KnobTurned a ? a.Knob : ((KnobPushed)e).Knob, Now, e is KnobTurned { Step: >= 0 });
        switch (e)
        {
            case DeckConnected: rest.Forget(); shown = null; Lights(); dirty = true; break;
            case ButtonReleased r when Pressed(r.Button) is { Length: > 0 } own: if (r.Button == heldButton) { heldSince = -1; heldButton = -1; Actions.Run(this, own); dirty = true; } break;
            case ButtonPressed b when Pressed(b.Button) != "": heldButton = b.Button; heldSince = Now; break; // your own action, on release, so holding stays possible
            case ButtonReleased r: if (r.Button == heldButton) { heldSince = -1; heldButton = -1; if (r.Button == 3) PlayPause(); } break;
            case ButtonPressed { Button: 3 }: heldButton = 3; heldSince = Now; break; // acts on release, or on hold
            case ButtonPressed { Button: 2 }: // Hub, then the other tabs in turn, without the two that have a button
                heldButton = 2; heldSince = Now; var round = pages.Where(p => p != mixer && p != video).ToArray(); int at = Array.IndexOf(round, page); if (at < 0) Go(round.Contains(hub) || round.Length == 0 ? hub : round[0]); else if (!page.Reselect()) Go(round[(at + 1) % round.Length]); dirty = true; break;
            case ButtonPressed b: heldButton = b.Button; heldSince = Now; if (page == all[b.Button]) page.Reselect(); else Go(b.Button); dirty = true; break;
            case KnobTurned k when page.Knob(k.Knob, k.Delta): Lights(); dirty = true; break;
            case KnobTurned k when ChannelFor(k.Knob) is { } ch: turned[k.Knob] = Now; stands[k.Knob] = k.Step; if (k.Step >= 0) Feel(k, ch); else Audio.Change(ch.Key, k.Delta * Config.Current.VolumeStepPercent / 100f); VolumeToast(ch.Key); Lights(); break;
            case KnobTurned or KnobPushed when page != mixer && Waiting(e) is { } name: Toast(name + " isn't playing"); break;
            case KnobPushed k when ChannelFor(k.Knob) is { } ch: turned[k.Knob] = Now; stands[k.Knob] = k.Step; Audio.ToggleMute(ch.Key); VolumeToast(ch.Key); Lights(); break;
            case TouchEvent t:
                pressing = t.Phase != TouchPhase.Up; if (t.Phase == TouchPhase.Down) { pressX = t.X; pressY = t.Y; } else if (Math.Abs(t.X - pressX) + Math.Abs(t.Y - pressY) > 24) pressedAt = -1; if (t.Phase == TouchPhase.Down) pressedAt = Now; dirty = true;
                if (t.Phase == TouchPhase.Down && cardAt > 0 && CardAt.Contains(t.X, t.Y)) { cardAt = -1; swallow = true; OpenInbox(); } if (swallow) { swallow = t.Phase != TouchPhase.Up; break; }
                if (t.Phase == TouchPhase.Up || pressedAt < 0 || t.Y > 80) tabHeld = -1;
                if (t.Phase == TouchPhase.Down) headerTouch = !page.FullScreen && t.Y < 56;
                if (headerTouch && offerAt.Contains(t.X, 30)) { if (t.Phase == TouchPhase.Down) TakeOver(); } else if (headerTouch) { if (t.Phase == TouchPhase.Down && t.X >= tabEnds[^1] + 6) OpenClock(); else if (t.Phase == TouchPhase.Down) { int i = Math.Max(0, Array.FindIndex(tabEnds, x => t.X < x)); if (t.X >= tabEnds[^1]) i = pages.Length - 1; if (page == pages[i]) page.Reselect(); else Go(pages[i]); tabHeld = Now; dirty = true; } }
                else page.Touch(t);
                break;
        }
    }

    public Page Page => page; public string[] TabNames => [.. all.Select(p => p.Name)]; public void Go(string name) { int i = Array.FindIndex(all, p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (i >= 0) Go(i); }
    /// Where you were before the Video page. What is finished there goes back to it, so nobody is left on a page with nothing to do.
    Page? cameFrom; bool saverBefore = true;
    public void Done()
    {
        var (to, old) = (cameFrom ?? mixer, before); if (page == to) return; if (saverBefore) { before = to; Save(); before = to; return; }
        if (all.Contains(to)) Go(to); else { Open(to); before = old; }
    }
    /// By its usual place, shown as a tab or not: 0 is the mixer, 1 video, 2 the hub.
    public void Go(int i) => Go(all[i]);
    void Go(Page to)
    {
        if (to == video && page != video) { saverBefore = page == clock && clock.Idle; cameFrom = saverBefore ? before : page; }
        if (to == inbox) cardAt = -1; dirty = true; if (page == to) return;
        page.Leave(); page = to; page.Enter(); Lights();
    }
    public void OpenDeals() { Go(hub); hub.ShowDeals(); } public void OpenInbox(string only = "") { Go(inbox); inbox.Only(only); }
    /// Which tabs there are, and in what order.
    public void OpenTabs(string? one = null) { tabsPage.Choose(one ?? pages[0].Name); Open(tabsPage); }
    public void OpenPresets() { if (page != mixer) Go(0); mixer.ShowPresets(); dirty = true; }
    public void OpenClock() => Open(clock); public void OpenLights() { lightsPage.Show(false); Open(lightsPage); } public void OpenDisplay() { lightsPage.Show(true); Open(lightsPage); }
    /// Somebody is at the door: the camera comes up by itself, wherever the deck was, and goes again after a while if nobody touches it.
    Page? rangOver; bool rangSaver; double rangAt = -1; public static double RingSeconds = 45;
    void Rang(string? cam)
    {
        if (!Config.Current.DoorbellPopup || cleanUntil > 0) return; Log.Write("doorbell"); if (rest.Now != Shade.Dark) flashUntil = Now + 5; Toast("Someone is at the door", 4); int at = Array.FindIndex(all, p => p is SecurityPage);
        if (cam is null || at < 0 || page == clock && clock.Locked) { lastUse = Now; Lights(); return; } // never past the lock screen
        if (rangAt < 0) (rangOver, rangSaver) = (page, page == clock && clock.Idle); rangAt = lastUse = Now; Go(at); ((SecurityPage)page).Answer(cam); Lights();
    }
    void Unring()
    {
        if (rangAt < 0) return; if (page is not SecurityPage || page == rangOver) { rangAt = -1; return; } if (Now - Math.Max(rangAt, lastUse) < RingSeconds) return;
        rangAt = -1; if (rangSaver) Save(); else if (Array.IndexOf(all, rangOver) is >= 0 and var i) Go(i); else Save();
    }
    /// Back to the brightness that is due, after a slider showed another one.
    public void Brightness() => rest.Forget(); public void OpenTuning() => Open(tuning); public void OpenCompare() => Open(compare);
    /// What the deck shows, for the picture in the settings, and a touch or turn made there.
    public byte[]? Shown => Volatile.Read(ref shown); public SKColor[] LightsNow => show.Picture(Now); public void Feed(DeckEvent e) => Post(() => Handle(e));
    /// How large the last picture was.
    public int Bytes => shown?.Length ?? 0;
    public void Clean() { cleanUntil = Now + CleanPage.Seconds; fromDisplay = page == lightsPage; Open(clean); } bool fromDisplay; public double CleanLeft => Math.Max(0, cleanUntil - Now);
    void Cleaned() { cleanUntil = -1; lifted = false; lastUse = Now; if (page == clean) Back(); show.Reset(); Lights(); } // the deck paints a ring by itself when its knob is turned
    void Open(Page p)
    {
        if (page == p) return; if (all.Contains(page)) before = page; page.Leave(); page = p; if (p == clock) clock.Idle = false; p.Enter(); Lights(); dirty = true;
    }
    public void Back() { if (page == tuning || page == compare || page == clean && fromDisplay) Open(lightsPage); else if (!all.Contains(page)) Go(Math.Max(0, Array.IndexOf(all, before))); }
    void OnSession(object _, Microsoft.Win32.SessionSwitchEventArgs e) => Post(() =>
    {
        if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionLock) { Macros.StopAll(); Open(clock); clock.Locked = true; dirty = true; }
        else if (e.Reason == Microsoft.Win32.SessionSwitchReason.SessionUnlock && clock.Locked) { clock.Locked = false; lastUse = Now; Back(); }
    });

    public double TimerEnds { get; private set; } = -1; public double TimerLeft => TimerEnds > 0 ? Math.Max(0, TimerEnds - Now) : 0; double flashUntil = -1;
    public string TimerFrom { get; private set; } = "";
    /// Zero cancels.
    public void StartTimer(double seconds, string from = "") { TimerFrom = from; TimerEnds = seconds > 0 ? Now + seconds : -1; dirty = true; }

    readonly List<(Entity Item, bool Want, int No, double At)> watched = [];
    /// Follows a lock, door or alarm that was pressed, whatever page is open, and says how it ended.
    public void Watch(Entity x, bool want, int no) { watched.RemoveAll(w => w.Item.Id == x.Id); watched.Add((x, want, no, Now)); dirty = true; }
    string? Outcome(Entity x, bool want, int no, double at)
    {
        var last = HomeOf(x).Last; var how = last?.No == no ? last.Reply : Reply.Sent; string note = last?.No == no ? last.Note : ""; var now = HomeOf(x).Entities.FirstOrDefault(y => y.Id == x.Id);
        if (how == Reply.Sending) return Now - at < 25 ? null : x.Name + ": no answer";
        if (how is Reply.Pin or Reply.Wrong) return x.Name + ": wrong PIN"; if (how == Reply.Blocked) return "Too many tries. Wait a while.";
        if (how is Reply.Failed or Reply.Yes) return $"{x.Name}: {(note == "" ? "did not work" : note)}";
        if (now?.Is(want) == true) return $"{x.Name}: {now.Words.ToLowerInvariant()}";
        return how == Reply.Quiet || Now - at > 100 ? x.Name + " has not reported back" : null;
    }
    void Announce()
    {
        for (int i = watched.Count - 1; i >= 0; i--) { var (x, want, no, at) = watched[i]; if (Outcome(x, want, no, at) is { } say) { watched.RemoveAt(i); Toast(say, 4); } }
    }

    /// Nobody there: less light, fewer pictures, and in the dark none at all.
    readonly Rest rest = new(); double drawnAt, movingAt = -99, shownFrom; byte[]? shown; bool sleptOnClock; 
    public Shade Shade => rest.Now; public void ScreensOff(bool off) => Post(() => { rest.Screens(off, Now); }); public void Night(bool on) => Post(() => { rest.Night(on, Now); });
    /// For the tests: as if the deck had not been touched for this long.
    public void Forget(double seconds) => Post(() => lastUse = Now - seconds);
    void Dim()
    {
        var was = rest.Now; bool away = rest.Away; var now = rest.Decide(Now, lastUse, page.FullScreen && all.Contains(page) && Now - movingAt < 20);
        if (Now - rest.Watched < 1.5) Pc.Seen(); if (away != rest.Away && now == was) Lights();
        if (now != was)
        {
            Log.Write(now == Shade.Bright ? "deck: bright again" : $"deck: {was} -> {now}{(rest.Away || now == Shade.Dark ? ", nobody there" : "")}"); Audio.Calm = now != Shade.Bright; dirty = true;
            if (now == Shade.Dark && !Covered) { Open(clock); clock.Idle = sleptOnClock = true; } // lets go of video, cameras and meters
            else if (now == Shade.Dim && MaySave && Config.Current.IdleClockMinutes > 0) { Open(clock); clock.Idle = sleptOnClock = true; } // the screen saver
            else if (now == Shade.Bright && sleptOnClock) { sleptOnClock = false; if (Config.Current.IdleClockMinutes == 0 && page == clock && clock.Idle && !clock.Locked) Back(); } // otherwise it stays until the deck itself is used
            Lights();
        }
        if (Deck.Connected) rest.Step(Now, Deck.Send);
    }
    /// The screen saver, by itself or asked for by a tap on the clock.
    public void Save() { if (page != clock) Open(clock); clock.Idle = true; dirty = true; }
    /// The screen saver or the lock screen is on, and whether the first may come now: not over a video.
    bool Covered => page == clock && clock.Resting; bool MaySave => page == clock ? !clock.Resting : !page.FullScreen;
    /// Something new in the Inbox: a card for a moment, also on the screen saver. Not on the lock screen, over a video, or in the dark.
    Notice? card; int cardMore; double cardAt = -1; bool swallow; const double CardTime = 6; static readonly SKRect CardAt = new(90, 372, 710, 464);
    public bool CardUp => cardAt > 0;
    void Tell(Notice n, int count)
    {
        if (Config.Current.NoticeCards is "count" || page == video || page == inbox || page == clock && clock.Locked || rest.Now == Shade.Dark || cleanUntil > 0) return; (card, cardMore, cardAt) = (n, count - 1, Now); dirty = true;
    }
    void PaintCard(SKCanvas c)
    {
        if (card is not { } n) return; bool brief = Config.Current.NoticeCards == "app"; var r = CardAt; c.Box(new SKRect(r.Left - 2, r.Top - 2, r.Right + 2, r.Bottom + 2), Draw.Accent, 18); c.Box(r, Draw.Panel, 16);
        c.AppIcon(InboxPage.Icon(n, Redraw), n.App, SKRect.Create(r.Left + 18, r.Top + 22, 48, 48), Draw.Accent); float x = r.Left + 84, end = r.Right - 20; string more = cardMore > 0 ? $"+{cardMore} more" : ""; if (more != "") { c.Label(more, end, r.Top + 38, 16, Draw.Dim, false, SKTextAlign.Right); end -= Draw.Measure(more, 16, false) + 12; }
        c.Label(brief ? n.App : n.Title, x, r.Top + 39, 20, Draw.Text, true, max: end - x); c.Label(brief ? n.Mail ? "New mail" : "Something new" : n.Text, x, r.Top + 67, 18, Draw.Dim, max: r.Right - 20 - x);
    }
    /// Things that happen without anyone touching the page.
    void Background()
    {
        if (cleanUntil > 0) { lastUse = Now; if (Now >= cleanUntil) Cleaned(); } Announce(); Unring(); Dim(); Place();
        if (TimerEnds > 0 && Now >= TimerEnds) { TimerEnds = -1; flashUntil = Now + 8; Toast("Time is up"); System.Media.SystemSounds.Exclamation.Play(); lastUse = Now; Lights(); }
        if (flashUntil > 0 && Now > flashUntil) { flashUntil = -1; Lights(); }
        if (show.Animated && (Now - shownAt >= show.Every - .001 || Now - turned.Max() < DialTime && Dials() is { } d && dials is not null && !d.SequenceEqual(dials))) Lights();
        if (Audio.State.Mic is { } m && m.Muted != micMuted) { micMuted = m.Muted; Lights(); }
        if (heldSince > 0 && Now - heldSince > .75) { int b = heldButton; heldSince = -1; heldButton = -1; Held(b); }
        int idle = Config.Current.IdleClockMinutes; if (idle > 0 && MaySave && Now - lastUse > idle * 60) Save(); // only the deck counts here: the PC may well be in use, or play a video
    }
    public void PlayPause() { Media.PlayPause(); _ = Task.Delay(250).ContinueWith(_ => Media.Current()).Unwrap().ContinueWith(t => Toast(t.Status == TaskStatus.RanToCompletion && t.Result is { } k ? k.Title : "Play / pause")); }
    void Held(int button)
    {
        var g = Config.Current; string what = button switch { 0 => g.HoldMixerButton, 1 => g.HoldVideoButton, 2 => g.HoldHubButton, _ => g.HoldPlayButton };
        Actions.Run(this, what);
    }
    static string Pressed(int button) { var g = Config.Current; return button switch { 0 => g.PressMixerButton, 1 => g.PressVideoButton, 2 => g.PressHubButton, _ => g.PressPlayButton }; }
    public void PlayOnDeck(string url, double time, double? volume = null) { Go(1); if (Played is { } p) p(url, time, volume); else video.Play(url, time, volume); }
    double heard = -1;
    /// As loud here as it was there: the video's own volume, times the browser's in the mixer, against that of the deck's player.
    double? Loudness(double? video, string program, bool quietly = false)
    {
        if (video is not { } v) return null; Channel? Of(string key) => Audio.State.Apps.FirstOrDefault(a => a.Key == key && a.Here); double there = Of(program) is { } b ? b.Muted ? 0 : b.Volume : 1, here = Of("msedgewebview2")?.Volume ?? 1;
        double x = here > .01 ? Math.Clamp(v * there / here, 0, 1) : v; if (Config.Current.VideoVolume is not { } old || Math.Abs(old - x) > .004) { Config.Current.VideoVolume = x; Config.Save(); } Web.Level = x; if (!quietly) Log.Write($"video: volume {v:P0} at {there:P0} there, {x:P0} at {here:P0} here"); return x;
    }
    /// Tests look here instead of opening the video.
    public Action<string, double, double?>? Played;
    /// What a browser on the PC is playing and the deck could take over: its title, or null.
    public readonly PcVideo Pc = new(); public string? Offer => video.Shared ? video.Other?.Title : Chrome.Tab(null)?.Title is { Length: > 0 } tab ? tab : Chrome.Now?.Title is { Length: > 0 } t ? t : Pc.Now;
    void Share(string url, double at, double? volume, IPcPlayer pc) { Go(1); if (Played is { } p) p(url, at, volume); else video.Share(url, at, volume, pc); }
    /// The picture of the tab itself, where its page can send it.
    bool ShowTab(string? url) { if (Played is not null || Chrome.Tab(url) is not { } t) return false; Go(1); video.ShowTab(t); return true; }
    /// The video that could not be found before: is it within reach now, because its tab or its page was opened again? Its picture first, then its window.
    public bool Found(string title)
    {
        if (ShowTab(null) || ShowTab(Chrome.Now?.Url)) return true; if (Pc.Now is null || !Windows().Any(w => w.Title.Contains(title, StringComparison.OrdinalIgnoreCase))) return false;
        TakeOver(again: true); return true;
    }
    /// The tab could not send its picture after all: a second player that keeps in step.
    public void Instead(TabVideo t) { if (t.State is { } s) Share(s.Url, s.Position, Loudness(Chrome.Now?.Volume, "chrome"), t); }
    /// What the Chrome button knows about, together with that browser's player.
    async Task Share(ChromeVideo v)
    {
        IPcPlayer? pc = null; try { pc = await Pc.Player(v.Title); } catch (Exception e) { Log.Write("share: " + e.Message); }
        Post(() => { if (ShowTab(v.Url)) { pc?.Dispose(); return; } double? volume = Loudness(v.Volume, "chrome"); if (pc is not null) Share(v.Url, v.Position, volume, pc); else { _ = Media.PauseChrome(); PlayOnDeck(v.Url, v.Position, volume); } });
    }
    /// Every "Watch here" button, the hotkey and the held Video button: show here what the PC is playing. Without anything, open the copied link.
    public void TakeOver() => TakeOver(false);
    void TakeOver(bool again) => Post(() =>
    {
        if (video.Shared) { if (video.Other is { } other) video.ShowTab(other); Go(1); return; } if (ShowTab(null) || ShowTab(Chrome.Now?.Url)) return; if (Chrome.Now is { } n && (Pc.Now is not { } plays || plays.Contains(n.Title, StringComparison.OrdinalIgnoreCase) || n.Title.Contains(plays, StringComparison.OrdinalIgnoreCase)) /* a page whose script lost touch may still tell of the last video */) { _ = Share(n); return; }
        if (Pc.Now is not { } title) { Go(1); video.OpenCopied(); return; }
        var windows = WindowList.Get(); if (!again) Toast("Looking for the video…", 5); _ = Task.Run(async () =>
        {
            Found? f = null; try { f = await Finder(Pc, windows).WaitAsync(TimeSpan.FromSeconds(6)); } catch (Exception e) { Log.Write("take over: " + e.Message); }
            Post(() => { toastAt = -10; if (f?.Url is { } url) Share(url, f.Position, Loudness(f.Volume, f.Program), f.Player); else if (f is { Window: not 0 }) { f.Player.Dispose(); Go(1); video.ShowWindow(f.Window); } else { f?.Player.Dispose(); if (again) return; PlayOnDeck(Search + Uri.EscapeDataString(title), 0); video.Await(title); Toast("Pick it here, or open its tab on your PC", 6); } });
        });
    });
    public SKRect OfferAt => offerAt; public nint TestWindow => Web.CaptureHandle;
    public static Func<List<PcWindow>> Windows = WindowList.Get; public static string Search = "https://www.youtube.com/results?search_query=";
    public static Func<PcVideo, IReadOnlyList<PcWindow>, Task<Found?>> Finder = (pc, windows) => pc.Find(windows);

    /// When each knob was last turned: until it has been left alone for a moment, its ring follows the hand, a light for every second click. At every click the
    /// deck paints the ring from its own count, whatever it was told, so the ring shows that count and never the volume, which moves by smaller steps: two
    /// numbers on one ring make its lights jump to and fro. The volume itself is on the screen. Clicks of one turn come up to 0.45 s apart (measured 2026-12-24).
    readonly double[] turned = [-9, -9, -9, -9, -9, -9]; readonly int[] stands = [-1, -1, -1, -1, -1, -1]; Dial?[]? dials; const double DialTime = 2;
    Dial?[]? Dials() { if (turned.Max() < Now - DialTime) return null; var d = new Dial?[6]; for (int i = 0; i < 6; i++) if (Now - turned[i] < DialTime && ChannelFor(i) is { } ch) d[i] = new((stands[i] >= 0 ? stands[i] : KnobScale.Step(Given(i, ch))) / 20f, ch.Muted, i < 2 ? Themes.Current.Led : ch.Colour); return d; }
    readonly KnobFeel[] feel = [new(), new(), new(), new(), new(), new()]; readonly string[] feels = new string[6];
    void Feel(KnobTurned k, Channel ch)
    {
        if (feels[k.Knob] != ch.Key) { feels[k.Knob] = ch.Key; feel[k.Knob] = new(); } var f = feel[k.Knob]; float v = f.Turn(ch.Volume, k, Now * 1000);
        Audio.Set(ch.Key, v, k.Delta > 0);
    }
    /// The volume a knob has just been given, before Windows tells it back.
    float Given(int knob, Channel ch) => feels[knob] == ch.Key && Now - turned[knob] < 1 && stands[knob] >= 0 | feel[knob].Volume is 0 or 1 ? feel[knob].Volume : ch.Volume;
    /// Buttons, rings and strip, as chosen on the Lights page.
    public void Lights()
    {
        if (!Deck.Connected) return; shownAt = Now; var w = windows.Now; int at = all.Contains(page) ? Math.Min(2, Array.IndexOf(all, page)) : -1; SKColor[]? own = null;
        show.Update(new(at, micMuted == true, flashUntil > 0, Now, Audio.State.Master is { Muted: false } ? Audio.Level : 0, (w.On, w.Colour, w.Effect, w.Speed), own, dials = Dials(), rest.Lights), Config.Current, Themes.Current.Led); Deck.Relight();
        Audio.Listening = show.Listens;
    }

    /// Knob 1 = mic, 2 = master, 3-6 = the four apps the mixer shows. Same on every page. Null when nothing plays there.
    public Channel? ChannelFor(int knob)
    {
        var s = Audio.State; if (knob == 0) return s.Mic; if (knob == 1) return s.Master;
        int i = mixer.At(knob - 2); return i < s.Apps.Count && s.Apps[i].Here ? s.Apps[i] : null;
    }
    /// Each knob stands where the volume it controls is, also after that was changed elsewhere.
    void Place() { Deck.Align = rest.Now != Shade.Bright && Now - lastUse > 20; var at = new int[6]; for (int i = 0; i < 6; i++) at[i] = ChannelFor(i) is { } c ? KnobScale.Stand(Given(i, c)) : -1; if (!at.AsSpan().SequenceEqual(Deck.Knobs)) Deck.Knobs = at; }
    /// The pinned app a knob waits for.
    string? Waiting(DeckEvent e) { int k = (e is KnobTurned t ? t.Knob : ((KnobPushed)e).Knob) - 2; if (k < 0) return null; int i = mixer.At(k); return i < Audio.State.Apps.Count && Audio.State.Apps[i] is { Here: false, Key: not "" } a ? a.Name : null; }
    public void PinApp(string key, int slot) { Config.Current.KnobApps = KnobPlan.Move(Config.Current.KnobApps, key, slot); Config.Save(); Audio.Rescan(); dirty = true; }
    public int PageCount => all.Length;
    void VolumeToast(string key) { if (page == mixer) return; toastKey = key; toastAt = Now; toastFor = 1.5; dirty = true; }

    void Paint(SKCanvas c)
    {
        c.Clear(page.FullScreen ? SKColors.Black : Draw.Bg);
        page.Paint(c);
        if (!page.FullScreen)
        {
            for (int i = 0; i < pages.Length; i++)
            {
                bool on = page == pages[i]; float mid = TabMids[i];
                c.Glyph(Tabs.Glyph(pages[i].Name), mid, 19, 22, on ? Draw.Accent : Draw.Dim); c.Label(pages[i].Name, mid, 45, 13.5f, on ? Draw.Text : Draw.Dim, true, SKTextAlign.Center);
                if (on) c.Box(new SKRect(mid - 20, 50, mid + 20, 53), Draw.Accent, 1.5f);
                if (pages[i] == inbox && !on && Notices.Fresh.Count is > 0 and var fresh) { c.Box(SKRect.Create(mid + 5, 2, fresh > 9 ? 24 : 18, 18), Draw.Down, 9); c.Label(fresh > 9 ? "9+" : fresh.ToString(), mid + (fresh > 9 ? 17 : 14), 16, 13, Draw.Bg, true, SKTextAlign.Center); }
            }
            string time = DateTime.Now.ToString("t"); c.Label(time, 788, 36, 19, Draw.Text, true, SKTextAlign.Right); float left = 788 - Draw.Measure(time, 19, true) - 12;
            offerAt = SKRect.Empty; if (Offer is not null)
            {   // on every page: one tap brings the PC's video here
                float room = left - tabEnds[^1] - 4, wide = room >= 138 ? 134 : 46; offerAt = new(left - wide, 8, left, 48); c.Box(offerAt, Draw.Accent, 20); c.Glyph(Icons.Play, offerAt.Left + 23, 28, 18, Draw.OnAccent); if (wide > 46) c.Label("Watch here", offerAt.Left + 38, 34, 16, Draw.OnAccent, true); left -= wide + 12;
            }
            string date = Local.Day(DateTime.Now); if (left - Draw.Measure(date, 17, false) < tabEnds[^1] + 4) date = ""; c.Label(date, left, 36, 17, Draw.Dim, false, SKTextAlign.Right); left -= Draw.Measure(date, 17, false) + 12;
            if (Data.Temperature is { } t && Local.Degrees(t) is var deg && left - Draw.Measure(deg, 17, false) > tabEnds[^1] + 4) c.Label(deg, left, 36, 17, Draw.Dim, false, SKTextAlign.Right);
        }
        // The spot under the finger lights up at once, also where the action itself waits for the finger to lift.
        if (pressedAt > 0 && (pressing || Now - pressedAt < .12)) c.DrawCircle(pressX, pressY, 38, Draw.Fill(SKColors.White.WithAlpha(0x24)));
        if (cardAt > 0) PaintCard(c); if (toastAt > 0) { c.Save(); if (page.FullScreen) c.Translate(0, -90); PaintToast(c); c.Restore(); } // clear of a page's own buttons
    }
    void PaintToast(SKCanvas c)
    {
        var s = Audio.State; var r = new SKRect(200, 380, 600, 456);
        if (toastKey is null) { c.Box(new SKRect(198, 378, 602, 458), Draw.Accent, 18); c.Box(r, new SKColor(0x1D, 0x20, 0x25), 16); c.Label(toastText, 400, 426, 20, Draw.Text, true, SKTextAlign.Center, 370); return; }
        var ch = toastKey == "mic" ? s.Mic : toastKey == "master" ? s.Master : s.Apps.FirstOrDefault(a => a.Key == toastKey);
        if (ch is null) return;
        c.Box(r, new SKColor(0x1D, 0x20, 0x25, 0xF0), 16);
        c.Label(ch.Name, 224, 412, 20, Draw.Text, true, max: 250); c.Label(ch.Muted ? "Muted" : $"{ch.Volume * 100:0}%", 576, 412, 20, Draw.Text, true, SKTextAlign.Right);
        c.Box(new SKRect(224, 428, 576, 438), Draw.Line, 5); if (ch.Volume > .01f) c.Box(new SKRect(224, 428, 224 + 352 * ch.Volume, 438), ch.Muted ? Draw.Dim : ch.Colour, 5);
    }
}

public sealed record Track(string Title, string Artist, bool Playing, SKImage? Art);

/// Whatever Windows says is playing (the same source as the lock screen player).
static class Media
{
    [DllImport("user32")] static extern void keybd_event(byte vk, byte scan, uint flags, nint extra);
    static void Key(byte k) { keybd_event(k, 0, 1, 0); keybd_event(k, 0, 3, 0); }
    public static void PlayPause() => Key(0xB3); public static void Next() => Key(0xB0); public static void Previous() => Key(0xB1);
    static Task<Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager>? manager; static (string Title, SKImage? Art) art;
    static Task<Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager> Manager => manager ??= Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager.RequestAsync().AsTask();
    /// Tests show this instead of what really plays.
    public static Track? Stand;
    public static async Task<Track?> Current()
    {
        if (Stand is { } made) return made;         if ((await Manager).GetCurrentSession() is not { } s) return null;
        var p = await s.TryGetMediaPropertiesAsync(); if (string.IsNullOrEmpty(p.Title)) return null;
        if (art.Title != p.Title)
        {
            SKImage? img = null;
            if (p.Thumbnail is { } th) try { using var r = await th.OpenReadAsync(); using var ms = new MemoryStream(); await r.AsStreamForRead().CopyToAsync(ms); img = SKImage.FromEncodedData(ms.ToArray()); } catch { }
            art = (p.Title, img);
        }
        return new Track(p.Title, p.Artist ?? "", s.GetPlaybackInfo().PlaybackStatus == Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing, art.Art);
    }
    public static async Task PauseChrome()
    {
        try { foreach (var s in (await Manager).GetSessions()) if (s.SourceAppUserModelId.Contains("chrome", StringComparison.OrdinalIgnoreCase)) await s.TryPauseAsync(); }
        catch (Exception e) { Log.Write("pause Chrome: " + e.Message); }
    }
}
