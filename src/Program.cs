using System.Diagnostics;
using Sixdeck.Audio; using Sixdeck.Data; using Sixdeck.Deck; using Sixdeck.Ui; using Sixdeck.Video;
using Microsoft.Win32;
namespace Sixdeck;

static class Program
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "Sixdeck";

    [STAThread]
    static void Main(string[] args)
    {
        Config.Init();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("CRASH " + e.ExceptionObject);
        if (args.Contains("--sensortest")) { using var t = new Sensors(); t.Start(); for (int i = 0; i < 4; i++) { Thread.Sleep(1100); if (t.Now is { } s) Log.Write($"gpu {s.GpuName} load {s.GpuLoad:0} mhz {s.GpuMhz:0} temp {s.GpuTemp:0} watts {s.GpuWatts:0} share {s.GpuShare:0.0} memory {s.VramUsed:0.00}/{s.VramTotal:0.00}"); } return; }
        if (args.Contains("--sign-in-clock")) { Standby.SignInClock(); return; }
        bool sim = args.Contains("--sim"), shots = args.Contains("--shots");
        using var one = new Mutex(true, sim || shots ? "Sixdeck.test" : "Sixdeck.single", out bool first);
        if (!first && !sim && !shots) return;

        if (args.Contains("--usbtest")) { UsbTest(); return; } if (args.Contains("--soundtest")) { SoundTest(); return; }
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => Log.Write("ui thread: " + e.Exception);
        var ctx = new WindowsFormsSynchronizationContext(); SynchronizationContext.SetSynchronizationContext(ctx);
        IDeck deck = shots ? new ShotDeck() : sim ? new SimDeck() : new UsbDeck();
        using var audio = new AudioService(); using var data = new HubData(); using var web = new WebPlayer(ctx); using var sites = new WebPlayer(ctx, "AX310 websites", .8); using var ghome = new WebPlayer(ctx, "AX310 Google Home"); var google = new GoogleHome(ghome); using var chrome = new ChromeLink(); using var home = new HomeAssistant();
        var engine = new Engine(deck, audio, data, web, chrome, home, sites, google); void Rest(string why) { if (Config.Current.WhenOff != "dark") deck.Rest(Standby.Picture(why)); }
        using var hotkey = new Hotkey(engine.SendToDeck, signOut => Rest(signOut ? "Signed out" : "PC is off"));
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Suspend) Rest("PC is asleep"); else if (e.Mode == PowerModes.Resume) deck.Unrest(); };
        using var tray = new NotifyIcon { Text = "Sixdeck", Icon = MakeIcon(), Visible = !shots, ContextMenuStrip = Menu(deck, web, sites, ghome, home) };
        Log.Write("started" + (sim ? " (simulator)" : ""));
        if (Environment.GetEnvironmentVariable("AX310_TEST") == "pace") _ = PaceTest(engine, web, args[^1]);
        else if (shots) _ = Shots((ShotDeck)deck, web, sites, google, home, args[^1]);
        Application.Run();
        tray.Visible = false; engine.Dispose(); Rest("Sixdeck is closed"); deck.Dispose();
        Log.Write("stopped");
    }

    /// A smoothly moving local page on the real deck: how even is the rhythm?
    static async Task PaceTest(Engine e, WebPlayer w, string page)
    {
        await Task.Delay(1500); w.Mute(); e.PlayOnDeck(page, 0); await Task.Delay(3000); e.Pace.Take(); for (int i = 0; i < 2; i++) { await Task.Delay(5000); Log.Write("pace: " + e.Pace.Take()); } Application.Exit();
    }

    /// Moves the line-out level one step and back, and checks the deck's own answer each time.
    static void SoundTest()
    {
        using var d = new UsbDeck { KeepPicture = true }; DeckSound? Read() { using var got = new ManualResetEventSlim(); void On(DeckEvent e) { if (e is DeckSoundRead) got.Set(); } d.Event += On; d.ReadSound(); bool ok = got.Wait(3000); d.Event -= On; return ok ? d.Sound : null; }
        for (int i = 0; i < 80 && !d.Connected; i++) Thread.Sleep(100); var was = Read(); if (was is null) { Log.Write("soundtest: no answer, " + d.Status); return; }
        int other = was.LineOut > 0 ? was.LineOut - 1 : 1; d.SetSound(DeckLevel.LineOut, other); Thread.Sleep(400); var now = Read(); d.SetSound(DeckLevel.LineOut, was.LineOut); Thread.Sleep(400); var back = Read();
        Log.Write($"soundtest: {(now?.LineOut == other && back == was ? "PASS" : "FAIL")} was {was}, changed to {now}, back to {back}");
    }

    /// Sends 150 video-sized frames as fast as the deck takes them and logs the rate.
    static void UsbTest()
    {
        using var d = new UsbDeck(); for (int i = 0; i < 80 && !d.Connected; i++) Thread.Sleep(100);
        if (!d.Connected) { Log.Write("usbtest: " + d.Status); return; }
        foreach (int quality in new[] { 60, 90 })
        {
            var frames = Enumerable.Range(0, 10).Select(n =>
            {
                using var b = new SkiaSharp.SKBitmap(800, 480); using var c = new SkiaSharp.SKCanvas(b); var r = new Random(n);
                for (int i = 0; i < 900; i++) { using var p = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor((byte)r.Next(256), (byte)r.Next(256), (byte)r.Next(256)) }; c.DrawCircle(r.Next(800), r.Next(480), r.Next(5, 40), p); }
                return b.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, quality).ToArray();
            }).ToList();
            int before = d.Reports; var t = Stopwatch.StartNew(); for (int i = 0; i < 100; i++) d.SendFrame(frames[i % 10]);
            Log.Write($"usbtest: {100 / t.Elapsed.TotalSeconds:0.0} fps at {frames.Average(f => f.Length) / 1024:0} KB per frame, {(d.Reports - before) / t.Elapsed.TotalSeconds:0.0} input reports/s");
        }
        int idle = d.Reports; Thread.Sleep(2000); Log.Write($"usbtest: {(d.Reports - idle) / 2.0:0.0} input reports/s while idle");
    }

    static ContextMenuStrip Menu(IDeck deck, WebPlayer web, WebPlayer sites, WebPlayer ghome, HomeAssistant home)
    {
        var m = new ContextMenuStrip(); var status = new ToolStripMenuItem { Enabled = false };
        var take = new ToolStripMenuItem("Take over from Creator Central", null, (_, _) => TakeOver());
        var auto = new ToolStripMenuItem("Start with Windows", null, (_, _) => SetAutostart(!Autostart));
        static EventHandler Edit(string f) => (_, _) => Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Path.Combine(Config.Dir, f) } });
        m.Items.AddRange([status, take, new ToolStripSeparator(),
            new ToolStripMenuItem("Show/hide web player on desktop (sign in, type)", null, (_, _) => web.ToggleOnDesktop()), new ToolStripSeparator(),
            new ToolStripMenuItem("Connect Home Assistant...", null, (_, _) => new ConnectForm(home).Show()),
            new ToolStripMenuItem("Install the Chrome button", null, (_, _) => { Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, Directory.Exists(Path.Combine(AppContext.BaseDirectory, "chrome-extension")) ? "." : "..", "chrome-extension", "manifest.json"))}\""); MessageBox.Show("1. In Chrome, open chrome://extensions\n2. Turn on Developer mode (top right)\n3. Click Load unpacked and pick the chrome-extension folder that just opened\n\nA deck button then appears in the YouTube player.", "Play on AX310"); }),
            new ToolStripMenuItem("Edit settings", null, Edit("config.json")), auto, new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => Application.Exit())]);
        var sign = new ToolStripMenuItem("Sign in to websites"); m.Items.Insert(4, sign);
        m.Opening += (_, _) => { sign.DropDownItems.Clear(); sign.DropDownItems.Add("Google Home", null, (_, _) => ghome.ShowOnDesktop("https://home.google.com/login")); foreach (var s in Config.Current.SecuritySites) sign.DropDownItems.Add(s.Name, null, (_, _) => sites.ShowOnDesktop(s.Url)); status.Text = "Deck: " + deck.Status; take.Visible = UsbDeck.VendorAppRunning; auto.Checked = Autostart; };
        return m;
    }

    /// Creator Central runs as administrator, so closing it needs a Windows prompt.
    static void TakeOver()
    {
        try { Process.Start(new ProcessStartInfo("taskkill.exe", "/F /T /IM \"AVerMedia Creator Central.exe\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    static bool Autostart { get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunName) is not null; } }
    static void SetAutostart(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\""); else k.DeleteValue(RunName, false);
    }

    static Icon MakeIcon()
    {
        using var b = new Bitmap(32, 32); using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using var bg = new SolidBrush(Color.FromArgb(29, 32, 37)); g.FillRectangle(bg, 0, 0, 32, 32);
            using var a = new SolidBrush(Color.FromArgb(255, 180, 84)); g.FillRectangle(a, 5, 14, 5, 13); g.FillRectangle(a, 13, 6, 5, 21); g.FillRectangle(a, 21, 18, 5, 9);
        }
        return Icon.FromHandle(b.GetHicon());
    }

    /// Walks the pages headlessly and saves what the deck would show.
    static async Task Shots(ShotDeck d, WebPlayer web, WebPlayer sites, GoogleHome google, HomeAssistant home, string dir)
    {
        Directory.CreateDirectory(dir);
        void Save(string n) { if (d.Last is { } j) File.WriteAllBytes(Path.Combine(dir, n + ".jpg"), j); }
        async Task Tap(int x, int y) { d.Raise(new TouchEvent(TouchPhase.Down, x, y)); await Task.Delay(80); d.Raise(new TouchEvent(TouchPhase.Up, x, y)); }
        try
        {
            async Task Hold(int x, int y) { d.Raise(new TouchEvent(TouchPhase.Down, x, y)); await Task.Delay(60); }
            async Task Swipe(int x0, int y0, int x1, int y1) { for (int i = 0; i <= 8; i++) { d.Raise(new TouchEvent(i == 0 ? TouchPhase.Down : TouchPhase.Move, x0 + (x1 - x0) * i / 8, y0 + (y1 - y0) * i / 8)); await Task.Delay(25); } }
            void Lift(int x, int y) => d.Raise(new TouchEvent(TouchPhase.Up, x, y));
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "video")
            {
                web.Mute(); web.Open("https://www.youtube.com/"); await Task.Delay(1500); d.Raise(new ButtonPressed(1)); await Task.Delay(40); d.Raise(new ButtonReleased(1)); await Task.Delay(300);
                await Tap(400, 100); await Task.Delay(300); foreach (var (x, y) in new[] { (360, 265), (440, 385), (200, 265) }) await Tap(x, y); await Task.Delay(300); Save("v1-search");
                await Tap(720, 445); await Task.Delay(5000); Save("v2-results");
                web.Open(WebPlayer.Normalise("https://youtu.be/aqz-KE-bpKQ", 100)); await Task.Delay(6000); int a = d.Frames; await Task.Delay(3000); int b = d.Frames; Save("v3-player");
                await Tap(400, 200); await Task.Delay(400); Save("v4-controls"); await Tap(580, 210); await Tap(400, 210); await Task.Delay(700); Save("v5-skipped-paused");
                await Tap(66, 430); await Task.Delay(1200); await Tap(340, 28); await Task.Delay(1000); Save("v6-browse-keyboard"); await Hold(765, 30); await Task.Delay(400); Save("v7-after-close");
                File.WriteAllText(Path.Combine(dir, "video.txt"), $"video fps to deck: {(b - a) / 3.0}\nerror: {web.Error}\nstate: {web.State}"); return;
            }
            async Task Next() { d.Raise(new ButtonPressed(2)); await Task.Delay(40); d.Raise(new ButtonReleased(2)); await Task.Delay(40); }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "smoke")
            {   // Run on the published files before they are installed: every page, and a real captured web page.
                async Task Press(int b) { d.Raise(new ButtonPressed(b)); await Task.Delay(40); d.Raise(new ButtonReleased(b)); await Task.Delay(300); }
                File.WriteAllBytes(Path.Combine(dir, "off.jpg"), Standby.Picture("PC is off")); using (var h = new HubData(signedIn: false) { Wanted = true }) { for (int i = 0; i < 40 && h.Watch.Count == 0; i++) await Task.Delay(100); File.WriteAllBytes(Path.Combine(dir, "signin.jpg"), Standby.SignIn(h)); }
                string times = ""; int at = 0;
                foreach (int b in new[] { 2, 2, 2, 2, 1, 0, 2, 2, 2, 2, 1, 0 })
                {   // press to picture, for every tab, cold and then warm
                    int f = d.Frames; var t = Stopwatch.StartNew(); d.Raise(new ButtonPressed(b)); at = b == 2 ? at < 2 ? 2 : at + 1 : b; while (t.ElapsedMilliseconds < 2000) { if (d.Frames != f) { f = d.Frames; using var i = SkiaSharp.SKBitmap.Decode(d.Last); var q = i.GetPixel(Engine.TabMids[at], 50); if (q.Red > 150) break; } await Task.Delay(1); } times += t.ElapsedMilliseconds + " "; d.Raise(new ButtonReleased(b)); await Task.Delay(120);
                }
                File.WriteAllText(Path.Combine(dir, "times.txt"), times);
                web.Mute(); Config.Current.VideoHomePage = "data:text/html,<body style='background:rgb(0,128,128)'>";
                foreach (int b in new[] { 2, 2, 2, 2, 1 }) await Press(b); await Task.Delay(800); Save("picker"); await Tap(130, 105); await Task.Delay(4500); Save("video");
                using var img = SkiaSharp.SKBitmap.Decode(d.Last); var px = img.GetPixel(300, 300); bool teal = px.Red < 40 && Math.Abs(px.Green - 128) < 30 && Math.Abs(px.Blue - 128) < 30;
                File.WriteAllText(Path.Combine(dir, "smoke.txt"), Engine.Faults == 0 && teal ? "PASS" : $"FAIL faults={Engine.Faults} pixel={px}"); return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "google")
            {   // The real, signed-in Google Home, with every press reported instead of made.
                async Task Press(int b) { d.Raise(new ButtonPressed(b)); await Task.Delay(40); d.Raise(new ButtonReleased(b)); await Task.Delay(200); }
                await Press(2); await Press(2); for (int i = 0; i < 80 && google.Entities.Count < 3; i++) await Task.Delay(250); await Task.Delay(1500); Save("1-home");
                foreach (var x in google.Entities) Log.Write($"  {x.Id} = {x.State} | {x.DeviceClass} level {x.Level:0.##} target {x.Target} now {x.Current} {x.Unit}");
                google.Describe(); await Task.Delay(300); foreach (var kind in new[] { "light", "switch", "media_player", "lock", "cover" }) if (google.Entities.FirstOrDefault(x => x.Domain == kind) is { } one) { google.Send(one, !one.On); if (one.Level is not null) google.SetLevel(one, .5); await Task.Delay(150); }
                if (google.Entities.FirstOrDefault(x => x is { Domain: "climate", Target: not null }) is { } heat) google.SetTarget(heat, heat.Target!.Value + 1);
                await Press(2); foreach (var cam in google.Entities.Where(x => x.Domain == "live" || x.DeviceClass == "stream").ToList())
                {
                    var began = System.Diagnostics.Stopwatch.StartNew(); if (cam.Id != google.Entities.First(x => x.Domain == "live" || x.DeviceClass == "stream").Id) { await Hold(400, 200); await Swipe(400, 200, 200, 200); Lift(200, 200); }
                    await Task.Delay(400); for (int i = 0; i < 60 && !google.CameraLive; i++) await Task.Delay(250); long ms = began.ElapsedMilliseconds; await Task.Delay(1500); int a = d.Frames; await Task.Delay(2000); Log.Write($"camera {google.Entities.ToList().FindIndex(x => x.Id == cam.Id)}: live={google.CameraLive} after {ms} ms, {(d.Frames - a) / 2.0}/s, sound={google.Call.Sound} talk={google.Call.Talk}"); Save("2-camera-" + google.Entities.ToList().FindIndex(x => x.Id == cam.Id));
                }
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "pin")
            {   // A made-up home behind Google's message format (AX310_HOME). Nothing may claim to be open before it is.
                async Task Press(int b) { d.Raise(new ButtonPressed(b)); await Task.Delay(40); d.Raise(new ButtonReleased(b)); await Task.Delay(200); }
                async Task Pin(string digits) { foreach (char k in digits + "k") { int i = k == 'k' ? 11 : k == '0' ? 10 : k - '1'; await Tap(458 + i % 3 * 132, 66 + i / 3 * 116); await Task.Delay(30); } }
                string State(string id) => google.Entities.FirstOrDefault(x => x.Id == id)?.State ?? "missing"; void Check(string what, bool ok) => Log.Write($"PINTEST {(ok ? "PASS" : "FAIL")} {what}");
                async Task<bool> Until(Func<bool> f, int ms) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; await Task.Delay(50); } return f(); }
                Task Row(int i) => Tap(650, 100 + i * 86); const string front = "lock.Hall/Front Door", side = "lock.Hall/Side Door", back = "lock.Garden/Back Door", garage = "cover.Garage/Garage Door";
                await Press(2); await Press(2); await Until(() => google.Entities.Count > 10, 9000); await Task.Delay(300); Save("1-home"); foreach (var x in google.Entities) Log.Write($"  {x.Id} = {x.Words} | {x.DeviceClass} {x.Level:0.##} {x.Target} {x.Unit}");
                Check("offline things are left out", State("switch.Kitchen/Old plug") == "missing"); Check("group from its lamps", google.Entities.Any(x => x.Id == "light.Kitchen/Kitchen lights" && x.On && x.Level is > .55 and < .65)); Check("volume uses the TV's own scale", google.Entities.Any(x => x.Name == "TV" && x.Level is > .23 and < .25));
                await Press(2); await Task.Delay(400); Save("2-security");
                if (Environment.GetEnvironmentVariable("AX310_PART") == "stuck")
                {
                    await Row(0); await Task.Delay(150); await Row(0); await Task.Delay(3000); Save("b-stuck"); Check("a lock that never moves is not called open", State(back) == "unlocking"); await Until(() => State(back) == "locked", 66000); await Task.Delay(300); Save("c-stuck-end"); Check("and goes back to locked", State(back) == "locked"); return;
                }
                if (Environment.GetEnvironmentVariable("AX310_PART") == "talk")
                {   // a made-up doorbell in the page, with a real call to it and a made-up microphone
                    await Until(() => google.CameraLive, 9000); await Task.Delay(700); Save("d-cam"); await Tap(280, 200); await Until(() => google.Call.Talk, 5000); await Task.Delay(500); Save("e-big"); Check("sound and talk are offered", google.Call is { Sound: true, Talk: true });
                    await Tap(152, 436); await Until(() => google.Call.Hearing, 2000); await Task.Delay(200); Save("f-hearing"); Check("listening", google.Call.Hearing);
                    await Hold(400, 436); await Until(() => google.Call.Talking, 3000); await Task.Delay(1500); Save("g-talking"); Check("talking while held", google.Call.Talking); Lift(400, 436); await Until(() => !google.Call.Talking, 2000); Check("quiet when let go", !google.Call.Talking); await Task.Delay(400);
                    await Tap(650, 436); await Task.Delay(300); Save("h-replies"); await Tap(400, 220); await Until(() => google.Call.Talking, 4000); Check("a reply is spoken", google.Call.Talking); await Task.Delay(300); Save("i-saying"); await Until(() => !google.Call.Talking, 9000); Check("and ends by itself", !google.Call.Talking);
                    await Tap(766, 30); await Task.Delay(300); Save("j-closed"); Check("closing stops the sound", !google.Call.Hearing);
                    await Press(0); await Press(2); await Press(2); await Task.Delay(400); await Hold(500, 190); await Task.Delay(800); Lift(500, 190); await Task.Delay(300); Save("k-options"); await Tap(700, 160); await Task.Delay(500); await Tap(120, 260); await Task.Delay(400); await Tap(270, 360); await Task.Delay(600); Save("l-options-set"); await Tap(764, 30); await Hold(400, 330); await Task.Delay(800); Lift(400, 330); await Task.Delay(200); await Tap(400, 160); await Until(() => google.Entities.Any(x => x is { Domain: "climate", State: "cool" }), 3000); await Task.Delay(2500); Save("m-heating"); Check("thermostat mode", google.Entities.Any(x => x is { Domain: "climate", State: "cool" })); return;
                }
                await Row(1); await Task.Delay(200); Save("3-confirm"); await Row(1); await Task.Delay(700); Save("4-pad");
                bool lied = false; google.Changed += () => { if (State(front) == "unlocked") lied = true; };
                await Pin("1111"); await Task.Delay(60); Save("5-checking"); await Task.Delay(500); Save("6-wrong"); await Task.Delay(1800); Check("a made-up PIN does not unlock", !lied && State(front) == "locked");
                await Pin("2468"); await Task.Delay(600); Save("7-waiting"); Check("accepted, but not called unlocked yet", !lied && State(front) == "unlocking"); await Until(() => State(front) == "unlocked", 6000); await Task.Delay(300); Save("8-open"); Check("right PIN unlocks", State(front) == "unlocked"); await Task.Delay(1500); Save("8b-announced"); await Task.Delay(500);
                await Row(1); await Task.Delay(100); await Row(1); await Task.Delay(700); await Pin("2468"); await Until(() => State(front) == "locked", 6000); Check("locks again", State(front) == "locked"); await Task.Delay(2300);
                await Row(1); await Task.Delay(300); foreach (var _ in new int[4]) { await Pin("99"); await Task.Delay(450); } Save("9-too-many"); Check("four wrong PINs stay locked", State(front) == "locked"); await Tap(190, 426); await Task.Delay(200);
                await Row(2); await Task.Delay(150); await Row(2); await Until(() => State(side) == "unlocked", 6000); Check("yes-only lock", State(side) == "unlocked"); await Row(3); await Task.Delay(150); await Row(3); await Task.Delay(500); Save("a-garage"); Check("garage says opening", State(garage) == "opening");
                await Press(0); await Until(() => State(garage) == "open", 9000); await Task.Delay(300); Save("a-garage-told"); Check("garage is followed after leaving the page", State(garage) == "open");
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "ha")
            {   // A stand-in for Home Assistant (AX310_HA).
                async Task Press(int b) { d.Raise(new ButtonPressed(b)); await Task.Delay(40); d.Raise(new ButtonReleased(b)); await Task.Delay(200); }
                async Task Pin(string digits) { foreach (char k in digits + "k") { int i = k == 'k' ? 11 : k == '0' ? 10 : k - '1'; await Tap(458 + i % 3 * 132, 66 + i / 3 * 116); await Task.Delay(30); } }
                string State(string id) => home.Entities.FirstOrDefault(x => x.Id == id)?.State ?? "missing"; void Check(string what, bool ok) => Log.Write($"HATEST {(ok ? "PASS" : "FAIL")} {what}"); Task Row(int i) => Tap(650, 100 + i * 86);
                async Task Until(Func<bool> f, int ms) { for (int i = 0; i < ms / 50 && !f(); i++) await Task.Delay(50); }
                await Press(2); await Press(2); await Until(() => home.Connected, 6000); await Task.Delay(500); Save("1-home"); await Press(2); await Task.Delay(1800); Save("2-security"); // leak first, then the locks by name, then the alarm
                Check("unrelated sensors are left out", State("binary_sensor.update") == "missing"); using (var i = SkiaSharp.SKBitmap.Decode(d.Last)) { var q = i.GetPixel(280, 200); Check($"camera picture {q}", Math.Abs(q.Red - Draw.Panel.Red) + Math.Abs(q.Green - Draw.Panel.Green) + Math.Abs(q.Blue - Draw.Panel.Blue) > 24); }
                await Row(1); await Task.Delay(300); Save("3-pad"); await Pin("1111"); await Task.Delay(600); Save("4-wrong"); Check("wrong code stays locked", State("lock.back") == "locked"); await Pin("2468"); await Until(() => State("lock.back") == "unlocked", 3000); await Task.Delay(300); Save("5-open"); Check("right code unlocks", State("lock.back") == "unlocked"); await Task.Delay(2000);
                await Row(2); await Task.Delay(150); await Row(2); await Until(() => State("lock.front") == "unlocked", 3000); Check("lock without a code", State("lock.front") == "unlocked"); return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "link") { web.Mute(); for (int i = 0; i < 25; i++) { await Task.Delay(1000); if (web.State is not null) break; } await Task.Delay(6000); Save("link"); File.WriteAllText(Path.Combine(dir, "link.txt"), $"{web.State}"); return; }
            await Task.Delay(1200); Save("1-mixer"); await Swipe(700, 250, 480, 250); Save("2-mid-swipe"); Lift(480, 250); await Task.Delay(700); Save("3-after-swipe");
            await Tap(200, 90); await Task.Delay(300); Save("4-outputs"); await Tap(675, 82); await Swipe(355, 200, 355, 250); Lift(355, 250); await Task.Delay(200); Save("4b-deck"); await Tap(770, 82);
            await Next(); await Task.Delay(3500); Save("5-hub"); await Tap(400, 125); await Task.Delay(1500); await Tap(560, 440); await Task.Delay(1500); Save("6-year");
            await Next(); await Next(); await Task.Delay(1500); Save("7-home"); await Tap(120, 160); await Task.Delay(700); Save("8-home-tapped"); await Tap(400, 360); await Task.Delay(300); Save("9-home-confirm");
            await Tap(400, 360); await Tap(480, 292); await Swipe(400, 160, 460, 160); Lift(460, 160); await Task.Delay(300); // unlock, warmer, brighter: checked in the stand-in's call log
            var w = Stopwatch.StartNew(); await Next(); bool there = false; while (!there && w.ElapsedMilliseconds < 3000) { await Task.Delay(5); using var i = SkiaSharp.SKBitmap.Decode(d.Last); there = i.GetPixel(Engine.TabMids[4], 50).Red > 150; }
            File.WriteAllText(Path.Combine(dir, "security.txt"), $"Home to Security: {w.ElapsedMilliseconds} ms, shown={there}"); Save("9z-security"); await Tap(200, 140); await Task.Delay(8000); Save("9z2-google"); await Tap(765, 30); await Tap(735, 440); await Task.Delay(5000); Save("9z3-site"); await Tap(706, 30); await Task.Delay(300); Save("9z4-bar"); await Tap(765, 30); await Next(); await Task.Delay(2600); Save("b-pc"); await Tap(700, 30); await Task.Delay(1500); Save("c-clock"); await Tap(70, 430); await Task.Delay(300); await Tap(520, 430); await Task.Delay(300); Save("d-lights");
        }
        finally { Application.Exit(); }
    }
}

/// Also the window Windows tells about shutting down. Ctrl+Alt+D: put what Chrome is playing, or the copied link, on the deck.
sealed class Hotkey : NativeWindow, IDisposable
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool UnregisterHotKey(nint h, int id);
    readonly Action act; readonly Action<bool> ending;
    public Hotkey(Action act, Action<bool> ending) { this.act = act; this.ending = ending; CreateHandle(new CreateParams()); if (!RegisterHotKey(Handle, 1, 0x4003, 0x44)) Log.Write("Ctrl+Alt+D is taken by another program"); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312) act(); if (m.Msg == 0x16 && m.WParam != 0) ending((m.LParam & 0x80000000) != 0); base.WndProc(ref m); }
    public void Dispose() { UnregisterHotKey(Handle, 1); DestroyHandle(); }
}
