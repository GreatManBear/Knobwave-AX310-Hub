using System.Diagnostics;
using Knobwave.Audio; using Knobwave.Data; using Knobwave.Deck; using Knobwave.Ui; using Knobwave.Video;
using Microsoft.Win32;
using SkiaSharp;
namespace Knobwave;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        Config.Init();
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("CRASH " + e.ExceptionObject);
        if (args.Contains("--sensortest")) { using var t = new Sensors(); t.Start(); for (int i = 0; i < 4; i++) { Thread.Sleep(1100); if (t.Now is { } s) Log.Write($"gpu {s.GpuName} load {s.GpuLoad:0} mhz {s.GpuMhz:0} temp {s.GpuTemp:0} watts {s.GpuWatts:0} share {s.GpuShare:0.0} memory {s.VramUsed:0.00}/{s.VramTotal:0.00}"); } return; }
        if (args.Contains("--what")) { var pc = new PcVideo(); Task.Run(async () => { await pc.Start(); await Task.Delay(4000); Log.Write($"on the PC: {(pc.Now is null ? "nothing" : "a video")}"); if (await pc.Find(WindowList.Get()) is { } f) { Log.Write($"  window {f.Window != 0}, at {f.Position:0.0} s, YouTube {f.Url is not null}"); if (args.Contains("--addresses")) foreach (var a in AddressBar.Read(f.Window)) Log.Write("  box: " + a); } }).Wait(); return; }
        if (args.Contains("--wave"))
        {   // developer aid: what the deck says its wave and lights are doing, only reading, also beside the running app
            var dev = HidSharp.DeviceList.Local.GetHidDevices(Protocol.Vendor, Protocol.Product).First(); if (!dev.TryOpen(out HidSharp.HidStream h)) { Log.Write("wave: cannot open"); return; }
            using (h) for (int i = 0; i < 60; i++) { byte a = (byte)(i % 3 == 2 ? 0xC0 : 0xE0); var r = new byte[65]; h.SetFeature(Protocol.Get(a, 10)); Thread.Sleep(4); h.GetFeature(r); Log.Write($"wave: asked {a:X2}: {Convert.ToHexString(r, 1, 16)}"); Thread.Sleep(40); } return;
        }
        if (args.Contains("--sound"))
        {   // developer aid: which output every program plays on, and how loud; only reading
            using var all = new NAudio.CoreAudioApi.MMDeviceEnumerator(); using (var mic = all.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Capture, NAudio.CoreAudioApi.Role.Multimedia)) Log.Write($"sound: microphone muted: {mic.AudioEndpointVolume.Mute}"); string main = all.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Multimedia).ID;
            foreach (var dev in all.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active))
            {
                Log.Write($"sound: {(dev.ID == main ? "DEFAULT " : "")}{dev.FriendlyName}, {dev.AudioEndpointVolume.MasterVolumeLevelScalar:P0}, {dev.AudioClient.MixFormat}"); var list = dev.AudioSessionManager.Sessions;
                for (int i = 0; i < list.Count; i++) { var x = list[i]; string who = ""; try { using var pr = Process.GetProcessById((int)x.GetProcessID); who = pr.ProcessName; } catch { } if (who is "chrome" or "msedgewebview2" or "Knobwave") Log.Write($"sound:    {who} {x.State}, {x.SimpleAudioVolume.Volume:P0}{(x.SimpleAudioVolume.Mute ? " muted" : "")}, peak {x.AudioMeterInformation.MasterPeakValue:0.000}"); }
            }
            return;
        }
        if (args.Contains("--player")) { Task.Run(() => PlayerTest(args[1])).Wait(); return; }
        if (args.Contains("--slider")) { foreach (var w in WindowList.Get().Where(w => w.Title.StartsWith(args[1]))) Log.Write($"slider: {Task.Run(() => AddressBar.Volume(w.Handle)).Result}, program {WindowList.Program(w.Handle)}"); return; }
        if (args.Contains("--where")) { try { var h = Task.Run(() => HubData.Here()).Result; Log.Write(h is null ? "location: not allowed" : args.Length > 2 ? $"location: within 30 km of the place given: {Math.Abs(h.Value.Lat - double.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture)) < .3 && Math.Abs(h.Value.Lon - double.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture)) < .4}" : "location: found"); } catch (Exception e) { Log.Write("location: " + e.GetBaseException().Message); } return; }
        if (args.Contains("--setup") || args.Contains("--remove")) { Setup.Command(args); return; }
        if (args.Contains("--sign-in-clock")) { Standby.SignInClock(); return; }
        bool sim = args.Contains("--sim"), shots = args.Contains("--shots");
        using var one = new Mutex(true, sim || shots ? "Knobwave.test" : "Knobwave.single", out bool first);
        if (!first && !sim && !shots) return;

        if (args.Contains("--usbtest")) { UsbTest(); return; } if (args.Contains("--soundtest")) { SoundTest(); return; }
        ApplicationConfiguration.Initialize(); if (!sim && !shots) Setup.MoveOld();
        Application.ThreadException += (_, e) => Log.Write("ui thread: " + e.Exception);
        var ctx = new WindowsFormsSynchronizationContext(); SynchronizationContext.SetSynchronizationContext(ctx);
        IDeck deck = shots ? new ShotDeck() : sim ? new SimDeck() : new UsbDeck();
        WebPlayer.Silent = shots; if (shots) Launcher.Kept = []; if (shots) HubData.Here = () => Task.FromResult<(double, double)?>(null); using var audio = new AudioService(); using var data = new HubData(); using var web = new WebPlayer(ctx); using var sites = new WebPlayer(ctx, "AX310 websites", .8); using var ghome = new WebPlayer(ctx, "AX310 Google Home"); var google = new GoogleHome(ghome); using var chrome = new ChromeLink(); using var home = new HomeAssistant();
        var engine = new Engine(deck, audio, data, web, chrome, home, sites, google); void Rest(string why) { if (Config.Current.WhenOff != "dark") deck.Rest(Standby.Picture(why)); }
        if (!shots) _ = engine.Pc.Start(); if (shots) { Knobwave.Ui.Rest.PcIdle = () => 0; Knobwave.Ui.Rest.Video = () => false; } using var hotkey = new Hotkey(engine.TakeOver, signOut => Rest(signOut ? "Signed out" : "PC is off"), shots ? _ => { } : engine.ScreensOff, shots ? _ => { } : engine.Night);
        SystemEvents.PowerModeChanged += (_, e) => { if (e.Mode == PowerModes.Suspend) Rest("PC is asleep"); else if (e.Mode == PowerModes.Resume) deck.Unrest(); };
        using var tray = new NotifyIcon { Text = "Knobwave - AX310 Hub", Icon = MakeIcon(), Visible = !shots, ContextMenuStrip = Menu(deck, web, sites, ghome, home) };
        Log.Write("started" + (sim ? " (simulator)" : ""));
        if (Environment.GetEnvironmentVariable("AX310_TEST") == "pace") _ = PaceTest(engine, web, args[^1]);
        else if (shots) _ = Shots((ShotDeck)deck, web, sites, google, home, data, engine, args[^1]);
        Application.Run();
        tray.Visible = false; engine.Dispose(); Rest("Knobwave is closed"); deck.Dispose();
        Log.Write("stopped");
    }

    /// A smoothly moving local page on the real deck: how even is the rhythm?
    static async Task PaceTest(Engine e, WebPlayer w, string page)
    {
        await Task.Delay(1500); w.Mute(); e.PlayOnDeck(page, 0); await Task.Delay(3000); e.Pace.Take(); for (int i = 0; i < 2; i++) { await Task.Delay(5000); Log.Write("pace: " + e.Pace.Take()); } Application.Exit();
    }

    /// Our own JPEG writer against the usual one: pages of text, noise and flat colour at several qualities, and changing bit by bit must give the same file as starting over.
    static unsafe void JpegCheck(Action<string, bool> check)
    {
        using var on = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 480, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque)); using var pix = on.PeekPixels(); byte* at = (byte*)pix.GetPixels(); var r = new Random(5); using var ink = new SkiaSharp.SKPaint();
        double Error(byte[] jpeg) { using var b = SkiaSharp.SKBitmap.Decode(jpeg, new SkiaSharp.SKImageInfo(800, 480, SkiaSharp.SKColorType.Bgra8888, SkiaSharp.SKAlphaType.Opaque)); byte* p = (byte*)b.GetPixels(); double sum = 0; for (int y = 0; y < 480; y++) for (int x = 0; x < 3200; x++) if (x % 4 != 3) { double e = at[y * pix.RowBytes + x] - p[y * b.RowBytes + x]; sum += e * e; } return Math.Sqrt(sum / (800 * 480 * 3)); }
        byte[] Usual(int q) { using var j = pix.Encode(new SkiaSharp.SKJpegEncoderOptions(q, SkiaSharp.SKJpegEncoderDownsample.Downsample420, SkiaSharp.SKJpegEncoderAlphaOption.Ignore)); return j.ToArray(); }
        void Page() { on.Canvas.Clear(Draw.Bg); for (int i = 0; i < 60; i++) { ink.Color = new((uint)r.Next() | 0xFF000000); on.Canvas.DrawRect(r.Next(700), r.Next(400), r.Next(200), r.Next(120), ink); on.Canvas.Label("Text " + i, r.Next(700), r.Next(480), r.Next(12, 60), new((uint)r.Next() | 0xFF000000)); } on.Canvas.Flush(); }
        void Noise() { on.Canvas.Flush(); for (int y = 0; y < 480; y++) for (int x = 0; x < 800; x++) ((uint*)(at + y * pix.RowBytes))[x] = (uint)(r.Next(2) * 0xFFFFFF) | 0xFF000000; }
        string all = ""; bool close = true; foreach (var (name, draw) in new (string, Action)[] { ("page", Page), ("noise", Noise), ("flat", () => { on.Canvas.Clear(new(255, 255, 255)); on.Canvas.Flush(); }) }) foreach (int q in new[] { 40, 90, 95 })
        {
            draw(); var own = new JpegWriter().Write(at, pix.RowBytes, q); var usual = Usual(q); double a = Error(own), b = Error(usual); close &= a < b * 1.02 + .3; all += $" {name} {q}: {a:0.0}/{b:0.0} {own.Length / 1024}/{usual.Length / 1024} KB,"; if (Environment.GetEnvironmentVariable("AX310_JPEGS") is { } dir) File.WriteAllBytes(Path.Combine(dir, $"{name}{q}.jpg"), own);
        }
        check("own JPEGs are as good as the usual ones:" + all, close);
        Page(); var writer = new JpegWriter(); writer.Write(at, pix.RowBytes, 90); bool same = true; int most = 0; for (int i = 0; i < 150; i++) { ink.Color = new((uint)r.Next() | 0xFF000000); on.Canvas.DrawRect(r.Next(800), r.Next(480), r.Next(60), r.Next(60), ink); on.Canvas.Flush(); same &= writer.Write(at, pix.RowBytes, 90).AsSpan().SequenceEqual(new JpegWriter().Write(at, pix.RowBytes, 90)); most = Math.Max(most, writer.Changed); }
        check($"150 small changes, at most {most} squares each, give the same file as starting over", same && most < 60); var kept = writer.Write(at, pix.RowBytes, 90); check("nothing changed, nothing written", writer.Changed == 0 && ReferenceEquals(kept, writer.Write(at, pix.RowBytes, 90)));
    }

    /// A made-up deck that works like the real one: knobs stop at 0 and 20, a set level shows in the reports only from the next click, and setting it stalls the deck.
    static void KnobCheck(Action<string, bool> check)
    {
        int[] level = [19, 2, 20, 20, 0, 7], shown = [19, 2, 20, 20, 0, 7], want = [-1, -1, -1, -1, -1, -1]; var turns = new List<KnobTurned>(); int orders = 0; long now = Environment.TickCount64 - 60000;
        var d = new ReportDecoder(e => { if (e is KnobTurned t) turns.Add(t); }); var r = new byte[58];
        void Report(int touch, int push = 0) { Array.Clear(r); r[6] = (byte)push; r[7] = (byte)touch; for (int i = 0; i < 6; i++) r[8 + i] = (byte)shown[i]; byte sum = 0; foreach (var b in r.AsSpan(0, 57)) sum += b; r[57] = sum; d.Feed(r); }
        void Click(int k, int by, bool said = true) { int v = Math.Clamp(level[k] + by, 0, 20); if (v != level[k]) { level[k] = v; shown[k] = v | shown[k] & 0x60; } if (said) Report(1 << k); }
        void Pass(long ms) { for (long end = now + ms; now < end;) { now += 100; if (d.Due(want, now) is { } six) { orders++; for (int i = 0; i < 6; i++) level[i] = six[i]; } } }
        Report(0); d.Holds([.. level.Select(x => (byte)x)]); Pass(3000); bool still = orders == 0; want = [10, 10, -1, 15, 20, 3]; Pass(3000); check("knobs: one order puts them where their volumes are", still && orders == 1 && level.SequenceEqual([10, 10, 20, 15, 20, 3]));
        for (int i = 0; i < 25; i++) Click(4, -1); bool down = turns.Count == 20 && turns.All(t => t.Knob == 4 && t.Delta == -1) && KnobScale.Volume(turns[^1].Step) == 0; turns.Clear(); for (int i = 0; i < 12; i++) Click(4, 1, i % 3 == 2); Click(4, 1); Click(4, 5); Click(4, 5);
        check("knobs: all the way down and up, also when clicks come in one go", down && turns.Sum(t => t.Delta) == 20 && turns.Zip(turns.Skip(1)).All(p => p.Second.Step > p.First.Step) && KnobScale.Volume(turns[^1].Step) == 1);
        turns.Clear(); want[4] = 20; int before = orders; now = Environment.TickCount64; want[4] = 8; d.Due(want, now); Pass(300); bool waits = orders == before; Pass(3000); Click(4, 1); check("knobs: never set in the middle of a turn, then once", waits && orders == before + 1 && turns is [{ Step: 9, Delta: 1 }]);
        turns.Clear(); shown[4] |= 0x40; Report(16, 16); bool pushed = turns.Count == 0; Click(4, -1); check("knobs: a push is not a turn", pushed && turns is [{ Step: 8, Delta: -1 }]);
        check("knobs: every step is a volume of its own, and back", Enumerable.Range(0, 21).All(i => KnobScale.Step(KnobScale.Volume(i)) == i) && KnobScale.Step(.62f) == 15 && KnobScale.Step(1) == 20 && KnobScale.Step(.03f) is 2 or 3);
    }

    /// The graphics card and the processor must make the same picture out of ordinary and HDR frames.
    static unsafe void TonesCheck(Action<string, bool> check)
    {
        Vortice.Direct3D11.D3D11.D3D11CreateDevice(null, Vortice.Direct3D.DriverType.Hardware, Vortice.Direct3D11.DeviceCreationFlags.None, null!, out Vortice.Direct3D11.ID3D11Device? d, out Vortice.Direct3D11.ID3D11DeviceContext? c).CheckError(); using var _1 = d!; using var _2 = c!;
        using var card = ToneShader.Try(d!, c!); if (card is null) { Log.Write("tones: this card cannot, the processor does it"); return; }
        const int W = 803, H = 453; var r = new Random(3); var half = new ushort[W * H * 4]; byte[] a = new byte[W * H * 4], b = new byte[W * H * 4]; string all = ""; bool same = true;
        foreach (var (name, white, top) in new[] { ("ordinary", 1f, 1f), ("ordinary on an HDR screen", 2.5f, 2.5f), ("HDR", 1f, 6f), ("HDR on an HDR screen", 2.5f, 12f) })
        {
            for (int y = 0; y < H; y++) for (int x = 0; x < W; x++) for (int k = 0; k < 4; k++) half[(y * W + x) * 4 + k] = BitConverter.HalfToUInt16Bits((Half)(k == 3 ? 1 : (float)Math.Pow(r.NextDouble(), 3) * top - (r.Next(50) == 0 ? .1f : 0)));
            fixed (ushort* p = half) fixed (byte* pa = a, pb = b)
            {
                using var t = d!.CreateTexture2D(new Vortice.Direct3D11.Texture2DDescription(Vortice.DXGI.Format.R16G16B16A16_Float, W, H, 1, 1, Vortice.Direct3D11.BindFlags.ShaderResource), new Vortice.Direct3D11.SubresourceData((nint)p, W * 8)); using var v = d.CreateShaderResourceView(t);
                ToneCurve one = new(), two = new(); one.SetWhite(white); two.SetWhite(white); new ToneTable().Map(one, (nint)p, W * 8, pa, W * 4, W, H); card.Map(two, v, 0, W, H, pb, W * 4);
                int most = 0; for (int i = 0; i < a.Length; i++) most = Math.Max(most, Math.Abs(a[i] - b[i])); same &= most <= 1 && Math.Abs(one.Most - two.Most) < .001f && one.Most > 1 == top > white; all += $" {name}: off by {most} of 255, room to {two.Most:0.00},";
            }
        }
        check("the graphics card makes the same colours as the processor:" + all.TrimEnd(','), same);
    }

    /// Developer aid: how well a real browser obeys, with a test page only. Its window's title tells where its video really is.
    static async Task PlayerTest(string title)
    {
        var pc = new PcVideo(); await pc.Start(); await Task.Delay(500); using var p = await pc.Player(title); if (p is null || p.Title != title) { Log.Write("player: not the test page, left alone"); return; }
        double Real() => WindowList.Get().Select(w => System.Text.RegularExpressions.Regex.Match(w.Title, @"^KWTIME ([\d.]+)")).FirstOrDefault(m => m.Success) is { } m ? double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : -1;
        void Say(string what) => Log.Write($"player: {what}: playing {p.Playing}, at {p.At:0.00}, really {Real():0.00}, length {p.Length:0.0}, rate {p.Rate}");
        Say("start"); bool ok = await p.Pause(); await Task.Delay(700); Say($"pause {ok}"); ok = await p.Seek(20); await Task.Delay(900); Say($"seek to 20 {ok}"); ok = await p.Play(); await Task.Delay(1500); Say($"play {ok}"); ok = await p.Seek(5); await Task.Delay(1500); Say($"seek to 5 {ok}"); await Task.Delay(4000); Say("later");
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
        SetupForm? open = null; void Buttons() { if (open is null || open.IsDisposed) open = new SetupForm(); open.Show(); open.Activate(); }
        var take = new ToolStripMenuItem("Take over from Creator Central", null, (_, _) => TakeOver());
        var auto = new ToolStripMenuItem("Start with Windows", null, (_, _) => Setup.Autostart = !Setup.Autostart); var clock = new ToolStripMenuItem("Clock on the sign-in screen", null, (_, _) => Setup.SignInClock(!Setup.HasSignInClock));
        static EventHandler Edit(string f) => (_, _) => Process.Start(new ProcessStartInfo("notepad.exe") { ArgumentList = { Path.Combine(Config.Dir, f) } });
        m.Items.AddRange([status, take, new ToolStripSeparator(), new ToolStripMenuItem("Buttons and apps...", null, (_, _) => Buttons()),
            new ToolStripMenuItem("Show/hide web player on desktop (sign in, type)", null, (_, _) => web.ToggleOnDesktop()), new ToolStripSeparator(),
            new ToolStripMenuItem("Connect Home Assistant...", null, (_, _) => new ConnectForm(home).Show()),
            new ToolStripMenuItem("Install the Chrome button", null, (_, _) => { Process.Start("explorer.exe", $"/select,\"{Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, Directory.Exists(Path.Combine(AppContext.BaseDirectory, "chrome-extension")) ? "." : "..", "chrome-extension", "manifest.json"))}\""); MessageBox.Show("1. In Chrome, open chrome://extensions\n2. Turn on Developer mode (top right)\n3. Click Load unpacked and pick the chrome-extension folder that just opened\n\nA deck button then appears in the YouTube player.", "Play on AX310"); }),
            new ToolStripMenuItem("Edit settings", null, Edit("config.json")), new ToolStripSeparator(), auto, clock, new ToolStripSeparator(), new ToolStripMenuItem("Exit", null, (_, _) => Application.Exit())]);
        var sign = new ToolStripMenuItem("Sign in to websites"); m.Items.Insert(5, sign);
        m.Opening += (_, _) => { sign.DropDownItems.Clear(); sign.DropDownItems.Add("Google Home", null, (_, _) => ghome.ShowOnDesktop("https://home.google.com/login")); foreach (var s in Config.Current.SecuritySites) sign.DropDownItems.Add(s.Name, null, (_, _) => sites.ShowOnDesktop(s.Url)); status.Text = "Deck: " + deck.Status; take.Visible = UsbDeck.VendorAppRunning; auto.Checked = Setup.Autostart; clock.Checked = Setup.HasSignInClock; };
        return m;
    }

    /// Creator Central runs as administrator, so closing it needs a Windows prompt.
    static void TakeOver()
    {
        try { Process.Start(new ProcessStartInfo("taskkill.exe", "/F /T /IM \"AVerMedia Creator Central.exe\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    internal static Icon MakeIcon()
    {
        using var b = new Bitmap(32, 32); using (var g = Graphics.FromImage(b))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias; using var bg = new SolidBrush(Color.FromArgb(29, 32, 37)); g.FillRectangle(bg, 0, 0, 32, 32);
            using var a = new SolidBrush(Color.FromArgb(255, 180, 84)); g.FillRectangle(a, 5, 14, 5, 13); g.FillRectangle(a, 13, 6, 5, 21); g.FillRectangle(a, 21, 18, 5, 9);
        }
        return Icon.FromHandle(b.GetHicon());
    }

    /// Walks the pages headlessly and saves what the deck would show.
    static async Task Shots(ShotDeck d, WebPlayer web, WebPlayer sites, GoogleHome google, HomeAssistant home, HubData data, Engine engine, string dir)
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
                foreach (int b in new[] { 2, 2, 2, 2, 2, 1, 0, 2, 2, 2, 2, 2, 1, 0 })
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
                if (Environment.GetEnvironmentVariable("AX310_PART") == "nap")
                {   // the hidden browser goes when nobody has looked for a while, and is back when somebody does
                    GoogleHome.Nap = TimeSpan.FromSeconds(2); await Press(0); await Task.Delay(1200); Check("asleep first, still there", google.Web.Ready); await Press(2); await Press(2); await Task.Delay(1800); Check("back in time: it stays", google.Web.Ready); await Press(0); Check("then its browser is closed", await Until(() => !google.Web.Ready, 6000)); await Task.Delay(800);
                    int faults = Engine.Faults; await Press(2); await Press(2); Check("opened again by itself", await Until(() => google.Web.Ready, 9000)); await Task.Delay(2500); var lamp = google.Entities.First(x => x.Id == "light.Kitchen/Counter"); bool on = lamp.On; google.Send(lamp, !on); Check("and works", await Until(() => google.Entities.First(x => x.Id == lamp.Id).On != on, 9000) && Engine.Faults == faults); return;
                }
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
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "share")
            {   // the same video here and on the PC: a page whose video has a clock of its own, and a player that stands in for the browser
                static void Check(string what, bool ok) => Log.Write($"SHARETEST {(ok ? "PASS" : "FAIL")} {what}"); int no = 0; async Task Shot(string n) { await Task.Delay(250); Save($"{++no:00}-{n}"); }
                {   // the picture of the tab itself: a stand-in for the page script, or with AX310_PART=tab a real browser that has the extension
                    async Task<bool> Till(Func<bool> what, int ms = 4000) { for (int i = 0; i < ms / 25; i++) { if (what()) return true; await Task.Delay(25); } return false; }
                    if (Environment.GetEnvironmentVariable("AX310_PART") == "tab")
                    {
                        Check("a tab that plays calls by itself", await Till(() => engine.Chrome.Tab(null) is not null, 25000)); var tab = engine.Chrome.Tab(null); if (tab is null) return; engine.Post(() => engine.Go(0)); await Task.Delay(300); engine.TakeOver();
                        Check("its picture is on the deck", await Till(() => tab.FrameId > 5)); await Shot("tab"); int n = tab.FrameId, f = d.Frames; double at = tab.At; await Task.Delay(5000); Check($"smooth: {(tab.FrameId - n) / 5.0:0.0} pictures a second, {(d.Frames - f) / 5.0:0.0} on the deck, {tab.Frame!.Length / 1024} KB each, played {tab.At - at:0.0} s", tab.FrameId - n > 125 && d.Frames - f > 120 && tab.At - at is > 4.5 and < 5.5);
                        File.WriteAllText(Path.Combine(Config.Dir, "hide"), ""); await Task.Delay(1500); n = tab.FrameId; await Task.Delay(12000); Check($"tab behind another: {(tab.FrameId - n) / 12.0:0.0} pictures a second", tab.FrameId - n > 270); await Shot("tab-behind");
                        await Tap(400, 100); await Tap(400, 208); Check("pause there", await Till(() => !tab.Playing)); await Task.Delay(300); n = tab.FrameId; await tab.Seek(3); Check("a jump while paused shows that picture", await Till(() => tab.FrameId > n && Math.Abs(tab.At - 3) < .1)); await Shot("tab-paused"); await tab.Play(); Check("goes on", await Till(() => tab.Playing && tab.FrameId > n + 10)); await Task.Delay(300);
                        foreach (string how in new[] { "the next video, in the same player", "one in a new player" }) { string old = tab.Url; tab.Next(); bool other = await Till(() => tab.Url != old); await Task.Delay(1000); n = tab.FrameId; await Task.Delay(2000); Check($"{how}: {(tab.FrameId - n) / 2.0:0.0} pictures a second", other && tab.FrameId - n > 48 && engine.Page.Name == "Video" && !web.Ready); await Shot("tab-next"); }
                        engine.Post(() => engine.Go(0)); await Task.Delay(500); n = tab.FrameId; await Task.Delay(600); Check("another page: no pictures, still playing", tab.FrameId - n <= 1 && tab.Playing); engine.Post(() => engine.Go(1)); Check("and they come again", await Till(() => tab.FrameId > n + 10)); Check("the deck's own browser never started", !web.Ready && web.State is null);
                        File.WriteAllText(Path.Combine(Config.Dir, "close"), ""); Check("closed there, closed here", await Till(() => engine.Page.Name == "Mixer", 9000)); return;
                    }
                    byte[] Green(int step, int w = 800, int h = 480, bool cut = false) { using var s = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(w, h)); s.Canvas.Clear(new SkiaSharp.SKColor(0, (byte)(100 + step % 50), 0)); using var i = s.Snapshot(); using var j = i.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 85); return cut ? j.ToArray()[..^2] : j.ToArray(); }
                    async Task<System.Net.WebSockets.ClientWebSocket?> Line(string origin) { var w = new System.Net.WebSockets.ClientWebSocket(); w.Options.SetRequestHeader("Origin", origin); try { await w.ConnectAsync(new($"ws://localhost:{ChromeLink.Port}/live"), default); return w; } catch (System.Net.WebSockets.WebSocketException) { return null; } }
                    Check("strangers are turned away", await Line("https://www.youtube.com") is null && await Line("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa") is null); Check("only pictures the deck can show", TabVideo.Fits(Green(1)) && !TabVideo.Fits(Green(1, 640)) && !TabVideo.Fits(Green(1, cut: true)) && !TabVideo.Fits(new byte[5000]));
                    var line = await Line("chrome-extension://" + ChromeLink.ExtensionId); var told = new System.Collections.Concurrent.ConcurrentQueue<string>(); bool playing = true, sends = true, video = true; double at0 = 50; string name = "tab-1"; int pics = 0;
                    Task Tell(object x) => line!.SendAsync(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(x)), System.Net.WebSockets.WebSocketMessageType.Text, true, default); Task State() => Tell(new { id = name, url = "https://www.youtube.com/watch?v=abcdefghijk", title = "From a tab", time = at0, duration = 600.0, playing, rate = 1.0, captions = false, video });
                    async Task Hear(System.Net.WebSockets.ClientWebSocket w) { var b = new byte[4000]; try { while (true) { var r = await w.ReceiveAsync(b, default); if (r.Count == 0) return; told.Enqueue(System.Text.Json.JsonDocument.Parse(b.AsMemory(0, r.Count)).RootElement.GetProperty("do").GetString()!); } } catch (Exception) { } } bool Told(string what) => told.Contains(what);
                    async Task Pictures() { while (name != "") { if (sends && line is { State: System.Net.WebSockets.WebSocketState.Open } w && Told("start")) try { await w.SendAsync(Green(pics++), System.Net.WebSockets.WebSocketMessageType.Binary, true, default); } catch (Exception) { } await Task.Delay(33); } }
                    _ = Hear(line!); await State(); await Task.Delay(300); Check("known, but not asked for its picture yet", engine.Chrome.Tab("https://youtu.be/abcdefghijk") is not null && !Told("start")); engine.Post(() => engine.Go(0)); await Task.Delay(300); engine.TakeOver(); await Till(() => Told("start")); _ = Pictures(); var tv = engine.Chrome.Tab(null)!;
                    Check("on the deck as it came", await Till(() => tv.FrameId > 10 && d.Last is { } j && TabVideo.Fits(j) && j.Length == tv.Frame!.Length) && engine.Page is { Name: "Video", FullScreen: true } && !web.Ready); await Tap(400, 100); await Shot("tab-controls"); await Tap(400, 208); Check("pause goes to the tab", await Till(() => Told("pause"))); playing = false; await State(); await Task.Delay(200); await Tap(400, 208); Check("play too", await Till(() => Told("play"))); playing = true; await State(); await Tap(580, 208); Check("and a jump", await Till(() => Told("seek")));
                    foreach (var (x, what) in new[] { (100, "captions"), (300, "speed"), (500, "next") }) { await Tap(x, 430); Check(what + " as well", await Till(() => Told(what))); } await Task.Delay(5400);
                    told.Clear(); line!.Abort(); await Task.Delay(700); line = await Line("chrome-extension://" + ChromeLink.ExtensionId); _ = Hear(line!); await State(); Check("the extension fell asleep: the tab calls again and goes on", await Till(() => Told("start")) && await Till(() => tv.FrameId > 20) && engine.Page.Name == "Video"); int pic = tv.FrameId; Check("with pictures", await Till(() => tv.FrameId > pic + 5));
                    engine.Post(() => engine.Go(0)); Check("another page: the pictures stop", await Till(() => Told("stop"))); told.Clear(); engine.Post(engine.TakeOver); Check("back: they come again", await Till(() => Told("start"))); await Tap(400, 100); await Tap(700, 430); await Task.Delay(400); Check("only on the PC: closed here, untouched there", engine.Page.Name == "Mixer" && !Told("pause") && Told("stop"));
                    told.Clear(); engine.Post(engine.TakeOver); await Till(() => Told("start")); video = false; playing = false; await State(); Check("the tab went to another site: back to where you were", await Till(() => engine.Page.Name == "Mixer", 6000)); video = playing = true; await State(); await Till(() => engine.Chrome.Tab(null) is not null);
                    string? opened = null; engine.Post(engine.TakeOver); await Till(() => engine.Page.Name == "Video"); await Task.Delay(300); engine.Played = (u, _, _) => opened = u; await Tell(new { fail = "no picture here" }); Check("no picture from it: the second player instead", await Till(() => opened == "https://www.youtube.com/watch?v=abcdefghijk") && engine.Chrome.Tab(null) is null); engine.Played = null; name = ""; line!.Abort(); engine.Post(() => { engine.Page.Reselect(); engine.Go(0); }); await Task.Delay(4600);
                }
                string page = Path.Combine(Config.Dir, "share.html"); File.WriteAllText(page, "<title>shared</title><div id=movie_player class=html5-video-player><video></video></div><script>const v=document.querySelector('video');let at=5,from=performance.now(),rate=1,stopped=false,now=()=>stopped?at:at+(performance.now()-from)/1000*rate,set=f=>{at=now();from=performance.now();f()},tell=n=>v.dispatchEvent(new Event(n));const own={readyState:{value:4},duration:{value:600},paused:{get:()=>stopped},currentTime:{get:now,set:x=>{set(()=>at=x);tell('seeked')}},playbackRate:{get:()=>rate,set:x=>{set(()=>rate=x);tell('ratechange')}}};Object.defineProperties(v,own);v.play=()=>{set(()=>stopped=false);tell('play')};v.pause=()=>{set(()=>stopped=true);tell('pause')};setTimeout(()=>{tell('playing');__ax.fill(true)},300);setInterval(()=>stopped||tell('timeupdate'),250)</script>");
                string url = new Uri(page).AbsoluteUri; var pcp = new StandInPlayer { Title = "shared", Length = 600 }; pcp.Set(100, true); Found? found = new(url, 100, 0, pcp, .4, "nobody"); Engine.Finder = (_, _) => Task.FromResult(found); await Task.Delay(1200); engine.Pc.Now = "shared"; engine.Redraw(); await Task.Delay(400); int px = (int)engine.OfferAt.MidX; engine.Post(() => engine.Go(0)); await Task.Delay(400); await Tap(px, 28);
                double Off() => web.State is { HasVideo: true } s ? s.Position - pcp.At : 999; async Task<bool> Soon(Func<bool> what, int tries = 80) { for (int i = 0; i < tries; i++) { if (what()) return true; await Task.Delay(100); } return false; }
                Check("shown here too, in step, silent", await Soon(() => Math.Abs(Off()) < .15) && web.Quiet && pcp.Playing && pcp.Asked == ""); pcp.Set(pcp.At + .8, true); bool caught = await Soon(() => Math.Abs(Off()) < .15); Check($"a small difference is caught up: {Off():0.00} s", caught);
                pcp.Set(300, true); Check("a jump on the PC comes along", await Soon(() => Math.Abs(Off()) < .4)); pcp.Set(pcp.At, false); Check("so does a pause", await Soon(() => web.State!.Paused)); pcp.Set(pcp.At, true); Check("and going on", await Soon(() => !web.State!.Paused));
                await Tap(400, 100); await Shot("shared"); await Tap(400, 208); Check("a pause here pauses the PC", pcp.Asked == "pause" && !pcp.Playing); await Tap(400, 208); Check("and play plays there", pcp.Asked == "pause play" && pcp.Playing); double was = pcp.At; await Tap(580, 208); Check("ten seconds on, on both", pcp.At - was is > 9 and < 12); await Task.Delay(1500);
                engine.Post(() => engine.Go(0)); await Task.Delay(700); Check("another page: rests here, plays there", pcp.Playing); engine.Post(() => engine.Go(1)); Check("and is back in step", await Soon(() => Math.Abs(Off()) < .4 && !web.State!.Paused));
                pcp.Asked = ""; await Tap(400, 100); await Tap(133, 430); await Task.Delay(500); Check("only here: the PC waits, the sound comes over", pcp.Asked == "pause" && !pcp.Playing && !web.Quiet && !web.State!.Paused); pcp.Asked = ""; await Shot("only-here");
                await Tap(400, 100); await Shot("only-here-buttons"); await Tap(600, 430); await Task.Delay(900); Check($"to PC: closed here, goes on there in the same tab ({pcp.Asked})", pcp.Asked.StartsWith("seek") && pcp.Asked.EndsWith("play") && pcp.Playing && pcp.At > 300 && engine.Page.Name == "Mixer" && web.State is not { HasVideo: true });
                pcp.Asked = ""; engine.Post(() => engine.Go(0)); await Task.Delay(300); await Tap(px, 28); await Soon(() => Math.Abs(Off()) < .4); await Tap(400, 100); await Tap(400, 430); await Task.Delay(700); Check("only on the PC: closed here, untouched there", pcp.Playing && pcp.Asked == "" && engine.Page.Name == "Mixer" && web.State is not { HasVideo: true });
                engine.Post(engine.OpenClock); await Task.Delay(400); engine.Post(engine.TakeOver); await Soon(() => Math.Abs(Off()) < .4); pcp.Gone = true; pcp.Set(pcp.At, false); Check("closed on the PC: back to the clock it came from", await Soon(() => engine.Page.Name == "Clock", 30));
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "apps")
            {   // Tiles, the lights page and the lights themselves. Only harmless actions are pressed.
                if (Environment.GetEnvironmentVariable("AX310_PART") == "bench")
                {   // developer aid: what a picture costs
                    await Task.Delay(1500); engine.Bench(); return;
                }
                int broken = 0, off = 0; Parallel.For(0, 8, new ParallelOptions { MaxDegreeOfParallelism = 8 }, n => { try { using var s = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(40, 40)); var ink = new SkiaSharp.SKColor((byte)(n * 30), 90, 200); for (int i = 0; i < 1500; i++) { s.Canvas.Label("Ag", 0, 20, 8 + i % 300 * .1f, ink); s.Canvas.Clear(); s.Canvas.Box(new(0, 0, 40, 40), ink, 0); using var p = s.PeekPixels(); if (p.GetPixelColor(20, 20) != ink) Interlocked.Increment(ref off); } } catch { Interlocked.Increment(ref broken); } }); Log.Write($"APPTEST {(broken + off == 0 ? "PASS" : "FAIL")} eight threads draw at once: {broken} broken, {off} wrong colours");
                void Check(string what, bool ok) => Log.Write($"APPTEST {(ok ? "PASS" : "FAIL")} {what}"); int no = 0; async Task Shot(string n) { await Task.Delay(250); Save($"{++no:00}-{n}"); } var g = Config.Current; (int X, int Y) At(int i) => (86 + i % 5 * 156, 126 + i / 5 * 138);
                JpegCheck(Check); TonesCheck(Check); KnobCheck(Check);
                Check("addresses", PcVideo.YouTube("youtube.com/watch?v=abc&t=5") == "https://youtube.com/watch?v=abc&t=5" && PcVideo.YouTube("https://www.youtube.com/shorts/abc") is not null && PcVideo.YouTube("youtu.be/abc") is not null && PcVideo.YouTube("https://www.youtube.com/live/abc") is not null
                    && new[] { "youtube.com", "youtube.com/feed/subscriptions", "youtube.com.evil.test/watch?v=abc", "how to watch?v=1", "netflix.com/watch/1", "javascript:alert(1)", "file:///c:/watch?v=1", "" }.All(x => PcVideo.YouTube(x) is null));
                {   // taking a video over: from every place, and what happens with each kind of video. Nothing is really opened.
                    var opened = new List<(string Url, double At, double? Volume)>(); engine.Played = (u, at, v) => opened.Add((u, at, v)); Found? found = new("https://youtube.com/watch?v=abc", 83, 0, new StandInPlayer(), .4, "nobody"); Engine.Finder = (_, _) => Task.FromResult(found);
                    void Offer(string? t) { engine.Pc.Now = t; engine.Redraw(); } async Task<bool> Took(int x, int y) { opened.Clear(); await Tap(x, y); await Task.Delay(500); return opened is [("https://youtube.com/watch?v=abc", 83, > 0 and <= 1)] && engine.Page.Name == "Video"; }
                    engine.Post(() => engine.Go(0)); await Task.Delay(400); Offer(null); await Task.Delay(300); int plain = d.Frames; Offer("A very interesting video about nothing at all"); await Shot("offer-mixer"); int px = (int)engine.OfferAt.MidX; Check("take over from the top of any page", px > 0 && await Took(px, 28));
                    engine.Post(() => { engine.Go(1); engine.Page.Reselect(); }); await Task.Delay(3000); await Shot("offer-video"); Check("on the Video page", await Took(300, 184));
                    engine.Post(() => { engine.Go(0); engine.Forget(1000); }); await Task.Delay(1200); await Shot("offer-saver"); Check("on the screen saver, in one tap", engine.Page.Name == "Clock" && await Took(700, 436));
                    engine.Post(() => { engine.Go(0); engine.Forget(1000); }); await Task.Delay(1200); opened.Clear(); await Tap(200, 120); await Task.Delay(300); Check("elsewhere a touch still only wakes it", engine.Page.Name == "Mixer" && opened.Count == 0);
                    found = null; await Tap(px, 28); await Task.Delay(500); Check("hidden tab: a search for its title", opened is [(var search, 0, null)] && search.Contains("results?search_query=A%20very%20interesting")); web.Mute(); web.Open("about:blank"); for (int i = 0; i < 80 && !web.Ready; i++) await Task.Delay(100); found = new(null, 0, engine.TestWindow, new StandInPlayer()); opened.Clear(); engine.Post(() => engine.Go(0)); await Task.Delay(300); await Tap(px, 28); await Task.Delay(500); Check("not YouTube: its window is shown and goes on playing", opened.Count == 0 && engine.Page is { Name: "Video", FullScreen: true });
                    {   // a stand-in for YouTube's player says in its title what it was told
                        web.Open("data:text/html,<title>x</title><div id=movie_player><video></video></div><script>const p=movie_player,did=[],say=t=>{did.push(t);document.title=did.join(' ')};let set=100;p.setVolume=v=>{set=v;say('vol'+v)};p.getVolume=()=>set;p.getAvailableQualityLevels=()=>['hd1080','large'];p.setPlaybackQualityRange=(a,b)=>say(a+'-'+b);p.getPlaybackQuality=()=>'large';const v=document.querySelector('video');Object.defineProperty(v,'readyState',{value:4});Object.defineProperty(v,'paused',{value:false});setTimeout(()=>v.dispatchEvent(new Event('playing')),900);setInterval(()=>v.dispatchEvent(new Event('timeupdate')),500)</script>", .35);
                        for (int i = 0; i < 150 && web.State?.Title.Contains("vol") != true; i++) await Task.Delay(100); await Task.Delay(700); string told = web.State?.Title ?? ""; Check($"starts at the PC's volume, 480p at most: {told}", told.Contains("vol35") && told.Split("large-large").Length == 2 && told.Split("vol").Length == 2 && web.State!.Quality == "large"); web.Eval("movie_player.setVolume(100)"); bool again = false; for (int i = 0; i < 40 && !again; i++) { await Task.Delay(100); again = web.State?.Title.EndsWith("vol100 vol35") == true; } Check("a page that turns itself up is turned down again", again);
                        // the engine lists the switches in effect on its own page
                        web.Open("edge://gpu"); string card = ""; for (int i = 0; i < 50 && !card.Contains("disable_vp_auto_hdr"); i++) { await Task.Delay(200); card = await web.Ask("(function all(n){return (n.shadowRoot?all(n.shadowRoot):'')+(n.nodeType==3?n.data+' ':'')+[...n.childNodes].map(all).join('')})(document.body)"); }
                        Check("no RTX video processing", card.Contains("disable_vp_auto_hdr") && card.Contains("disable_vp_super_resolution") && card.Contains("disable_direct_composition_video_overlays")); if (Environment.GetEnvironmentVariable("AX310_CARD") is { } file) File.WriteAllText(file, card); web.Open("about:blank");
                    }
                    Offer(null); engine.Post(() => { engine.Page.Reselect(); engine.Go(0); }); await Task.Delay(500); Check("gone with the video", engine.OfferAt.IsEmpty); engine.Played = null;
                }
                Check("keys", Knobwave.Ui.Keys.Parse("Ctrl+Shift+M") is [0x11, 0x10, 0x4D] && Knobwave.Ui.Keys.Parse("Win+.") is [0x5B, 0xBE] && Knobwave.Ui.Keys.Parse("F13") is [0x7C] && Knobwave.Ui.Keys.Parse("Ctrl+Banana") is null);
                await Tap(Engine.TabMids[^1], 28); for (int i = 0; i < 80 && Config.Current.Tiles is not { Count: > 0 }; i++) await Task.Delay(100); await Task.Delay(1500); await Shot("apps"); var first = Config.Current.Tiles ?? []; Check($"first tiles: {first.Count}, {first.Count(t => t.Do.StartsWith(Shell.Folder))} programs", first.Count >= 6);
                Config.Current.Tiles = [new("Stopwatch", "stopwatch"), new("5 minute timer", "timer:5"), new("Flip a coin", "coin"), new("Tokyo", "time:Tokyo Standard Time"), new("Mic", "mutemic"), .. first.Take(4)]; Config.Save(); await Task.Delay(600);
                await Tap(At(0).X, At(0).Y); await Tap(At(1).X, At(1).Y); await Tap(At(2).X, At(2).Y); await Task.Delay(1300); await Shot("live"); Check("the timer runs", engine is { TimerEnds: > 0, TimerFrom: "timer:5" } && engine.TimerLeft is > 290 and < 300); await Tap(At(0).X, At(0).Y); await Tap(At(1).X, At(1).Y);
                await Hold(At(1).X, At(1).Y); await Task.Delay(800); Lift(At(1).X, At(1).Y); await Shot("edit"); await Tap(300, 440); await Task.Delay(400); Check("and stops with a second tap", engine.TimerEnds <= 0); Check("ready-made actions are what they say", Knobwave.Ui.Actions.All.All(a => a.Do.IndexOf(':') is var i && (i < 0 || a.Do == "ms-settings:" || Knobwave.Ui.Actions.Kind(a.Do) == a.Do[..i]))); Check("nothing was opened on the PC", Launcher.Kept!.Count == 0 && Launcher.Open("knobwave-nobody:1") is not null && Launcher.Open("timer:5") is not null && Launcher.Open("ms-settings:") is null && Launcher.Kept is ["ms-settings:"]); Check("moved right", Config.Current.Tiles![2].Do == "timer:5"); int n = Config.Current.Tiles.Count; await Tap(490, 440); await Task.Delay(400); Check("removed", Config.Current.Tiles.Count == n - 1 && Config.Current.Tiles.All(t => t.Do != "timer:5")); await Tap(690, 440);
                n = Config.Current.Tiles.Count; await Tap(At(n).X, At(n).Y); await Task.Delay(1800); await Shot("add"); await Tap(260, 36); await Task.Delay(300); await Tap(200, 500 - 340); await Task.Delay(400); await Shot("add-actions"); Check("added an action", Config.Current.Tiles.Count == n + 1); await Tap(764, 36); await Swipe(400, 420, 400, 120); Lift(400, 120); await Shot("scrolled");
                await Tap(700, 30); await Task.Delay(300); await Tap(330, 436); await Shot("strip"); await Tap(400, 125); await Task.Delay(300); await Tap(660, 366); await Shot("strip-pulse"); Check("effect chosen", LightShow.Known(Config.Current.LightStrip, LightShow.StripEffects) == "Pulse" && Config.Current.LightBrightness is > 65 and < 75); await Tap(256, 40); await Tap(400, 125); await Shot("buttons"); await Tap(414, 40); await Shot("knobs"); await Tap(572, 40); await Shot("display"); await Tap(83, 199); await Tap(120, 344); await Tap(400, 279); await Task.Delay(200); await Shot("display-set"); Check("dimming can be set", Config.Current is { DimAfterMinutes: 0, DimWhileInUse: true, DimToPercent: 55 }); await Tap(486, 424); await Shot("tuning");
                d.Raise(new KnobTurned(0, -5)); d.Raise(new KnobTurned(1, 3)); await Task.Delay(200); Check($"knobs tune the rhythm: {Config.Current.MaxFps:0.00}", Math.Abs(Config.Current.MaxFps - 29.53) < .001); int f = d.Frames; await Task.Delay(3000); Check($"on the beat: {(d.Frames - f) / 2.5:0.0} a second", d.Frames - f is > 85 and < 92); await Tap(300, 436); await Task.Delay(200); Check("cancel puts it back", Config.Current is { MaxFps: 30, SteadyPictures: false }); await Tap(756, 40); await Task.Delay(300); await Shot("back");
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "rest")
            {   // Nobody there: made-up idle times, then the real engine with a stand-in deck.
                static void Check(string what, bool ok) => Log.Write($"RESTTEST {(ok ? "PASS" : "FAIL")} {what}"); double pc = 0; Knobwave.Ui.Rest.PcIdle = () => pc; bool kept = true; Knobwave.Ui.Rest.NightKept = () => kept; var g = Config.Current; g.ScreenBrightness = 100; g.LightBrightness = 100; var r = new Knobwave.Ui.Rest(); var said = new List<(double At, int Level)>(); double at = 1000;
                Shade Go(double seconds, double touched, bool playing = false) { said.Clear(); Shade x = Shade.Bright; for (double end = at + seconds; at < end; at += .025) { x = r.Decide(at, touched, playing); r.Step(at, f => said.Add((at, f[3]))); } return x; }
                Check("bright while the PC is in use", Go(1, 0) == Shade.Bright && said is [(_, 100)]); pc = 299; Check("still, after 4:59", Go(1, 0) == Shade.Bright && said.Count == 0); pc = 300; Check("a deck just used stays bright", Go(1, at - 20) == Shade.Bright); Check("a playing video too", Go(1, 0, true) == Shade.Bright);
                Check("no dimming right after it", Go(290, 0) == Shade.Bright); at += 20; Go(1, 0); bool film = true; Knobwave.Ui.Rest.Video = () => film; Go(1.2, 0); Check("a film on the PC keeps it bright for hours", Go(7200, 0) == Shade.Bright); film = false; Check("and for 5 minutes after it", Go(295, 0) == Shade.Bright); at += 10; said.Clear();
                Check("dims after 5 minutes", Go(4, 0) == Shade.Dim && said[^1].Level == 30 && said.Zip(said.Skip(1)).All(x => x.Second.Level < x.First.Level)); Check($"softly: {said.Count} steps in {said[^1].At - said[0].At:0.00} s", said.Count > 10 && said[^1].At - said[0].At is > 2.5 and < 3.2); pc = 0; Check("and is back at once", Go(1, 0) == Shade.Bright && said[^1].Level == 100 && said[^1].At - said[0].At < .15);
                r.Screens(true, at); Check("off with the PC's screens", Go(1, 0) == Shade.Dark && said[^1].Level == 255); double touch = at; Check("a touch lights it for a minute", Go(59, touch) == Shade.Bright && Go(3, touch) == Shade.Dark); r.Screens(false, at); Check("on with the screens", Go(1, 0) == Shade.Bright); r.Night(true, at); Check("Good night is dark even over a video", Go(1, 0, true) == Shade.Dark); r.Night(false, at); Check("Good morning", Go(1, 0) == Shade.Bright); r.Night(true, at); Go(1, 0); kept = false; Check("LumaGuard gone in the night: not dark for ever", Go(1, 0) == Shade.Bright); kept = true;
                g.RestWhenAway = false; g.DimAfterMinutes = 0; pc = 9999; r.Night(true, at); Check("nothing when switched off", Go(1, 0) == Shade.Bright); g.RestWhenAway = true; g.DimAfterMinutes = 5; pc = 0; r.Night(false, at); Go(1, 0);
                g.DimWhileInUse = true; touch = at; Check("while the PC is in use: bright for as long as the deck was just used", Go(299, touch) == Shade.Bright); Check("then the screen dims, the lights do not", Go(5, touch) == Shade.Dim && said[^1].Level == 30 && !r.Away && r.Lights == 1); Check("a touch of the deck brings it back", Go(1, at) == Shade.Bright); Check("a video on the PC does too", Go(301, touch) == Shade.Dim && Film(true) == Shade.Bright && Film(false) == Shade.Bright); pc = 400; at += 400; Check("nobody at the PC either: the lights follow", Go(5, touch) == Shade.Dim && r.Away && r.Lights < .5); g.DimWhileInUse = false; pc = 0; Go(1, at); said.Clear(); Shade Film(bool on) { film = on; return Go(1.2, touch); }
                // the engine: pages, pictures and lights go along
                await Task.Delay(500); var pageWas = engine.Page; engine.Night(true); await Task.Delay(1500); int f0 = d.Frames; engine.Redraw(); await Task.Delay(1500); Check("in the dark no pictures at all", engine.Shade == Shade.Dark && d.Frames == f0 && d.Level == 255); engine.Night(false); await Task.Delay(800); Check("in the morning the screen saver is there", engine.Shade == Shade.Bright && engine.Page.Name == "Clock" && d.Frames > f0 && d.Level == 100); await Tap(400, 200); await Task.Delay(300); Check("and a touch brings the page back", engine.Page == pageWas);
                engine.Night(true); await Task.Delay(1000); await Tap(400, 200); await Task.Delay(800); Check("the first touch only wakes it", engine.Shade == Shade.Bright && engine.Page == pageWas); engine.Night(false); await Task.Delay(300);
                async Task<int> Pictures() { int n = d.Frames; for (int i = 0; i < 60; i++) { engine.Toast("Picture " + i, .5); await Task.Delay(33); } return d.Frames - n; } int busy = await Pictures(); engine.Forget(400); pc = 400; await Task.Delay(3700); bool dim = engine.Shade == Shade.Dim && d.Level == 30; int calm = await Pictures(); Check($"dimmed it draws less: {calm} instead of {busy} pictures", dim && calm <= 10 && busy >= 35); pc = 0; await Task.Delay(600); Check("and is back with the mouse", engine.Shade == Shade.Bright && d.Level == 100);
                {   // weather without a city: where the PC is
                    string city = g.City; g.City = ""; HubData.Here = () => Task.FromResult<(double, double)?>((51.5, -.1)); using (var h = new HubData()) { for (int i = 0; i < 80 && h.Sky is null; i++) await Task.Delay(100); Check("weather for where the PC is", h.Sky is { Now: > -40 and < 50 } && h.WeatherNote == ""); }
                    HubData.Here = () => Task.FromResult<(double, double)?>(null); using (var h = new HubData()) { for (int i = 0; i < 30 && h.WeatherNote == ""; i++) await Task.Delay(100); Check("location not allowed: a hint, no weather", h.Sky is null && h.WeatherNote.Contains("location")); } g.City = city;
                }
                // the screen saver: a sky for every kind of weather, then coming and going
                engine.Post(() => data.Wanted = true); for (int i = 0; i < 100 && (data.Watch.Count == 0 || data.News.Count == 0); i++) await Task.Delay(100); data.Sky = new(-2.4, 2, true, 1, -6, 60); pc = 0; await Task.Delay(300); if (engine.Page.Name == "Clock") { await Tap(300, 100); await Task.Delay(300); } var page0 = engine.Page; engine.Forget(400); pc = 400; await Task.Delay(1500); Save("saver"); Check("screen saver with the dimming", engine.Page.Name == "Clock" && engine.Shade == Shade.Dim); pc = 0; await Task.Delay(700); Check("the mouse brightens it, the screen saver stays", engine.Page.Name == "Clock" && engine.Shade == Shade.Bright); d.Raise(new KnobTurned(1, 0)); await Task.Delay(300); Check("a knob leaves it too", engine.Page.Name == "Clock"); await Tap(300, 100); await Task.Delay(300); Check("a touch brings the page back", engine.Page == page0);
                engine.Forget(70); await Task.Delay(1300); Check("after a minute without a touch it comes back, although the PC is in use", engine.Page.Name == "Clock" && engine.Shade == Shade.Bright); await Tap(300, 100); await Task.Delay(300); await Tap(760, 28); await Task.Delay(500); Save("saver-asked"); Check("a tap on the clock opens it", engine.Page.Name == "Clock"); await Tap(120, 436); await Task.Delay(300); Save("timers"); await Tap(690, 430); await Task.Delay(300); Check("timers from there, and back", engine.Page == page0);
                engine.Forget(30); await Task.Delay(500); Check("and it stays for a while", engine.Page == page0); g.DimAfterMinutes = 0; engine.Post(engine.OpenLights); await Task.Delay(300); engine.Forget(400); pc = 400; await Task.Delay(700); g.DimAfterMinutes = 5; engine.Wake(); await Task.Delay(900); Check("not over an open settings page", engine.Page.Name == "Lights" && engine.Shade == Shade.Dim); pc = 0; engine.Post(engine.Back); await Task.Delay(600);
                using (var sheet = SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(800, 480))) { sheet.Canvas.Clear(Draw.Bg); int[] codes = [0, 1, 2, 3, 45, 51, 61, 65, 73, 80, 85, 95]; for (int i = 0; i < 24; i++) { float x = 66 + i % 6 * 133, y = 56 + i / 6 * 120; WeatherArt.Draw(sheet.Canvas, codes[i % 12], i < 12, x, y, 40); sheet.Canvas.Label(WeatherArt.Name(codes[i % 12], i < 12), x, y + 60, 14, Draw.Text, false, SkiaSharp.SKTextAlign.Center); } using var im = sheet.Snapshot(); using var enc = im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90); File.WriteAllBytes(Path.Combine(dir, "skies.png"), enc.ToArray()); }
                {   // cleaning: nothing does anything for 20 seconds
                    engine.Post(engine.OpenDisplay); await Task.Delay(300); Save("display"); await Tap(680, 424); await Task.Delay(400); Save("clean"); bool opened = engine.Page.Name == "Clean" && engine.CleanLeft is > 18 and <= 20; var vol = engine.Audio.State.Master?.Volume; engine.Audio.Pretend(engine.Audio.State);
                    for (int i = 0; i < 4; i++) { d.Raise(new ButtonPressed(i)); await Task.Delay(30); d.Raise(new ButtonReleased(i)); d.Raise(new KnobTurned(i, 2)); await Tap(100 + i * 180, 100 + i * 100); } await Hold(400, 300); await Task.Delay(300); Check("cleaning: touch, buttons and knobs do nothing", opened && engine.Page.Name == "Clean");
                    for (int i = 0; i < 230 && engine.Page.Name == "Clean"; i++) await Task.Delay(100); Check($"after 20 seconds it is back at Display", engine.Page.Name == "Lights" && engine.CleanLeft == 0); Lift(756, 40); await Task.Delay(200); Check("lifting the cloth does nothing", engine.Page.Name == "Lights"); await Tap(756, 40); await Task.Delay(300); Check("then touch works again", engine.Page.Name != "Lights");
                }
                engine.Post(engine.OpenClock); await Task.Delay(1500); int same = d.Frames; for (int i = 0; i < 20; i++) { engine.Redraw(); await Task.Delay(50); } Check($"the same picture is not sent again ({d.Frames - same})", d.Frames - same <= 2); return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "soak")
            {   // Leaks and cost: every page many times over, then what each one costs while nothing is touched. Nothing is tapped, so nothing on the PC changes.
                using var me = System.Diagnostics.Process.GetCurrentProcess(); static void Check(string what, bool ok) => Log.Write($"SOAKTEST {(ok ? "PASS" : "FAIL")} {what}");
                (int Handles, double MB) Look() { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); me.Refresh(); return (me.HandleCount, me.PrivateMemorySize64 / 1048576.0); }
                async Task Round(double seconds) { var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; w.Elapsed.TotalSeconds < seconds; i++) { int at = i % engine.Tabs; engine.Post(() => engine.Go(at)); await Task.Delay(60); } }
                Config.Current.IdleClockMinutes = 0; await Round(8); var a = Look(); int f0 = d.Frames; await Round(15); var b = Look(); Check($"no leak: {a.Handles} to {b.Handles} handles, {a.MB:0} to {b.MB:0} MB in {d.Frames - f0} pictures", b.Handles - a.Handles < 25 && b.MB - a.MB < 12 && Engine.Faults == 0);
                for (int i = 0; i < engine.Tabs; i++)
                {
                    int at = i; engine.Post(() => engine.Go(at)); await Task.Delay(900); me.Refresh(); var c = me.TotalProcessorTime; int f = d.Frames; await Task.Delay(2500); me.Refresh(); double load = (me.TotalProcessorTime - c).TotalSeconds / 2.5 * 100;
                    Check($"{engine.Page.Name} at rest: {load:0.0}% of a core, {(d.Frames - f) / 2.5:0.0} pictures a second", load < 6);
                }
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "knobs")
            {   // Which app is on which knob: first the rules, then the mixer with made-up apps. No sound of this PC is touched.
                static void Check(string what, bool ok) => Log.Write($"KNOBTEST {(ok ? "PASS" : "FAIL")} {what}"); const long minute = 60000;
                static KnobPlan.Heard A(string key, bool on = false, long idle = minute, bool game = false) => new(key, on, on ? 0 : idle, game);
                static void Is(string what, List<string> got, string want) => Check($"{what}: {string.Join(",", got)}", string.Join(",", got) == want);
                string[] none = ["", "", "game", ""], mine = ["chrome", "discord", "game", ""];
                Is("nothing pinned", KnobPlan.Line([A("a"), A("b"), A("c")], none), "a,b,c"); Is("nothing runs", KnobPlan.Line([], none), "");
                Is("pinned apps wait on their knobs", KnobPlan.Line([], mine), "chrome,discord"); Is("others come after them", KnobPlan.Line([A("spotify", true), A("discord")], mine), "chrome,discord,spotify");
                Is("a game takes knob 5", KnobPlan.Line([A("spotify", true), A("vlc", true), A("chrome"), A("fallout", true, 0, true)], mine), "chrome,discord,fallout,spotify,vlc"); Is("also alone", KnobPlan.Line([A("fallout", true, 0, true)], none), ",,fallout");
                Is("the game that plays, not one in the background", KnobPlan.Line([A("old", false, 5, true), A("new", true, 0, true)], mine), "chrome,discord,new,old"); Is("two that play: no swapping about", KnobPlan.Line([A("one", true, 0, true), A("two", true, 0, true)], mine, "two"), "chrome,discord,two,one");
                Is("a sound replaces a silent app", KnobPlan.Line([A("a"), A("b", false, 2 * minute), A("c", true)], mine), "chrome,discord,a,c,b"); Is("but not one that just stopped", KnobPlan.Line([A("a", true), A("b", false, 5000), A("c", true)], mine), "chrome,discord,a,b,c");
                Is("Windows' own sounds stay behind", KnobPlan.Line([A(KnobPlan.System, true), A("a"), A("b"), A("c")], mine), "chrome,discord,a,b,c,system sounds"); Is("a pinned game keeps its knob", KnobPlan.Line([A("g", true, 0, true), A("a")], ["", "g", "game", ""]), "a,g");
                Is("pin", KnobPlan.Move(none, "chrome", 0), "chrome,,game,"); Is("change places", KnobPlan.Move(mine, "discord", 0), "discord,chrome,game,"); Is("unpin", KnobPlan.Move(["a", "", "b", ""], "b", -1), "a,,game,"); Is("move away from a taken knob", KnobPlan.Move(mine, "new", 1), "chrome,new,game,");
                Check("games by folder", Games.Is(@"X:\Steam\steamapps\common\Some Game\game.exe") && Games.Is(@"X:\XboxGames\Some Game\Content\game.exe") && !Games.Is(@"X:\Steam\steamapps\common\wallpaper_engine\wallpaper64.exe") && !Games.Is(@"C:\Windows\explorer.exe") && !Games.Is(null));

                Channel C(string key, string name, uint colour, bool on = true, bool here = true) => new(key, name, null, new SkiaSharp.SKColor(colour), .6f, false, 0, on) { Here = here }; Config.Current.KnobApps = [.. mine]; engine.Post(() => engine.Go(0));
                void Stage(int stay, params Channel[] apps) => engine.Audio.Pretend(new AudioState(C("mic", "Mic", 0xFFE86A6A), C("master", "Master", 0xFFF2EEE6), apps, [], []) { Fixed = stay });
                Channel chrome1 = C("chrome", "Google Chrome", 0xFF6AE88A), discord = C("discord", "Discord", 0xFF7A8AF0, false, false); Stage(2, chrome1, discord, C("game", "Some Game", 0xFFE8C46A), C("spotify", "Spotify", 0xFF5AD87A), C("vlc", "VLC", 0xFFE89A4A), C("zoom", "Zoom", 0xFF5A9AE8));
                string On(int knob) => engine.ChannelFor(knob - 1)?.Key ?? "-"; string All() => string.Join(" ", Enumerable.Range(1, 6).Select(On)); await Task.Delay(500); Save("1-mixer"); Check("knobs: " + All(), All() == "mic master chrome - game spotify"); Check("they stand where the volumes are: " + string.Join(" ", d.Knobs), d.Knobs.SequenceEqual([15, 15, 15, -1, 15, 15]));
                for (int i = 0; i <= 8; i++) { d.Raise(new TouchEvent(i == 0 ? TouchPhase.Down : TouchPhase.Move, 740 - i * 18, 300)); await Task.Delay(25); } d.Raise(new TouchEvent(TouchPhase.Up, 596, 300)); await Task.Delay(600); Save("2-scrolled"); Check("pinned ones stay while the rest slides: " + All(), All().StartsWith("mic master chrome - ") && All() != "mic master chrome - game spotify");
                engine.Post(() => engine.Go(2)); await Task.Delay(400); Check("back on their knobs on another page: " + All(), All() == "mic master chrome - game spotify"); d.Raise(new KnobTurned(3, 1)); await Task.Delay(300); Save("3-waiting"); engine.Post(() => engine.Go(0)); await Task.Delay(300);
                await Tap(734, 90); await Task.Delay(300); Save("4-pin"); await Tap(720, 240); await Task.Delay(300); Check("pinned from the deck", string.Join(",", Config.Current.KnobApps) == "chrome,discord,game,spotify"); Save("5-pinned");
                await Tap(467, 90); await Task.Delay(300); Save("6-away"); await Tap(500, 366); await Task.Delay(300); Check("an app that is closed can be unpinned", string.Join(",", Config.Current.KnobApps) == "chrome,,game,spotify"); return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "lights")
            {   // The lights without a deck: a stand-in that does with the orders what the deck does, one at a time and 11 ms for each
                await Task.Yield(); static void Check(string what, bool ok) => Log.Write($"LIGHTTEST {(ok ? "PASS" : "FAIL")} {what}"); Config g;
                var show = new LightShow(); double t0 = 0; int sent = 0, waveOrders = 0; g = new Config { LightStrip = "Wave", ButtonLights = "Page", RingLights = "Steady", LightSpeed = 6 };
                var lamp = new SKColor[96]; var mode = new byte[96]; var spot = new (byte Id, SKColor C)[96]; var baseOf = new SKColor[6]; int turnedTo = 50, offset = 0; byte[]? held = null; double lose = 0, late = 0; var dice = new Random(7); bool runs = true; int count = 32, pace = 5, ticks = 0; double tick = 0; for (int i = 0; i < 96; i++) spot[i] = ((byte)(95 - i), SKColors.Pink); // as if something else had used it before
                byte[] block = [.. Enumerable.Range(0, 32).Select(Protocol.StripLight), .. Enumerable.Range(0, 60).Select(n => Protocol.RingLight(n / 10, n % 10)), 0x3C, 0x3D, 0x3E, 0x3F];
                void Order(byte[] f)
                {
                    sent++; tick = t0 + .05; var o = f[5..15]; var c = new SKColor(o[3], o[4], o[5]);
                    if (f[3] == 0xE0) { waveOrders++; runs = (o[1] & 0x1C) == 4; count = o[3]; pace = o[4]; c = new(o[7], o[8], o[9]); if (o[5] != turnedTo) turnedTo = o[5]; else spot[o[5]] = (o[6], c); var x = spot[o[5]]; held = [(byte)(o[0] & 0x7F), .. o[1..6], x.Id, x.C.Red, x.C.Green, x.C.Blue]; return; } held = o;
                    if (o[0] == 0) { lamp[o[1]] = c; mode[o[1]] = o[8]; } else if (o[0] == 2) for (int i = 0; i < o[2]; i++) { lamp[block[o[1] + i]] = c; mode[block[o[1] + i]] = o[8]; }
                    else for (int r = o[1] == 0xC0 ? 0 : o[1], end = o[1] == 0xC0 ? 6 : r + 1; r < end; r++) { baseOf[r] = c; for (int i = 0; i < 10; i++) { lamp[Protocol.RingLight(r, i)] = i < o[2] ? c : SKColors.Black; mode[Protocol.RingLight(r, i)] = 0x1F; } }
                }
                void Click(int ring, float level = 1, bool turn = true) { for (int i = 0; i < 10; i++) lamp[Protocol.RingLight(ring, i)] = i < level * 10 - .001 ? baseOf[ring] : SKColors.Black; show.Turned(ring, t0, turn); } var bad = new List<string>(); Func<string?>? watch = null;
                int Run(double seconds, Func<LightWish> w)
                {
                    int before = sent; double due = t0; for (double end = t0 + seconds; t0 < end; t0 += .011)
                    {
                        if (t0 >= due) { show.Update(w() with { Time = t0 }, g, new(0xFF, 0x80, 0x10)); due = t0 + (show.Animated ? show.Every : .052) + dice.NextDouble() * late; } if (late > 0 && dice.Next(8) == 0) { } else if (show.Next(t0, held) is { } o) { held = null; bool lost = dice.NextDouble() < lose; if (!lost || dice.Next(2) == 0) Order(o); if (lost) held = null; }
                        if (t0 >= tick) { tick = Math.Max(tick, t0 - .011) + .05; if (++ticks >= 11 - pace) ticks = 0; if (ticks == 0 && runs) { for (int i = 0; i < count; i++) { lamp[spot[i].Id] = spot[(i + offset) % count].C; mode[spot[i].Id] = 0x1F; } offset = (offset + 1) % 256; } } if (watch?.Invoke() is { } wrong) bad.Add(wrong);
                    }
                    return sent - before;
                }
                LightWish W(bool muted = false, float sound = 0, int page = 0, Dial?[]? dials = null, bool flash = false) => new(page, muted, flash, 0, sound, (true, null, 0, 5), null, dials); var amber = new SKColor(0xFF, 0x80, 0x10);
                SKColor[] Ring(int r) => [.. Enumerable.Range(0, 10).Select(k => lamp[Protocol.RingLight(r, k)])]; SKColor[] StripNow() => [.. Enumerable.Range(0, 32).Select(i => lamp[Protocol.StripLight(i)])]; SKColor Button(int i) => lamp[Protocol.ButtonLight(i)]; bool All(IEnumerable<SKColor> x, SKColor c) => x.All(y => y == c);
                static bool Rainbow(SKColor[] x) { if (x.Distinct().Count() < x.Length - 1) return false; var h = x.Select(c => { c.ToHsv(out float a, out _, out _); return a; }).ToArray(); double sum = 0; bool up = true, down = true; for (int i = 0; i < h.Length; i++) { double d = ((h[(i + 1) % h.Length] - h[i]) % 360 + 360) % 360; if (d is > 100 and < 260) return false; if (d < 180) down &= d < 1; else up = false; sum += d < 180 ? d : d - 360; } return (up || down) && Math.Abs(Math.Abs(sum) - 360) < 1; } // once round all colours, smoothly
                void Watch(string what, Func<bool> right, Action act) { bad.Clear(); watch = () => right() ? null : $"{t0:0.00}"; act(); watch = null; Check(bad.Count == 0 ? what : $"{what}: wrong at {string.Join(" ", bad.Take(5))} ({bad.Count})", bad.Count == 0); }

                int all = Run(3.5, () => W()); Check($"strip waves, rings steady, buttons show the page ({all} orders)", Rainbow(StripNow()) && Enumerable.Range(0, 6).All(r => All(Ring(r), amber)) && Button(0) == amber && Button(1).Red is > 20 and < 40); Run(3, () => W()); Check("then silence, the deck does it by itself", Run(2, () => W()) == 0 && !show.Animated && Rainbow(StripNow()));
                Check("page change touches two buttons", Run(.5, () => W(page: 1)) == 2 && Button(1) == amber);
                g.ButtonLights = g.RingLights = "Wave"; int load = Run(4, () => W()); Check($"a whole rainbow in every dial, all along the strip and over the buttons ({load} orders)", Enumerable.Range(0, 6).All(r => Rainbow(Ring(r))) && Rainbow(StripNow()) && Enumerable.Range(0, 4).Select(Button).Distinct().Count() == 4);
                foreach (int speed in new[] { 1, 6, 10 })
                {   // over one whole turn every light must see every colour, and never stand still
                    g.LightSpeed = speed; Run(.3, () => W()); var seen = Enumerable.Range(0, 96).Select(_ => new HashSet<SKColor>()).ToArray(); double turn = 32 * (11 - speed) * .05; int still = 0, checks = 0; int n0 = sent;
                    watch = () => { for (int i = 0; i < 96; i++) seen[i].Add(lamp[i]); return null; }; for (double end = t0 + turn + .5; t0 < end;) { var was = lamp.ToArray(); Run((11 - speed) * .05 + .02, () => W()); checks += 96; still += Enumerable.Range(0, 96).Count(i => lamp[i] == was[i]); } watch = null;
                    Check($"speed {speed}: once round in {turn:0.0} s, {seen.Min(x => x.Count)} colours for each light, {still} of {checks} stood still", seen.All(x => x.Count >= 30) && still == 0 && sent == n0 && Enumerable.Range(0, 6).All(r => Rainbow(Ring(r))));
                }
                g.LightSpeed = 6; Run(.3, () => W());
                var dials = new Dial?[6]; dials[3] = new(.4f, false, SKColors.Lime); bool Shows(int r, int lit) => All(Ring(r).Take(lit), SKColors.Lime) && All(Ring(r).Skip(lit), SKColors.Black); Click(3, .4f); int took = 0; for (; took < 9 && !Shows(3, 4); took++) Run(.01, () => W(dials: dials)); Check($"a turned knob shows where it stands after {took} orders", took <= 3);
                Watch("and nothing paints over it, while the strip goes on", () => Shows(3, 4) && Rainbow(StripNow()), () => Run(2, () => W(dials: dials))); Check("the others wave along", Enumerable.Range(0, 6).Where(r => r != 3).All(r => Rainbow(Ring(r))) && count == 96);
                int off = 0, sentFast = 0; for (int i = 0; i < 40; i++) { float v = Math.Abs(20 - i) / 20f; dials[3] = new(v, false, SKColors.Lime); Click(3, v); if (!Shows(3, (int)Math.Ceiling(v * 10 - .001))) off++; sentFast += Run(.03, () => W(dials: dials)); if (!Shows(3, (int)Math.Ceiling(v * 10 - .001))) off++; } Check($"turned fast: right at every click, {sentFast} orders", off == 0 && sentFast == 0);
                dials[3] = new(0, false, SKColors.Lime); Click(3, 0); Run(.3, () => W(dials: dials)); bool none = All(Ring(3), SKColors.Black); dials[3] = new(.05f, false, SKColors.Lime); Click(3, .05f); Run(.3, () => W(dials: dials)); bool one = Shows(3, 1); dials[3] = new(1, true, SKColors.Lime); Click(3, 1, false); Run(.3, () => W(dials: dials)); Check("nothing at zero, one light at the first step, red when muted", none && one && All(Ring(3), SKColors.Red));
                dials[0] = new(.5f, false, SKColors.Lime); Click(0, .5f); Run(1, () => W(dials: dials)); Check("two knobs at once", Shows(0, 5) && All(Ring(3), SKColors.Red) && Rainbow(Ring(1))); int back = Run(1.5, () => W()); Check($"let go, both wave again ({back} orders)", Enumerable.Range(0, 6).All(r => Rainbow(Ring(r)))); Check("and silence", Run(1, () => W()) == 0);
                Run(.1, () => W(muted: true)); Watch("muted: the strip is red at once and stays red", () => All(StripNow(), SKColors.Red), () => Run(2, () => W(muted: true))); Check("the dials wave on meanwhile", Enumerable.Range(0, 6).All(r => Rainbow(Ring(r)))); dials = new Dial?[6]; dials[2] = new(.7f, false, SKColors.Lime); Click(2, .7f); Run(.1, () => W(muted: true, dials: dials)); Watch("and a knob still works", () => Shows(2, 7) && All(StripNow(), SKColors.Red), () => Run(1, () => W(muted: true, dials: dials)));
                Run(2, () => W()); Check("unmuted: the strip waves again", Rainbow(StripNow()) && Enumerable.Range(0, 6).All(r => Rainbow(Ring(r)))); g.RedWhenMuted = false; Check("no red when switched off", Run(.5, () => W(muted: true)) == 0); Run(.2, () => W(flash: true)); Check("a timer blinks", StripNow().All(c => c == amber) && Enumerable.Range(0, 32).All(i => mode[Protocol.StripLight(i)] == 0x0F));
                g.LightStrip = "Pulse"; Run(3, () => W()); Check("a pulsing strip next to waving dials", StripNow().All(c => c == amber) && Enumerable.Range(0, 32).All(i => mode[Protocol.StripLight(i)] == 0x17) && Rainbow(Ring(5))); g.LightStrip = "Leave as is"; Check("left as it is", Run(1, () => W()) <= 1 && StripNow().All(c => c == amber));
                g.LightStrip = "Off"; g.RingLights = "Off"; Run(3, () => W()); Check("waving buttons alone", Enumerable.Range(0, 4).Select(Button).Distinct().Count() == 4 && All(StripNow(), SKColors.Black) && Enumerable.Range(0, 6).All(r => All(Ring(r), SKColors.Black)));
                g.LightStrip = g.RingLights = "Wave"; g.LightBrightness = 40; Run(4, () => W()); Check("dimmed", lamp.All(c => c.Red + c.Green + c.Blue is > 95 and < 106) && Rainbow(Ring(4))); g.LightBrightness = 100;
                Array.Fill(spot, ((byte)7, SKColors.Pink)); Array.Clear(lamp); turnedTo = 9; show.Reset(); Run(4.5, () => W()); Check("after a reconnect everything comes back", Enumerable.Range(0, 6).All(r => Rainbow(Ring(r))) && Rainbow(StripNow()));
                g.RingLights = "Snake"; foreach (int speed in new[] { 1, 6, 10 })
                {   // one path through everything: at each step every light must take over what the one before it showed
                    g.LightSpeed = speed; Run(4.5, () => W()); byte[] path = [.. Enumerable.Range(0, 60).Select(n => Protocol.RingLight(n / 10, n % 10)), Protocol.ButtonLight(0), Protocol.ButtonLight(1), Protocol.ButtonLight(3), Protocol.ButtonLight(2), .. Enumerable.Range(0, 32).Select(i => Protocol.StripLight(31 - i))];
                    int steps = 0, wrong = 0, idle = sent; var was = path.Select(l => lamp[l]).ToArray(); int seenAt = offset; watch = () => { if (offset == seenAt) return null; seenAt = offset; var now = path.Select(l => lamp[l]).ToArray(); steps++; for (int i = 0; i < 96; i++) if (now[(i + 1) % 96] != was[i]) wrong++; was = now; return null; }; Run(20, () => W()); watch = null;
                    Check($"snake at speed {speed}: {steps} steps in 20 s from knob to knob, {wrong} lights out of line, nothing sent", steps >= 75 && wrong == 0 && sent == idle && path.Distinct().Count() == 96 && was.All(c => c.Red + c.Green + c.Blue > 45) && was.Count(c => c.Red + c.Green + c.Blue > 200) >= 24);
                }
                g.LightSpeed = 6; bool Whole() => spot.Select(x => x.Id).Distinct().Count() == 96; lose = .1; g.RingLights = "Wave"; Run(8, () => W()); g.RingLights = "Snake"; Run(8, () => W()); lose = 0; Run(4, () => W()); Check("one order in ten lost: still no light left standing", Whole() && Run(1, () => W()) == 0);
                spot[77] = (21, SKColors.Teal); show.Reset(); Run(4, () => W()); Check("a wrong place on the deck is found and mended", Whole() && spot[77].C != SKColors.Teal && Run(1, () => W()) == 0);
                dials = new Dial?[6]; dials[4] = new(.6f, false, SKColors.Lime); Click(4, .6f); Run(.1, () => W(dials: dials)); Watch("a turned knob keeps its volume while the snake passes", () => Shows(4, 6), () => Run(2, () => W(dials: dials))); Run(2, () => W()); Check("then joins again", !Shows(4, 6) && Run(1, () => W()) == 0);
                {   // turned to and fro in the rhythm of a real hand: the ring changes over once, holds, and changes back once
                    g.LightSpeed = 3; Run(4, () => W()); double[] hand = [.05, .04, .08, .07, .06, .26, .12, .12, .06, .06, .04, .05, .08, .38, .05, .08, .05, .08, .07, .22, .25, .11, .39, .25, .09, .44, .07, .04]; bool ran = true; int flips = 0, dead = 0, step = 12, begun = sent; bool shown = true; double begin = t0, stood = t0, longestStill = 0; int place = offset;
                    dials = new Dial?[6]; watch = () => { ran &= runs; if (offset != place) { place = offset; stood = t0; } longestStill = Math.Max(longestStill, t0 - stood); bool now = Shows(4, (step + 1) / 2) || t0 - begin < .035; if (now != shown) { shown = now; flips++; } dead += Enumerable.Range(0, 6).Where(r => r != 4).Count(r => Ring(r).Any(c => c.Red + c.Green + c.Blue < 40)); return null; };
                    foreach (double gap in hand) { step = step < 19 ? step + 1 : 6; dials[4] = new(step / 20f, false, SKColors.Lime); Click(4, step / 20f); Run(gap, () => W(dials: dials)); } Run(1, () => W(dials: dials)); int busyWith = sent - begun; watch = null; int rejoin = Run(2, () => W());
                    Check($"turned by hand next to the snake: {flips} flips, the wave never stops, the others stay lit ({dead}), still for at most {longestStill:0.00} s, {busyWith} orders, {rejoin} to join again", flips == 0 && ran && runs && dead == 0 && !Shows(4, (step + 1) / 2) && busyWith < 40 && Run(1, () => W()) == 0);
                    g.LightSpeed = 6; Run(3, () => W());
                }
                g.RedWhenMuted = true; Run(.1, () => W(muted: true)); Watch("muted strip stays red next to the snake", () => All(StripNow(), SKColors.Red), () => Run(2, () => W(muted: true))); Run(2, () => W());
                g.RedWhenMuted = false; foreach (int speed in new[] { 1, 5, 7, 10 })
                {   // on the real deck every order next to the snake could cost it a step, so there are none, and each step comes on time
                    g.LightSpeed = speed; g.ButtonLights = "Harmony"; Run(4, () => W()); var gaps = new List<double>(); int was = offset; double from = t0; watch = () => { if (offset != was) { was = offset; gaps.Add(t0 - from); from = t0; } return null; }; int n = Run(20, () => W()); watch = null; gaps.RemoveAt(0);
                    Check($"speed {speed}: snake and buttons move with {n} orders, {gaps.Count} steps of {gaps.Min() * 1000:0} to {gaps.Max() * 1000:0} ms", n == 0 && !show.Animated && gaps.Count >= 75 && gaps.Max() - gaps.Min() < .025);
                }
                g.LightSpeed = 5; var hues = Enumerable.Range(0, 4).Select(_ => new HashSet<SKColor>()).ToArray(); int near = 999, jump = 0, sentThen = sent; double longest = 0; var moved = new double[4]; var wasB = new SKColor[4]; void Fresh() { near = 999; jump = 0; longest = 0; sentThen = sent; foreach (var h in hues) h.Clear(); Array.Fill(moved, t0); wasB = [.. Enumerable.Range(0, 4).Select(Button)]; } Fresh();
                static int Far(SKColor a, SKColor b) => Math.Abs(a.Red - b.Red) + Math.Abs(a.Green - b.Green) + Math.Abs(a.Blue - b.Blue);
                watch = () => { var bs = Enumerable.Range(0, 4).Select(Button).ToArray(); for (int i = 0; i < 4; i++) { hues[i].Add(bs[i]); int far = Far(bs[i], wasB[i]); jump = Math.Max(jump, far); if (far > 0) { longest = Math.Max(longest, t0 - moved[i]); moved[i] = t0; } foreach (var (a, b) in new[] { (0, 1), (1, 3), (3, 2), (2, 0) }) near = Math.Min(near, Far(bs[a], bs[b])); } wasB = bs; return null; }; Run(20, () => W());
                Check($"buttons in the snake: {hues.Min(h => h.Count)} colours each, neighbours at least {near} apart, still for at most {longest:0.00} s", hues.All(h => h.Count == 32) && near >= 80 && longest < .25);
                g.RingLights = g.LightStrip = "Steady"; var look = watch; watch = null; Run(4, () => W()); Fresh(); watch = look; Run(60, () => W()); watch = null;
                Check($"harmony: {hues.Min(h => h.Count)} colours on each button in a minute, neighbours at least {near} apart, steps of at most {jump}, still for at most {longest:0.00} s, {(sent - sentThen) / 60} orders a second", hues.All(h => h.Count >= 130) /* once round the whole wheel in 11.2 s */ && near >= 150 && jump <= 60 && longest < .25 && (sent - sentThen) / 60 <= 52 && show.Animated); g.LightSpeed = 6; g.RingLights = "Snake"; g.LightStrip = "Wave"; Run(4, () => W());
                Check("and they join the snake again", Enumerable.Range(0, 60).All(k => lamp[k] != SKColors.Black) && StripNow().Distinct().Count() > 20 && Enumerable.Range(0, 4).All(b => spot.Count(x => x.Id == Protocol.ButtonLight(b)) == 1)); g.ButtonLights = "Wave"; Run(3, () => W());
                g.RingLights = "Drift"; show.Reset(); Run(8, () => W()); Check("moving rings do not keep the strip waiting", Rainbow(StripNow())); var then = Enumerable.Range(0, 6).Select(Ring).ToArray(); int rate = Run(2, () => W()); Check($"drift: every ring changes, {rate / 2} orders a second", Enumerable.Range(0, 6).All(r => Ring(r)[0] != then[r][0]) && rate is > 70 and < 130);
                g.RingLights = "Ripple"; g.ButtonLights = "Page"; Run(3, () => W()); Check("ripple: each light fades by itself, then silence", Run(2, () => W()) == 0 && !show.Animated && Enumerable.Range(0, 60).All(k => mode[k] == 0x17 && lamp[k] == amber) && Rainbow(StripNow())); Click(1); Run(.5, () => W()); Check("also after a click", Enumerable.Range(0, 60).All(k => mode[k] == 0x17 && lamp[k] == amber)); g.RingLights = "Steady"; Check("one order takes all rings back", Run(1, () => W()) == 1);
                g.LightStrip = "Music"; g.ButtonLights = g.RingLights = "Music"; Run(1, () => W()); int quiet = StripNow()[0].Red; int busy = Run(1, () => W(sound: 1)); Check($"music: {quiet} to {StripNow()[0].Red}", show.Listens && quiet < 40 && StripNow()[0].Red > 240 && Ring(5)[9].Red > 240 && Button(3).Red > 240); g.LightStrip = g.ButtonLights = g.RingLights = "Off"; Run(4, () => W()); Check("off is dark, and quiet", lamp.All(c => c == SKColors.Black) && Run(1, () => W()) == 0);
                foreach (var o in Protocol.LightsOff()) Order(o); Check("lights off stops the wave", !runs && lamp.All(c => c == SKColors.Black));
                return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "markets")
            {   // Trading hours and headline ages with made-up days, then the real pages.
                void Check(string what, bool ok) => Log.Write($"MARKETTEST {(ok ? "PASS" : "FAIL")} {what}"); int no = 0; async Task Shot(string n) { await Task.Delay(300); Save($"{++no:00}-{n}"); }
                var now = DateTimeOffset.Now; long T(double hours) => now.AddHours(hours).ToUnixTimeSeconds();
                Quote Made(string name, double opened, string kind = "EQUITY", bool ext = true, double trade = double.NaN, double drift = 1)
                {   // a stock whose trading day began this many hours ago; lines end now
                    double[] edge = [opened - 5.5, opened, opened + 6.5, opened + 10.5]; bool shift = opened > 0; var lines = new List<string>(); var times = new List<long>(); bool pre0 = shift && opened < 5.5; double back = shift && !pre0 ? -24 : 0; var r = new Random(name.Length); double v = 100;
                    for (double h = edge[ext ? 0 : 1] + back; h < Math.Min(0, edge[ext ? 3 : 2] + back); h += 1 / 12.0) { v += (r.NextDouble() - .5) * .5 + drift * .004; times.Add(T(h)); lines.Add(v.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
                    string Part(double a, double b) => $"{{\"start\":{T(a)},\"end\":{T(b)}}}"; string three = $"\"pre\":{Part(edge[0], edge[1])},\"regular\":{Part(edge[1], edge[2])},\"post\":{Part(edge[2], edge[3])}", old = $"\"pre\":[[{Part(edge[0] + back, edge[1] + back)}]],\"regular\":[[{Part(edge[1] + back, edge[2] + back)}]],\"post\":[[{Part(edge[2] + back, edge[3] + back)}]]";
                    double last = double.IsNaN(trade) ? Math.Min(0, edge[2] + back) : trade; int at = Math.Max(0, times.FindLastIndex(t => t <= T(last) && t < T(edge[2] + back)));
                    return Quote.Parse($"{{\"chart\":{{\"result\":[{{\"meta\":{{\"currency\":\"USD\",\"instrumentType\":\"{kind}\",\"hasPrePostMarketData\":{(ext ? "true" : "false")},\"regularMarketPrice\":{(pre0 ? "100" : lines[at])},\"regularMarketTime\":{T(last)},\"previousClose\":100,\"priceHint\":2,\"regularMarketDayLow\":98,\"regularMarketDayHigh\":103,\"fiftyTwoWeekLow\":60,\"fiftyTwoWeekHigh\":140,\"currentTradingPeriod\":{{{three}}},\"tradingPeriods\":{{{old}}}}},\"timestamp\":[{string.Join(',', times)}],\"indicators\":{{\"quote\":[{{\"close\":[null,{string.Join(',', lines.Skip(1))}]}}]}}}}]}}}}", name, name, now);
                }
                Quote open = Made("Trading", -3), after = Made("Evening", -8, drift: -1), pre = Made("Morning", 1.5), shut = Made("Night", 9), holiday = Made("Holiday", -3, trade: -27), index = Made("Index", -8, "INDEX", false), coin = Made("Coin", -3, "CRYPTOCURRENCY", false);
                Check("open", open.Phase(now) == Trading.Open && open.Extended is null && open.Words(now).StartsWith("Open until")); Check("after hours has its own price", after.Phase(now) == Trading.After && after.Extended is not null && after.ExtendedPart == Trading.After && after.Price != after.Extended);
                Check("before the opening", pre.Phase(now) == Trading.Pre && pre.ExtendedPart == Trading.Pre && pre.Price == 100 && pre.ExtendedPercent != 0 && pre.Words(now).StartsWith("Pre-market, opens")); Check("closed at night, still shows the last day: " + shut.Words(now), shut.Phase(now) == Trading.Closed && shut.Words(now).StartsWith("Closed, opens") && shut.Line.Any(p => p.Part == Trading.Open));
                Check("a holiday is closed", holiday.Phase(now) == Trading.Closed); Check("an index has no after hours", index.Phase(now) == Trading.Closed && index.Extended is null); Check("coins never close", coin.Phase(now) == Trading.Always); Check("and it closes by itself while the page is open", open.Phase(now.AddHours(4)) == Trading.After && open.Phase(now.AddHours(8)) == Trading.Closed);
                string Item(string t, double hours) => $"<item><title>{t} - Paper</title><link>https://www.example.co.uk/a</link><source>Paper</source><pubDate>{now.AddHours(-hours).ToUniversalTime():r}</pubDate></item>"; var feed = News.Parse(System.Xml.Linq.XDocument.Parse("<rss><channel>" + Item("Pinned for years", 13963) + Item("Old", 60) + Item("B", 3) + Item("A", .2) + Item("A", 5) + Item("C", 9) + Item("D", 20) + Item("E", 30) + "<item><title>No date</title></item></channel></rss>"), Topic.Top);
                Check("headlines: newest first, once, nothing old", string.Join("", News.Fresh(feed, now).Select(h => h.Title)) == "ABCDE" && feed[0].Source == "Paper"); Check("old ones only when there is nothing else", News.Fresh(feed.Where(h => h.Title is "Old" or "Pinned for years"), now) is [{ Title: "Old" }]);
                async Task Hub() { d.Raise(new ButtonPressed(2)); await Task.Delay(40); d.Raise(new ButtonReleased(2)); await Task.Delay(40); } await Hub(); for (int i = 0; i < 100 && (data.Watch.Count == 0 || data.News.Count == 0); i++) await Task.Delay(100); await Shot("hub");
                foreach (var q in data.Quotes) Log.Write($"  {q.Name}: {q.Text(q.Price)} {q.ChangePercent:0.00}% {q.Words(now)}, {q.Line.Length} points, last trade {(now.ToUnixTimeSeconds() - q.LastTrade) / 60} min ago, outside {q.Extended}"); foreach (var h in data.News.Take(6)) Log.Write($"  {NewsView.Ago(h.Published)} {h.Source} [{h.Topic}] {h.Title}"); Check($"{data.News.Count} real headlines, oldest {(now - data.News.Min(h => h.Published)).TotalHours:0} h, newest {(now - data.News[0].Published).TotalMinutes:0} min", data.News.Count > 20 && data.News.All(h => now - h.Published < TimeSpan.FromHours(37)));
                await Tap(400, 115); await Shot("stock"); await Hold(300, 260); await Shot("finger"); Lift(300, 260); foreach (var (x, n) in new[] { (240, "week"), (400, "month"), (560, "year"), (710, "years") }) { await Tap(x, 440); await Task.Delay(1200); await Shot(n); } await Tap(768, 84); await Tap(140, 120); await Shot("dollar"); await Tap(768, 84); await Tap(400, 430); await Shot("news"); await Tap(280, 84); await Shot("news-markets"); await Tap(450, 84); await Shot("news-stocks"); await Tap(756, 84);
                foreach (var (n, set) in new (string, Quote[])[] { ("evening", [after, index, coin, holiday]), ("morning", [pre, index, coin]), ("night", [shut, index, coin]) }) { data.Watch = set; engine.Redraw(); await Shot(n); await Tap(400, 115); await Shot(n + "-stock"); await Tap(768, 84); } return;
            }
            if (Environment.GetEnvironmentVariable("AX310_TEST") == "link") { web.Mute(); for (int i = 0; i < 25; i++) { await Task.Delay(1000); if (web.State is not null) break; } await Task.Delay(6000); Save("link"); File.WriteAllText(Path.Combine(dir, "link.txt"), $"{web.State}"); return; }
            await Task.Delay(1200); Save("1-mixer"); await Swipe(700, 250, 480, 250); Save("2-mid-swipe"); Lift(480, 250); await Task.Delay(700); Save("3-after-swipe");
            await Tap(200, 90); await Task.Delay(300); Save("4-outputs"); await Tap(675, 82); await Swipe(355, 200, 355, 250); Lift(355, 250); await Task.Delay(200); Save("4b-deck"); await Tap(770, 82);
            await Next(); await Task.Delay(3500); Save("5-hub"); await Tap(400, 125); await Task.Delay(1500); await Tap(560, 440); await Task.Delay(1500); Save("6-year");
            await Next(); await Next(); await Task.Delay(1500); Save("7-home"); await Tap(120, 160); await Task.Delay(700); Save("8-home-tapped"); await Tap(400, 360); await Task.Delay(300); Save("9-home-confirm");
            await Tap(400, 360); await Tap(480, 292); await Swipe(400, 160, 460, 160); Lift(460, 160); await Task.Delay(300); // unlock, warmer, brighter: checked in the stand-in's call log
            var w = Stopwatch.StartNew(); await Next(); bool there = false; while (!there && w.ElapsedMilliseconds < 3000) { await Task.Delay(5); using var i = SkiaSharp.SKBitmap.Decode(d.Last); there = i.GetPixel(Engine.TabMids[4], 50).Red > 150; }
            File.WriteAllText(Path.Combine(dir, "security.txt"), $"Home to Security: {w.ElapsedMilliseconds} ms, shown={there}"); Save("9z-security"); await Tap(200, 140); await Task.Delay(8000); Save("9z2-google"); await Tap(765, 30); await Tap(735, 440); await Task.Delay(5000); Save("9z3-site"); await Tap(706, 30); await Task.Delay(300); Save("9z4-bar"); await Tap(765, 30); await Next(); await Task.Delay(2600); Save("b-pc"); await Tap(700, 30); await Task.Delay(1500); Save("c-clock"); await Tap(70, 430); await Task.Delay(300); await Tap(330, 436); await Task.Delay(300); Save("d-lights");
        }
        finally { Application.Exit(); }
    }
}

