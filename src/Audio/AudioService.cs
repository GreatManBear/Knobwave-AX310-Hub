using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using SkiaSharp;
namespace Knobwave.Audio;

public sealed record Channel(string Key, string Name, SKImage? Icon, SKColor Colour, float Volume, bool Muted, float Peak, bool Active);
public sealed record Endpoint(string Id, string Name, string Device, bool IsDefault);
public sealed record AudioState(Channel? Mic, Channel? Master, IReadOnlyList<Channel> Apps, IReadOnlyList<Endpoint> Outputs, IReadOnlyList<Endpoint> Inputs);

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
    volatile bool listening; /// The loudness of everything the PC plays, for the lights, while Listening is on.
    public volatile float Level; public bool Listening { get => listening; set { if (listening == value) return; listening = value; if (value) wake.Set(); else Level = 0; } }

    sealed class App
    {
        public required string Key, Name; public SKImage? Icon; public SKColor Colour;
        public List<AudioSessionControl> Sessions = []; public long LastActive, LastSeen; public float Volume = 1, Peak; public bool Muted, Active;
    }

    readonly ConcurrentQueue<Action> work = new(); readonly AutoResetEvent wake = new(false);
    readonly Dictionary<string, App> apps = []; readonly List<App> order = [];
    readonly Dictionary<string, MMDevice> devices = []; IReadOnlyList<Endpoint> outputs = [], inputs = [];
    MMDevice? output, input; volatile bool stop; readonly Thread thread;

    public AudioService() { thread = new Thread(Run) { IsBackground = true, Name = "audio", Priority = ThreadPriority.BelowNormal }; thread.Start(); }
    public void Dispose() { stop = true; wake.Set(); thread.Join(1000); }

    void Post(Action a) { work.Enqueue(a); wake.Set(); }

    public void Change(string key, float delta) => Post(() =>
    {
        if (EndpointVolume(key) is { } ep) { ep.MasterVolumeLevelScalar = Math.Clamp(ep.MasterVolumeLevelScalar + delta, 0, 1); if (delta > 0 && ep.Mute) ep.Mute = false; }
        else if (apps.TryGetValue(key, out var a))
        {
            ReadVolume(a); float v = Math.Clamp(a.Volume + delta, 0, 1); a.Volume = v; if (delta > 0) a.Muted = false;
            foreach (var s in a.Sessions) Try(() => { s.SimpleAudioVolume.Volume = v; if (delta > 0 && s.SimpleAudioVolume.Mute) s.SimpleAudioVolume.Mute = false; });
        }
    });

    public void ToggleMute(string key) => Post(() =>
    {
        if (EndpointVolume(key) is { } ep) ep.Mute = !ep.Mute;
        else if (apps.TryGetValue(key, out var a)) { ReadVolume(a); bool m = !a.Muted; a.Muted = m; foreach (var s in a.Sessions) Try(() => s.SimpleAudioVolume.Mute = m); }
    });

    /// Makes a device the Windows default, like picking it in the volume flyout.
    public void SetDefault(string id, bool isInput) => Post(() =>
    {
        var p = (IPolicyConfig)new PolicyConfigClient();
        try
        {
            Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 0)); Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 1));
            if (isInput) Marshal.ThrowExceptionForHR(p.SetDefaultEndpoint(id, 2)); // calls keep their own output device
        }
        finally { Marshal.ReleaseComObject(p); }
        rescan = true;
    });

    AudioEndpointVolume? EndpointVolume(string key) => key switch { "master" => output?.AudioEndpointVolume, "mic" => input?.AudioEndpointVolume, _ => null };
    static void Try(Action a) { try { a(); } catch (COMException e) { Log.Write("audio: " + e.Message); } catch (InvalidCastException) { } }

    void Run()
    {
        var en = new MMDeviceEnumerator(); en.RegisterEndpointNotificationCallback(this); long lastScan = 0, lastVolumes = 0, lastStates = 0;
        while (!stop)
        {
            bool posted = false;
            try
            {
                while (work.TryDequeue(out var a)) { Try(a); posted = true; }
                long now = Environment.TickCount64; if (listening) Try(() => Level = output?.AudioMeterInformation.MasterPeakValue ?? 0);
                // A full scan asks Windows about every device and program, so only do it when something was announced.
                // Sessions that stop or end are not announced: a cheap check of the known ones covers that.
                if (!rescan && fast && now - lastStates > 2000) { lastStates = now; if (Ended()) rescan = true; else Arrange(now); }
                if (rescan || now - lastScan > 60000) { rescan = false; lastScan = lastVolumes = lastStates = now; Scan(en); Publish(true); }
                else if (fast || posted || !listening) { bool volumes = posted || now - lastVolumes > 400; if (volumes) lastVolumes = now; Publish(volumes); }
            }
            catch (Exception e) { Log.Write("audio: " + e.Message); devices.Clear(); rescan = true; Thread.Sleep(1000); }
            wake.WaitOne(fast || listening ? Calm ? 250 : 80 : 60000);
        }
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
            else if (now - a.LastSeen > 5000) { apps.Remove(a.Key); order.Remove(a); }
        }
        Arrange(now);
    }
    static Endpoint Describe(MMDevice d, string? def)
    {
        string full = d.FriendlyName; int p = full.IndexOf(" (");
        return p > 0 && full.EndsWith(')') ? new(d.ID, full[..p], full[(p + 2)..^1], d.ID == def) : new(d.ID, full, "", d.ID == def);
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
            var (icon, colour) = Native.Icon(path);
            apps[key] = a = new App { Key = key, Name = name, Icon = icon, Colour = colour };
        }
        a.Sessions.Add(s);
    }

    /// The order stays put so a knob never changes meaning under your hand. New apps join at the end,
    /// or at the front if they are making sound and something ahead of them has been silent for a minute.
    void Arrange(long now)
    {
        foreach (var a in apps.Values)
            if (a.Sessions.Any(s => { try { return s.State == AudioSessionState.AudioSessionStateActive; } catch { return false; } })) { a.Active = true; a.LastActive = now; } else a.Active = false;

        var pins = Config.Current.PinnedApps.Select(p => p.ToLowerInvariant()).ToList();
        foreach (var a in apps.Values.Where(a => !order.Contains(a)).OrderBy(a => a.Key == "system sounds").ThenByDescending(a => a.Active).ThenBy(a => a.Name).ToList())
        {
            order.Add(a); int at = order.Count - 1;
            if (!a.Active || at < 4) continue;
            int idle = order.FindIndex(x => !pins.Contains(x.Key) && now - x.LastActive > 60000);
            if (idle >= 0 && idle < 4) (order[idle], order[at]) = (order[at], order[idle]);
        }
        for (int p = 0, pos = 0; p < pins.Count; p++)
        {
            int cur = order.FindIndex(x => x.Key == pins[p]); if (cur < 0) continue;
            if (cur != pos) (order[cur], order[pos]) = (order[pos], order[cur]);
            pos++;
        }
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
            order.Select(a => new Channel(a.Key, a.Name, a.Icon, a.Colour, a.Volume, a.Muted, a.Peak, a.Active)).ToList(), outputs, inputs);
        var old = State;
        if (old.Mic == next.Mic && old.Master == next.Master && ReferenceEquals(old.Outputs, next.Outputs) && ReferenceEquals(old.Inputs, next.Inputs) && old.Apps.SequenceEqual(next.Apps)) return;
        State = next; Changed?.Invoke();
    }

    Channel? Device(string key, string name, MMDevice? d, SKColor c, Channel? was, bool volumes)
    {
        if (d is null) return null;
        try { float peak = fast ? d.AudioMeterInformation.MasterPeakValue : 0; if (!volumes && was is not null) return was with { Peak = peak }; var v = d.AudioEndpointVolume; return new Channel(key, name, null, c, v.MasterVolumeLevelScalar, v.Mute, peak, true); }
        catch (COMException) { if (key == "mic") input = null; else output = null; return null; }
    }

    // Windows calls these from its own threads.
    void Rescan() { rescan = true; wake.Set(); }
    public void OnDeviceStateChanged(string deviceId, DeviceState newState) => Rescan();
    public void OnDeviceAdded(string pwstrDeviceId) => Rescan();
    public void OnDeviceRemoved(string deviceId) => Rescan();
    public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId) => Rescan();
    public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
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

    static readonly SKColor Neutral = new(0x8F, 0xA3, 0xB8);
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
    static SKColor Dominant(SKBitmap b)
    {
        var weight = new float[24];
        for (int y = 0; y < b.Height; y += 2) for (int x = 0; x < b.Width; x += 2)
            { var c = b.GetPixel(x, y); if (c.Alpha < 128) continue; c.ToHsv(out var h, out var s, out var v); weight[(int)(h / 15) % 24] += s * v; }
        int best = Array.IndexOf(weight, weight.Max());
        return weight[best] < 4000 ? Neutral : SKColor.FromHsl(best * 15 + 7, 72, 62);
    }
}
