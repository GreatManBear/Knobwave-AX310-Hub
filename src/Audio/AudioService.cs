using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using SkiaSharp;
namespace Knobwave.Audio;

public sealed record Channel(string Key, string Name, SKImage? Icon, SKColor Colour, float Volume, bool Muted, float Peak, bool Active)
{
    /// False for a pinned app that is not playing (its knob waits for it), and for a knob with nothing on it (no key).
    public bool Here { get; init; } = true;
    /// The output it plays through, or empty for Windows' default. Only read while Watching.
    public string Route { get; init; } = "";
}
public sealed record Endpoint(string Id, string Name, string Device, bool IsDefault);
public sealed record AudioState(Channel? Mic, Channel? Master, IReadOnlyList<Channel> Apps, IReadOnlyList<Endpoint> Outputs, IReadOnlyList<Endpoint> Inputs)
{
    /// How many apps from knob 3 on are pinned and do not slide.
    public int Fixed { get; init; }
}

/// Owns every Core Audio object on one thread. The UI reads immutable snapshots and posts changes.
/// Asleep unless Windows reports a change, a knob moves, or the mixer is on screen (Fast).
public sealed class AudioService : IDisposable, IMMNotificationClient
{
    public volatile AudioState State = new(null, null, [], [], []);
    public event Action? Changed;
    volatile bool fast, rescan = true;
    /// True while the mixer is showing, which turns on level meters.
    public bool Fast { get => fast; set { fast = value; rescan = true; wake.Set(); } }

    /// Nobody is looking: read the meters four times a second instead of twelve.
    public volatile bool Calm;
    volatile bool watching; /// The settings show the mixer: look once a second.
    public bool Watching { get => watching; set { watching = value; rescan = true; wake.Set(); } }
    volatile bool listening; /// The loudness of everything the PC plays, for the lights, while Listening is on.
    public volatile float Level; public bool Listening { get => listening; set { if (listening == value) return; listening = value; if (value) wake.Set(); else Level = 0; } }

    sealed class App
    {
        public required string Key, Name; public string Route = ""; public SKImage? Icon; public SKColor Colour;
        public List<AudioSessionControl> Sessions = []; public long LastActive, LastSeen; public float Volume = 1, Peak; public bool Muted, Active, IsGame, Kept;
    }

    readonly ConcurrentQueue<Action> work = new(); readonly AutoResetEvent wake = new(false);
    readonly Dictionary<string, App> apps = [], away = []; List<App> order = []; string playing = ""; int held; readonly string[] seats = ["", "", "", ""];
    readonly Dictionary<string, MMDevice> devices = []; IReadOnlyList<Endpoint> outputs = [], inputs = [];
    MMDeviceEnumerator? all; MMDevice? output, input; volatile bool stop; readonly Thread thread;

    /// Replaced in tests.
    public static Func<string?, bool> IsGame = Games.Is;
    static readonly App nothing = new() { Key = "", Name = "" };
    /// For tests: show this and touch no sound.
    public void Pretend(AudioState s) { lock (work) { pretend = true; State = s; } Changed?.Invoke(); } volatile bool pretend;

    public AudioService() { Config.Changed += Rescan; thread = new Thread(Run) { IsBackground = true, Name = "audio", Priority = ThreadPriority.BelowNormal }; thread.Start(); }
    public void Dispose() { Config.Changed -= Rescan; stop = true; wake.Set(); thread.Join(1000); }

    void Post(Action a) { if (pretend) return; work.Enqueue(a); wake.Set(); }