/// Also the window Windows tells about shutting down. Ctrl+Alt+D: put what Chrome is playing, or the copied link, on the deck.
sealed class Hotkey : NativeWindow, IDisposable
{
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool RegisterHotKey(nint h, int id, uint mod, uint vk);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool UnregisterHotKey(nint h, int id);
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int RegisterWindowMessageW(string name);
    [System.Runtime.InteropServices.DllImport("user32", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern nint FindWindowW(string kind, string? title);
    [System.Runtime.InteropServices.DllImport("user32")] static extern nint SendMessageTimeoutW(nint h, int m, nint w, nint l, int flags, int ms, out nint result);
    [System.Runtime.InteropServices.DllImport("user32")] static extern nint RegisterPowerSettingNotification(nint h, in Guid setting, int flags);
    [System.Runtime.InteropServices.DllImport("user32")] static extern bool UnregisterPowerSettingNotification(nint h);
    static readonly int nightMessage = RegisterWindowMessageW("LumaGuard.Night"); static readonly Guid screenState = new("6fe69556-704a-47a0-8f24-c28d936fda47");
    readonly Action act; readonly Action<bool> ending, screens, night; readonly nint power;
    public Hotkey(Action act, Action<bool> ending, Action<bool> screensOff, Action<bool> night)
    {
        this.act = act; this.ending = ending; screens = screensOff; this.night = night; CreateHandle(new CreateParams()); power = RegisterPowerSettingNotification(Handle, screenState, 0);
        if (FindWindowW("LumaGuardMain", null) is not 0 and var h && SendMessageTimeoutW(h, nightMessage, 2, 0, 2, 300, out var on) != 0 && on == 1) night(true);
        if (!RegisterHotKey(Handle, 1, 0x4003, 0x44)) Log.Write("Ctrl+Alt+D is taken by another program"); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x312) act(); if (m.Msg == 0x16 && m.WParam != 0) ending((m.LParam & 0x80000000) != 0); if (m.Msg == 0x218 && m.WParam == 0x8013 && System.Runtime.InteropServices.Marshal.PtrToStructure<Guid>(m.LParam) == screenState) screens(System.Runtime.InteropServices.Marshal.ReadInt32(m.LParam, 20) == 0); if (m.Msg == nightMessage && nightMessage != 0 && m.WParam is 0 or 1) night(m.WParam == 1); base.WndProc(ref m); }
    public void Dispose() { if (power != 0) UnregisterPowerSettingNotification(power); UnregisterHotKey(Handle, 1); DestroyHandle(); }
}
