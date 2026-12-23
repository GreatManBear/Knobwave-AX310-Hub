using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Media.Control;
namespace Knobwave.Video;

/// A video found on the PC. Url is set for YouTube, which can go on where it was; anything else can only be shown as its window.
public sealed record Found(string? Url, double Position, nint Window, IPcPlayer Player, double? Volume = null, string Program = "");

/// Knows which video a browser on this PC is playing, from what Windows shows on its media controls, so it works in every browser
/// and without the Chrome button. Windows says when something changes, nothing is polled. The address is only read when you take a video over.
public sealed class PcVideo
{
    static readonly Regex browser = new("chrome|msedge(?!webview)|brave|firefox|opera|vivaldi|^308046B0AF4A39CB$", RegexOptions.IgnoreCase);
    readonly object gate = new(); GlobalSystemMediaTransportControlsSessionManager? manager; readonly List<GlobalSystemMediaTransportControlsSession> held = []; int turn; string playing = "", seen = "";
    /// The title while there is something to take over. Tests set it.
    public volatile string? Now; public event Action? Changed;

    public async Task Start()
    {
        try { manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync(); manager.SessionsChanged += (_, _) => { Hold(); Soon(); }; Hold(); Soon(); } catch (Exception e) { Log.Write("media controls: " + e.Message); }
    }
    void Hold()
    {
        lock (gate)
        {
            foreach (var s in held) { s.PlaybackInfoChanged -= Info; s.MediaPropertiesChanged -= Properties; } held.Clear();
            try { foreach (var s in manager!.GetSessions()) if (browser.IsMatch(s.SourceAppUserModelId)) { s.PlaybackInfoChanged += Info; s.MediaPropertiesChanged += Properties; held.Add(s); } } catch (Exception e) { Log.Write("media sessions: " + e.Message); }
        }
    }
    void Info(GlobalSystemMediaTransportControlsSession s, PlaybackInfoChangedEventArgs e) => Soon(); void Properties(GlobalSystemMediaTransportControlsSession s, MediaPropertiesChangedEventArgs e) => Soon();
    /// Changes come in bursts, and the picture starts a little after the sound.
    void Soon() { int mine = Interlocked.Increment(ref turn); _ = Task.Run(async () => { foreach (int ms in new[] { 300, 1700 }) { await Task.Delay(ms); if (mine != Volatile.Read(ref turn)) return; await Look(); } }); }

    static bool Plays(GlobalSystemMediaTransportControlsSession s) => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
    async Task<(GlobalSystemMediaTransportControlsSession Session, string Title)?> Current()
    {
        GlobalSystemMediaTransportControlsSession[] all; lock (gate) all = [.. held];
        foreach (var s in all) try { if (Plays(s) && (await s.TryGetMediaPropertiesAsync())?.Title is { Length: > 0 } t) return (s, t); } catch (COMException) { } // its tab was just closed
        return null;
    }
    async Task Look() { playing = (await Current())?.Title ?? ""; if (playing != "" && Ui.Rest.Video()) seen = playing; Tell(); }
    /// The PC's screen is being kept on for a video, so what the browser plays has a picture and is not just music.
    public void Seen() { if (playing != "" && seen != playing) { seen = playing; Tell(); } }
    void Tell() { string? now = playing != "" && playing == seen ? playing : null; if (now == Now) return; Now = now; Changed?.Invoke(); }