    public void Change(string key, float delta) => Post(() =>
    {
        rise.Remove(key); if (EndpointVolume(key) is { } ep) { ep.MasterVolumeLevelScalar = Math.Clamp(ep.MasterVolumeLevelScalar + delta, 0, 1); if (delta > 0 && ep.Mute) ep.Mute = false; }
        else if (apps.TryGetValue(key, out var a))
        {
            a.LastActive = Environment.TickCount64; ReadVolume(a); float v = Math.Clamp(a.Volume + delta, 0, 1); a.Volume = v; if (delta > 0) a.Muted = false;
            foreach (var s in a.Sessions) Try(() => { s.SimpleAudioVolume.Volume = v; if (delta > 0 && s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = false; });
        }
    });

    /// Sets a volume; louder also ends a mute.
    public void Set(string key, float volume, bool louder) => Post(() =>
    {
        rise.Remove(key); if (EndpointVolume(key) is { } ep) { ep.MasterVolumeLevelScalar = volume; if (louder && ep.Mute) ep.Mute = false; }
        else if (apps.TryGetValue(key, out var a))
        {
            a.LastActive = Environment.TickCount64; a.Volume = volume; if (louder) a.Muted = false;
            foreach (var s in a.Sessions) Try(() => { s.SimpleAudioVolume.Volume = volume; if (louder && s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = false; });
        }
    });

    public void ToggleMute(string key) => Post(() =>
    {
        rise.Remove(key); if (EndpointVolume(key) is { } ep) ep.Mute = !ep.Mute;
        else if (apps.TryGetValue(key, out var a)) { ReadVolume(a); bool m = !a.Muted; a.Muted = m; foreach (var s in a.Sessions) Try(() => s.SimpleAudioVolume.Mute = m); }
    });

    /// Makes a device the Windows default, like picking it in the volume flyout.
    public void SetDefault(string id, bool isInput) => Post(() => MakeDefault(id, isInput));
    void MakeDefault(string id, bool isInput)
    {
        var p = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 0)); Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 1));
            if (isInput) Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 2)); // calls keep their own output device
        }
        finally { Marshal.ReleaseComObject(p); }
        rescan = true;
    }
    /// Has one program play through another output, or through the default again (null). Windows keeps this.
    public void Route(string key, string? id) => Post(() =>
    {
        if (!apps.TryGetValue(key, out var a)) return; bool ok = true; foreach (uint pid in Pids(a)) ok &= Routing.Set(pid, id); if (!ok) Log.Write("audio: Windows did not move " + a.Name); rescan = true;
    });
    static IEnumerable<uint> Pids(App a) => a.Sessions.Select(s => { try { return s.IsSystemSoundsSession ? 0 : s.GetProcessID; } catch (COMException) { return 0u; } }).Where(p => p != 0).Distinct();

    // ---- presets
    // Turning down happens at once, turning up over about a second, so nothing is suddenly loud. A program that starts later gets its level too,
    // once: after that it is yours. A preset for games ends with the game, and everything goes back to where it was.
    sealed class Before { public Preset? On; public readonly Dictionary<string, (float Volume, bool Muted)> Levels = []; public string? Output; }
    Preset? on; Before? before; string inGame = ""; readonly HashSet<string> placed = []; readonly Dictionary<string, float> rise = []; readonly Dictionary<string, (float Volume, bool Muted)> late = [];
    /// The preset that was chosen last, or empty.
    public volatile string Chosen = "";
    public void Use(Preset p) { if (pretend) { Chosen = p.Name; Changed?.Invoke(); return; } Post(() => { before = null; late.Clear(); Apply(p); }); }
    void Apply(Preset p)
    {
        on = p; Chosen = p.Name; placed.Clear(); rise.Clear(); Log.Write("preset: " + p.Name);
        if (p.Output is { } id && id != output?.ID && outputs.Any(o => o.Id == id)) { if (before is not null) before.Output = output?.ID; MakeDefault(id, false); output = all!.GetDevice(id); }
        if (p.Master is { } m) Place("master", m); if (p.Mic is { } i) Place("mic", i); PlaceApps();
        Changed?.Invoke();
    }
    void PlaceApps()
    {
        if (on is null && late.Count == 0) return;
        foreach (var a in apps.Values) if (a.Sessions.Count > 0 && placed.Add(a.Key)) if (on is { } p && Presets.Level(p, a.Key, a.IsGame) is { } l) Place(a.Key, l); else if (late.Remove(a.Key, out var was)) To(a.Key, was.Volume, was.Muted);
    }
    (float Volume, bool Muted)? Now(string key) { if (EndpointVolume(key) is { } ep) return (ep.MasterVolumeLevelScalar, ep.Mute); if (!apps.TryGetValue(key, out var a) || a.Sessions.Count == 0) return null; ReadVolume(a); return (a.Volume, a.Muted); }
    void Place(string key, int level) { if (Now(key) is not { } now) return; before?.Levels.TryAdd(key, late.Remove(key, out var was) ? was : now); To(key, level < 0 ? now.Volume : level / 100f, level < 0); }
    void To(string key, float v, bool mute)
    {
        rise.Remove(key); if (Now(key) is not { } now) return; if (mute || v <= now.Volume && !now.Muted) { Put(key, v, mute); return; } if (now.Muted) Put(key, 0, false); rise[key] = v;
    }
    void Put(string key, float v, bool mute)
    {
        if (EndpointVolume(key) is { } ep) { if (mute) ep.Mute = true; ep.MasterVolumeLevelScalar = v; if (!mute) ep.Mute = false; }
        else if (apps.TryGetValue(key, out var a)) { a.Volume = v; a.Muted = mute; foreach (var s in a.Sessions) Try(() => { var x = s.SimpleAudioVolume; if (mute) x.Mute = true; x.Volume = v; if (!mute && x.Mute) x.Mute = false; }); }
    }
    void Rise(float by = .05f) { foreach (var (key, to) in rise.ToList()) { if (Now(key) is not { } now) { rise.Remove(key); continue; } float v = Math.Min(to, now.Volume + by); Put(key, v, false); if (v >= to) rise.Remove(key); } }
    void WatchGame()
    {
        string want = apps.Values.Any(a => a.IsGame && a.Sessions.Count > 0) ? Config.Current.GamePreset : ""; if (want == inGame) return; inGame = want;
        GoBack(); if (want != "" && Presets.Find(want) is { } p) { before = new() { On = on }; Apply(p); }
    }
    void GoBack()
    {
        if (before is not { } b) return; before = null; on = b.On; Chosen = on?.Name ?? ""; rise.Clear(); placed.Clear(); Log.Write("preset: back to before the game");
        foreach (var a in apps.Values) if (a.Sessions.Count > 0) placed.Add(a.Key); foreach (var (key, was) in b.Levels) if (Now(key) is null) late[key] = was; else To(key, was.Volume, was.Muted);
        if (b.Output is { } id && outputs.Any(o => o.Id == id)) MakeDefault(id, false);
    }

    AudioEndpointVolume? EndpointVolume(string key) => key switch { "master" => output?.AudioEndpointVolume, "mic" => input?.AudioEndpointVolume, _ => null };
    static void Try(Action a) { try { a(); } catch (COMException e) { Log.Write("audio: " + e.Message); } catch (InvalidCastException) { } }

    void Run()
    {
        var en = all = new MMDeviceEnumerator(); en.RegisterEndpointNotificationCallback(this); long lastScan = 0, lastVolumes = 0, lastStates = 0;
        while (!stop)
        {
            if (pretend) { wake.WaitOne(1000); continue; }
            bool posted = false;
            try
            {
                while (work.TryDequeue(out var a)) { Try(a); posted = true; }
                if (rise.Count > 0) { Try(() => Rise()); posted = true; }
                long now = Environment.TickCount64; if (listening) Try(() => Level = output?.AudioMeterInformation.MasterPeakValue ?? 0);
                // A full scan asks Windows about every device and program, so only do it when something was announced.
                // Sessions that stop or end are not announced: a cheap check of the known ones covers that.
                if (!rescan && (fast || watching) && now - lastStates > 2000) { lastStates = now; if (Ended()) rescan = true; else Arrange(now); }
                if (rescan || now - lastScan > 60000) { rescan = false; lastScan = lastVolumes = lastStates = now; Scan(en); Publish(true); }
                else if (fast || watching || posted || !listening) { bool volumes = posted || now - lastVolumes > 400; if (volumes) lastVolumes = now; Publish(volumes); }
            }
            catch (Exception e) { Log.Write("audio: " + e.Message); devices.Clear(); rescan = true; Thread.Sleep(1000); }
            wake.WaitOne(rise.Count > 0 ? 40 : fast || listening ? Calm ? 250 : 80 : watching ? 1000 : 60000);
        }
        if (before is not null) try { GoBack(); Rise(1); } catch (Exception e) { Log.Write("audio: " + e.Message); } // closed while a game runs
        try { en.UnregisterEndpointNotificationCallback(this); } catch { }
    }

    static MMDevice? Default(MMDeviceEnumerator en, DataFlow f, Role r) { try { return en.GetDefaultAudioEndpoint(f, r); } catch (COMException) { return null; } }

    bool Ended() => apps.Values.Any(a => a.Sessions.Count == 0 || a.Sessions.Any(s => { try { return s.State == AudioSessionState.AudioSessionStateExpired; } catch { return true; } }));

    void Scan(MMDeviceEnumerator en)
    {
        var o = Default(en, DataFlow.Render, Role.Multimedia); if (o?.ID != output?.ID) output = o;
        var i = Default(en, DataFlow.Capture, Role.Communications); if (i?.ID != input?.ID) input = i;
        inputs = en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => Describe(d, input?.ID)).ToList();

        foreach (var a in apps.Values) a.Sessions = [];
        var live = new HashSet<string>(); var outs = new List<Endpoint>();
        foreach (var d in en.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            live.Add(d.ID); outs.Add(Describe(d, output?.ID)); bool isNew = !devices.TryGetValue(d.ID, out var dev); if (isNew) devices[d.ID] = dev = d;
            try
            {
                var mgr = dev!.AudioSessionManager; if (isNew) mgr.OnSessionCreated += (_, _) => { rescan = true; wake.Set(); };
                mgr.RefreshSessions(); var list = mgr.Sessions;
                for (int k = 0; k < list.Count; k++) Try(() => Add(list[k]));
            }
            catch (COMException) { devices.Remove(d.ID); }
        }
        outputs = outs;
        foreach (var gone in devices.Keys.Where(k => !live.Contains(k)).ToList()) devices.Remove(gone);

        long now = Environment.TickCount64;
        foreach (var a in apps.Values.ToList())
        {
            if (a.Sessions.Count > 0) a.LastSeen = now;
            else if (now - a.LastSeen > 5000) { apps.Remove(a.Key); order.Remove(a); if (Pinned(a.Key)) { a.Active = a.Muted = false; a.Peak = 0; away[a.Key] = a; } }
        }
        if (watching) foreach (var a in apps.Values) a.Route = Pids(a).FirstOrDefault() is var pid and not 0 ? Routing.Get(pid) : "";
        WatchGame(); PlaceApps(); Arrange(now);
    }
    // Reading a device's name takes Windows about 30 ms of work, everything else in a scan 5 ms together. So names are read once.
    readonly ConcurrentDictionary<string, string> names = new();
    Endpoint Describe(MMDevice d, string? def)
    {
        string id = d.ID, full = names.GetOrAdd(id, _ => d.FriendlyName); int p = full.IndexOf(" (");
        return p > 0 && full.EndsWith(')') ? new(id, full[..p], full[(p + 2)..^1], id == def) : new(id, full, "", id == def);
    }

    void Add(AudioSessionControl s)
    {
        if (s.State == AudioSessionState.AudioSessionStateExpired) return;
        string key; string? path = null;
        if (s.IsSystemSoundsSession) key = "system sounds";
        else
        {
            path = Native.ProcessPath((int)s.GetProcessID);
            if (path is null) return;
            key = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        }
        var cfg = Config.Current;
        if (cfg.HiddenApps.Contains(key, StringComparer.OrdinalIgnoreCase)) return;
        if (!apps.TryGetValue(key, out var a))
        {
            string name = cfg.AppNames.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value ?? "";
            if (name == "" && path is null) name = "System sounds";
            if (name == "") try { name = FileVersionInfo.GetVersionInfo(path!).FileDescription?.Trim() ?? ""; } catch { }
            if (name == "") name = Path.GetFileNameWithoutExtension(path)!;
            var (icon, colour) = Native.Icon(path); away.Remove(key);
            apps[key] = a = new App { Key = key, Name = name, Icon = icon, Colour = colour, IsGame = IsGame(path) }; if (a.IsGame) Log.Write("audio: a game, " + name);
        }
        a.Sessions.Add(s);
    }

    static bool Pinned(string key) => KnobPlan.Pin(key) && Config.Current.KnobApps.Contains(key);
    void Arrange(long now)
    {
        foreach (var a in apps.Values)
            if (a.Sessions.Any(s => { try { return s.State == AudioSessionState.AudioSessionStateActive; } catch { return false; } })) { a.Active = true; a.LastActive = now; } else a.Active = false;
        order.RemoveAll(a => a == nothing || !apps.ContainsValue(a)); order.AddRange(apps.Values.Where(a => !order.Contains(a)).OrderByDescending(a => a.Active).ThenBy(a => a.Name).ToList());

        var slots = Config.Current.KnobApps; var line = KnobPlan.Line(order.Select(a => new KnobPlan.Heard(a.Key, a.Active, now - a.LastActive, a.IsGame)), slots, playing, seats); KnobPlan.Seat(seats, line, k => apps.TryGetValue(k, out var a) && a.IsGame);
        held = KnobPlan.Fixed(slots); order = line.Select(k => k == "" ? nothing : apps.TryGetValue(k, out var a) ? a : Away(k)).ToList(); playing = order.FirstOrDefault(a => a.IsGame && a.Active)?.Key ?? playing;
        foreach (var a in order) if (!a.Kept && a.Icon is not null && Pinned(a.Key)) { a.Kept = true; Keep(a); }
    }

    // The icon of a pinned app is kept in a small file, to show on its knob before the app has started.
    static string IconFile(string key) => Path.Combine(Config.Dir, "icons", string.Concat(key.Split(Path.GetInvalidFileNameChars())) + ".png");
    static void Keep(App a)
    {
        string f = IconFile(a.Key); if (File.Exists(f)) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(f)!); using var d = a.Icon!.Encode(SKEncodedImageFormat.Png, 100); File.WriteAllBytes(f, d.ToArray()); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("icon not kept: " + e.Message); }
    }
    App Away(string key)
    {
        if (away.TryGetValue(key, out var a)) return a;
        string name = Config.Current.AppNames.FirstOrDefault(x => x.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value ?? char.ToUpper(key[0]) + key[1..];
        SKImage? icon = null; var colour = Native.Neutral;
        try { if (File.Exists(IconFile(key))) { using var b = SKBitmap.Decode(IconFile(key)); icon = SKImage.FromBitmap(b); colour = Native.Dominant(b); } } catch (Exception e) when (e is IOException or ArgumentException) { }
        if (icon is null) foreach (var p in Process.GetProcessesByName(key)) { if (icon is null) (icon, colour) = Native.Icon(Native.ProcessPath(p.Id)); p.Dispose(); } // running, but has not made a sound yet
        return away[key] = new App { Key = key, Name = name, Icon = icon, Colour = colour, Volume = 0 };
    }

    static void ReadVolume(App a) { if (a.Sessions.Count > 0) Try(() => { var v = a.Sessions[0].SimpleAudioVolume; a.Volume = v.Volume; a.Muted = v.Mute; }); }

    void Publish(bool volumes)
    {
        foreach (var a in order)
        {
            if (volumes) ReadVolume(a);
            float peak = 0;
            if (fast && a.Active) foreach (var s in a.Sessions) Try(() => peak = Math.Max(peak, s.AudioMeterInformation.MasterPeakValue));
            a.Peak = peak;
        }
        var next = new AudioState(Device("mic", "Mic", input, new SKColor(0xE8, 0x6A, 0x6A), State.Mic, volumes), Device("master", "Master", output, new SKColor(0xF2, 0xEE, 0xE6), State.Master, volumes),
            order.Select(a => new Channel(a.Key, a.Name, a.Icon, a.Colour, a.Volume, a.Muted, a.Peak, a.Active) { Here = apps.ContainsKey(a.Key), Route = a.Route }).ToList(), outputs, inputs) { Fixed = held };
        var old = State;
        if (old.Mic == next.Mic && old.Master == next.Master && ReferenceEquals(old.Outputs, next.Outputs) && ReferenceEquals(old.Inputs, next.Inputs) && old.Fixed == next.Fixed && old.Apps.SequenceEqual(next.Apps)) return;
        lock (work) { if (pretend) return; State = next; } Changed?.Invoke();
    }

    Channel? Device(string key, string name, MMDevice? d, SKColor c, Channel? was, bool volumes)
    {
        if (d is null) return null;
        try { float peak = fast ? d.AudioMeterInformation.MasterPeakValue : 0; if (!volumes && was is not null) return was with { Peak = peak }; var v = d.AudioEndpointVolume; return new Channel(key, name, null, c, v.MasterVolumeLevelScalar, v.Mute, peak, true); }
        catch (COMException) { if (key == "mic") input = null; else output = null; return null; }
    }

    // Windows calls these from its own threads.
    public void Rescan() { rescan = true; wake.Set(); }
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Rescan();
    public void OnDeviceAdded(string pwstrDeviceId) { names.TryRemove(pwstrDeviceId, out _); Rescan(); }
    public void OnDeviceRemoved(string deviceId) => Rescan();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Rescan();
    static readonly Guid name = new("a45c254e-df1c-4efd-8020-67d146a850e0"); // PKEY_Device_FriendlyName and its parts
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { if (key.formatId == name && names.TryRemove(pwstrDeviceId, out _)) Rescan(); }
}

/// Undocumented but stable since Windows 7; the same call every audio switcher uses.
[ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")] class PolicyConfigClient;
[ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPolicyConfig
{
    void GetMixFormat(); void GetDeviceFormat(); void ResetDeviceFormat(); void SetDeviceFormat(); void GetProcessingPeriod();
    void SetProcessingPeriod(); void GetShareMode(); void SetShareMode(); void GetPropertyValue(); void SetPropertyValue();
    [PreserveSig] int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string id, int role);
}

static class Native
{
    [DllImport("kernel32")] static extern nint OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(nint h, int flags, StringBuilder name, ref int size);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, nint[] icons, uint[]? ids, uint count, uint flags);
    [DllImport("user32")] static extern bool DestroyIcon(nint h);

    public static string? ProcessPath(int pid)
    {
        nint h = OpenProcess(0x1000, false, pid); if (h == 0) return null;
        try { var sb = new StringBuilder(1024); int n = sb.Capacity; return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
        finally { CloseHandle(h); }
    }

    public static readonly SKColor Neutral = new(0x8F, 0xA3, 0xB8);
    public static (SKImage?, SKColor) Icon(string? path)
    {
        if (path is null) return (null, Neutral);
        var icons = new nint[1];
        if (PrivateExtractIcons(path, 0, 64, 64, icons, null, 1, 0) is 0 or uint.MaxValue || icons[0] == 0) return (null, Neutral);
        try
        {
            using var ico = System.Drawing.Icon.FromHandle(icons[0]); using var bmp = ico.ToBitmap(); using var ms = new MemoryStream();
            bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); using var sk = SKBitmap.Decode(ms.ToArray());
            return (SKImage.FromBitmap(sk), Dominant(sk));
        }
        catch { return (null, Neutral); }
        finally { DestroyIcon(icons[0]); }
    }

    /// The icon's main hue, evened out so every fader is equally readable.
    public static SKColor Dominant(SKBitmap b)
    {
        var weight = new float[24];
        for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2)
            { var c = b.GetPixel(x, y); if (c.Alpha < 128) continue; c.ToHsv(out var h, out var s, out var v); weight[(int)(h / 15) % 24] += s * v; }
        int best = Array.IndexOf(weight, weight.Max());
        return weight[best] < 4000 ? Neutral : SKColor.FromHsl(best * 15 + 7, 72, 62);
    }
}