    PcPlayer Hand(GlobalSystemMediaTransportControlsSession s, string title) => new(s, title, app => { try { return manager!.GetSessions().Any(x => x.SourceAppUserModelId == app); } catch (COMException) { return false; } });
    /// The player with this title, or else the one that plays.
    public async Task<IPcPlayer?> Player(string title)
    {
        GlobalSystemMediaTransportControlsSession[] all; lock (gate) all = [.. held];
        foreach (var s in all) try { if ((await s.TryGetMediaPropertiesAsync())?.Title is { Length: > 0 } t && (t.Contains(title, StringComparison.OrdinalIgnoreCase) || title.Contains(t, StringComparison.OrdinalIgnoreCase)) && title != "") return Hand(s, t); } catch (COMException) { }
        return await Current() is { } c ? Hand(c.Session, c.Title) : null;
    }
    /// Finds the video for good: its window, its address and how far it is. windows = the open ones.
    public async Task<Found?> Find(IReadOnlyList<PcWindow> windows)
    {
        if (await Current() is not { } c) return null; var (s, title) = c; var player = Hand(s, title);
        nint h = windows.FirstOrDefault(w => w.Title.Contains(title, StringComparison.OrdinalIgnoreCase))?.Handle ?? 0; string? url = null;
        if (h != 0) try { url = AddressBar.Read(h).Select(YouTube).FirstOrDefault(u => u is not null); } catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("address: " + e.Message); }
        double? volume = null; if (url is not null) try { volume = await AddressBar.Volume(h); } catch (Exception e) when (e is COMException or InvalidCastException) { Log.Write("volume: " + e.Message); }
        return new(url, player.At, h, player, volume, WindowList.Program(h));
    }
    /// A YouTube video's address as a browser shows it, often without the https part; null for everything else.
    public static string? YouTube(string text)
    {
        text = text.Trim(); if (!text.Contains("://")) text = "https://" + text; if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        bool tube = u.Host is "youtube.com" or "www.youtube.com" or "m.youtube.com" && (u.AbsolutePath == "/watch" && u.Query.Contains("v=") || u.AbsolutePath.StartsWith("/shorts/") || u.AbsolutePath.StartsWith("/live/")) || u.Host == "youtu.be" && u.AbsolutePath.Length > 1; return tube ? "https://" + u.Host + u.PathAndQuery : null;
    }
}

/// Reads a browser's address bar, and the volume of the video in it, the way a screen reader does.
static class AddressBar
{
    [ComImport, Guid("ff48dba4-60ef-4201-aa87-54103eef594e")] class Automation { }
    [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAutomation
    {
        void _0(); void _1(); void _2(); IElement ElementFromHandle(nint h); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19();
        [return: MarshalAs(UnmanagedType.IUnknown)] object CreatePropertyCondition(int property, [MarshalAs(UnmanagedType.Struct)] object value);
    }
    [ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElement
    {
        void _0(); void _1(); void _2(); IElements? FindAll(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition); void _4(); void _5(); void _6(); [return: MarshalAs(UnmanagedType.Struct)] object? GetCurrentPropertyValue(int property);
    }
    [ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IElements { int Length(); IElement GetElement(int i); }

    /// The text of every edit box in the window.
    public static List<string> Read(nint window)
    {
        return [.. All(window, 50004 /* edit */).Select(x => x.GetCurrentPropertyValue(30045 /* value */)).OfType<string>().Where(s => s.Length > 0)];
    }
    static IEnumerable<IElement> All(nint window, int kind)
    {
        var a = (IAutomation)new Automation(); var all = a.ElementFromHandle(window).FindAll(4 /* descendants */, a.CreatePropertyCondition(30003 /* control type */, kind)); for (int i = 0; i < Math.Min(50, all?.Length() ?? 0); i++) yield return all!.GetElement(i);
    }
    /// 0 to 1, or null. YouTube's volume is the slider up to 100 that calls itself a percentage; the one for the position does not. The browser
    /// describes the page only once somebody asks, so the first answer can be empty.
    public static async Task<double?> Volume(nint window)
    {
        for (int i = 0; i < 6; i++)
        {
            foreach (var s in All(window, 50015 /* slider */)) if (s.GetCurrentPropertyValue(30050 /* most */) is 100.0 && s.GetCurrentPropertyValue(30047 /* now */) is double now && s.GetCurrentPropertyValue(30045) is string text && text.Contains('%')) return Math.Clamp(now / 100, 0, 1);
            await Task.Delay(250);
        }
        return null;
    }
}
