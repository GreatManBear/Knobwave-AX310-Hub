using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace Knobwave.Video;

public sealed record PlayerState(string Url, string Title, bool HasVideo, bool Filled, bool Typing, double Time, double Duration, bool Paused, double Rate, bool Ad, bool Captions)
{
    /// Where the text field being typed in ends, from the top of the page.
    public double TypingY { get; init; } public string Quality { get; init; } = ""; public double Volume { get; init; } = -1;
    public double At { get; init; } = Ui.Engine.Now;
    /// Reported about twice a second; run it forward in between.
    public double Position => Paused ? Time : Math.Min(Duration > 0 ? Duration : double.MaxValue, Time + (Ui.Engine.Now - At) * Rate);
}

/// A real 800x480 browser window parked off-screen. The deck shows it and its touches are sent into it.
/// Public members can be called from any thread.
public sealed class WebPlayer : Form
{
    static readonly Point Parked = new(-20000, -20000);
    readonly SynchronizationContext ui; Task<CoreWebView2>? init; CoreWebView2Controller? controller; bool muted = Silent; readonly double zoom; /// Tests must not be heard.
    public static bool Silent;
    public nint CaptureHandle { get; private set; }
    public volatile bool Ready; public volatile string? Error; public volatile PlayerState? State;
    public double AllowMicUntil; public event Action? Changed; public event Action<System.Text.Json.Nodes.JsonNode>? Home, Camera;

    public WebPlayer(SynchronizationContext ui, string title = "AX310 web player", double zoom = 1)
    {
        this.ui = ui;
        Text = title; this.zoom = zoom; AutoScaleMode = AutoScaleMode.None; ShowInTaskbar = false; FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual; Location = Parked; ClientSize = new Size(800, 480); BackColor = Color.Black;
    }
    protected override bool ShowWithoutActivation => true;
    protected override void OnFormClosing(FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Park(); } base.OnFormClosing(e); }

    void Post(Func<CoreWebView2, Task> a, bool start = true) => ui.Post(async _ =>
    {
        if (!start && init is null) return;
        try { await a(await (init ??= Start())); Error = null; }
        catch (Exception e) { Error = e.Message; Log.Write("web player: " + e.Message + " " + e.StackTrace?.Split('\n').FirstOrDefault(x => x.Contains("Knobwave"))?.Trim()); if (controller is null) init = null; Changed?.Invoke(); }
    }, null);

    async Task<CoreWebView2> Start()
    {
        Show(); CaptureHandle = Handle;
        // Keep rendering although no monitor shows the window; keep video out of overlays, and RTX Video HDR and upscaling off: wasted on 480 lines.
        var opt = new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable_direct_composition_video_overlays --disable_vp_auto_hdr --disable_vp_super_resolution --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --autoplay-policy=no-user-gesture-required" + (StandIn is null ? "" : " --use-fake-device-for-media-stream"));
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Knobwave", Environment.GetEnvironmentVariable("AX310_TEST") is null or "google" ? "WebView2" : "WebView2-test-" + Path.GetFileName(Config.Dir)), opt); // two tests with different switches cannot share a folder
        controller = await env.CreateCoreWebView2ControllerAsync(Handle);
        controller.ShouldDetectMonitorScaleChanges = false; controller.RasterizationScale = 1; controller.ZoomFactor = zoom; controller.Bounds = new Rectangle(0, 0, 800, 480);
        var web = controller.CoreWebView2; web.IsMuted = muted;
        web.ProcessFailed += (_, e) =>
        {   // Windows or the graphics driver can end the browser behind the page. Without this the page stayed dead until the hub was started again.
            if (e.ProcessFailedKind is not (CoreWebView2ProcessFailedKind.BrowserProcessExited or CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
            bool whole = e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited, again = Ui.Engine.Now - crashed > 60; crashed = Ui.Engine.Now; Log.Write($"{Text}: the browser {(whole ? "" : "page ")}ended ({e.ProcessFailedKind}, {e.Reason})"); State = null;
            if (whole) { Ready = false; init = null; try { controller?.Close(); } catch (Exception x) when (x is InvalidOperationException or System.Runtime.InteropServices.COMException) { } controller = null; }
            if (again) ui.Post(_ => { if (whole) { if (at.StartsWith("http")) { string to = at; Post(w => { w.IsMuted = muted; w.Navigate(to); if (asleep) _ = Task.Delay(5000).ContinueWith(_ => { if (asleep) Sleep(); }); return Task.CompletedTask; }); } } else Post(w => { w.Reload(); return Task.CompletedTask; }, false); }, null); else Error = "The browser keeps ending"; Changed?.Invoke();
        };
        web.SourceChanged += (_, _) => at = web.Source; uint browser = web.BrowserProcessId; BrowserId = browser;
        web.NewWindowRequested += (_, e) => { e.Handled = true; web.Navigate(e.Uri); };
        // The microphone, for talking through a camera: only for Google Home and only just after "Hold to talk" was pressed.
        web.PermissionRequested += (_, e) => { if (e.PermissionKind != CoreWebView2PermissionKind.Microphone) return; e.SavesInProfile = false; e.Handled = true; e.State = e.Uri.StartsWith("https://home.google.com/") && Ui.Engine.Now < AllowMicUntil ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny; };
        web.WebMessageReceived += (_, e) =>
        {
            if (e.Source.StartsWith("https://home.google.com/") && e.WebMessageAsJson.StartsWith("{\"home\"")) { try { Home?.Invoke(System.Text.Json.Nodes.JsonNode.Parse(e.WebMessageAsJson)!["home"]!); } catch (Exception x) when (x is JsonException or InvalidOperationException or KeyNotFoundException) { Log.Write("google home page: " + x.Message); } return; }
            if (e.WebMessageAsJson.StartsWith("{\"cam\"")) { if (own) try { Camera?.Invoke(System.Text.Json.Nodes.JsonNode.Parse(e.WebMessageAsJson)!["cam"]!); } catch (Exception x) when (x is JsonException or InvalidOperationException or NullReferenceException) { } return; }
            try { State = JsonSerializer.Deserialize<PlayerState>(e.WebMessageAsJson, Config.Json); } catch (JsonException) { return; }
            // Every video is as loud as the one in the PC's browser. Pages have a volume of their own, so look at what they say and set it again if it differs.
            if (Level is { } l && State is { HasVideo: true, Volume: >= 0 } s && Math.Abs(s.Volume - l) > .012 && Ui.Engine.Now - levelled > .4) { levelled = Ui.Engine.Now; Call(string.Create(CultureInfo.InvariantCulture, $"volume({l:0.###})")); Log.Write($"video volume: {s.Volume:P0} here, now {l:P0}"); }
            if (startAt is { } v && State is { HasVideo: true, Paused: false }) { startAt = null; _ = Task.Delay(150).ContinueWith(_ => Post(x => { x.IsMuted = muted || quiet; return Task.CompletedTask; }, false)); }
            if (State is { HasVideo: true, Paused: false, Quality: not ("" or "unknown") } q && q.Quality != noted) Log.Write($"video quality: {noted = q.Quality}");
            Changed?.Invoke();
        };
        static string Script(string name) { using var r = new StreamReader(typeof(WebPlayer).Assembly.GetManifestResourceStream(name)!); return r.ReadToEnd(); }
        if (StandIn is not null) await web.AddScriptToExecuteOnDocumentCreatedAsync(File.ReadAllText(Path.Combine(StandIn, "server.js")));
        await web.AddScriptToExecuteOnDocumentCreatedAsync(Script("HomeScript.js").Replace("dry = false", Environment.GetEnvironmentVariable("AX310_TEST") is null || StandIn is not null ? "dry = false" : "dry = true"));
        if (StandIn is not null) web.SetVirtualHostNameToFolderMapping("home.google.com", StandIn, CoreWebView2HostResourceAccessKind.Allow);
        await web.AddScriptToExecuteOnDocumentCreatedAsync(Script("PlayerScript.js").Replace("auto: true", Config.Current.AutoFullscreenYouTube ? "auto: true" : "auto: false").Replace("lines = 'large'", Config.Current.LimitVideoTo480 ? "lines = 'large'" : "lines = ''"));
        Ready = true;
        return web;
    }

    public void Open(string url) { if (Level is { } l) { Open(url, l); return; } Post(w => { State = null; quiet = false; startAt = null; w.IsMuted = muted; w.Navigate(url); return Task.CompletedTask; }); }
    /// Shows a page of our own; an empty one ends whatever ran.
    public void Page(string html) => Post(w => { own = html != ""; State = null; w.IsMuted = muted; w.NavigateToString(html); return Task.CompletedTask; }, html != ""); bool own;
    /// How loud videos are, 0 to 1; null leaves it to the page.
    public double? Level; double levelled = -9;
    /// Opens a video without its sound, until Sound is called.
    public void OpenQuiet(string url) => Post(w => { State = null; startAt = null; w.IsMuted = quiet = true; w.Navigate(url); return Task.CompletedTask; });
    public void Sound(double? volume) { if ((volume ?? Level) is { } v) { Level = v; Call(string.Create(CultureInfo.InvariantCulture, $"volume({v:0.###})")); } Post(async w => { await Task.Delay(120); quiet = false; w.IsMuted = muted; }, false); }
    bool quiet; public bool Quiet => quiet;
    /// Opens a video that starts as loud as asked, 0 to 1. Until that is set nothing is heard; if the page never says it plays, for 8 seconds at most.
    public void Open(string url, double volume) => Post(w =>
    {
        Level = volume; State = null; quiet = false; startAt = volume; w.IsMuted = true; w.Navigate(url); _ = Task.Delay(8000).ContinueWith(_ => Post(x => { if (startAt is not null) { startAt = null; x.IsMuted = muted || quiet; } return Task.CompletedTask; }, false)); return Task.CompletedTask;
    });
    double? startAt; string noted = "";
    /// Stops the page while nobody looks at it, so a camera does not keep streaming.
    public void Sleep(bool unlessHeard = false) { asleep = true; Post(async w => { if (!asleep || Location != Parked || unlessHeard && w.IsDocumentPlayingAudio) return; controller!.IsVisible = false; w.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low; try { await w.TrySuspendAsync(); } catch (InvalidOperationException) { } }, false); }
    public void Wake() { asleep = false; Post(w => { if (w.IsSuspended) w.Resume(); w.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal; controller!.IsVisible = true; return Task.CompletedTask; }, false); }
    volatile bool asleep; double crashed = -99; string at = ""; public uint BrowserId { get; private set; }
    /// Ends the browser behind a page that is asleep; the next Open starts it again. A browser takes hundreds of megabytes.
    public void Shut() => ui.Post(_ =>
    {
        if (!asleep || Location != Parked || controller is null) return; Ready = false; State = null; init = null; controller.Close(); controller = null; Hide(); asleep = false;
    }, null);
    public void ShowOnDesktop(string url) { Open(url); Wake(); Post(w => { if (Location == Parked) ToggleOnDesktop(); return Task.CompletedTask; }); }
    public void OpenHome() => Post(w => { if (w.Source is "about:blank" or "") w.Navigate(Config.Current.VideoHomePage); return Task.CompletedTask; });
    public void GoBack() => Post(w => { if (w.CanGoBack) w.GoBack(); return Task.CompletedTask; }, false);
    /// Calls one of the functions PlayerScript.js puts in the page. userGesture lets the page accept it like a tap.
    public void Call(string js) => Post(w => w.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = "window.__ax&&__ax." + js, userGesture = true })), false);
    /// Runs a script and gives back its answer as JSON.
    public Task<string> Ask(string js) { var t = new TaskCompletionSource<string>(); Post(async w => { try { t.TrySetResult(await w.ExecuteScriptAsync(js)); } catch (Exception e) { t.TrySetResult("failed: " + e.Message); } }); return t.Task; }
    public void Eval(string js) => Post(w => w.ExecuteScriptAsync(js), false);
    public void Seek(double t) => Call(string.Create(CultureInfo.InvariantCulture, $"seek({t:0.##})"));
    public void Mute() { muted = true; Post(w => { w.IsMuted = true; return Task.CompletedTask; }, false); }

    /// The link on the clipboard, or null.
    public void CopiedLink(Action<string?> done) => ui.Post(_ =>
    {
        string text = ""; try { text = Clipboard.GetText().Trim(); } catch { }
        done(Uri.TryCreate(text, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? u.AbsoluteUri : null);
    }, null);

    /// Real touch input, so scrolling and tapping behave like a tablet.
    public void Touch(Deck.TouchPhase phase, int x, int y) => Post(w => w.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent",
        phase == Deck.TouchPhase.Up ? """{"type":"touchEnd","touchPoints":[]}"""
        : $$"""{"type":"{{(phase == Deck.TouchPhase.Down ? "touchStart" : "touchMove")}}","touchPoints":[{"x":{{(int)(x / zoom)}},"y":{{(int)(y / zoom)}}}]}"""), false); // the page counts in its own, zoomed pixels

    public void Type(string text) => Post(w => w.CallDevToolsProtocolMethodAsync("Input.insertText", JsonSerializer.Serialize(new { text })), false);
    public void Press(string key, int code) => Post(async w =>
    {
        string text = key == "Enter" ? "\r" : "";
        await w.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "keyDown", key, code = key, windowsVirtualKeyCode = code, text }));
        await w.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", JsonSerializer.Serialize(new { type = "keyUp", key, code = key, windowsVirtualKeyCode = code }));
    }, false);

    /// Puts the window on the desktop to sign in with the keyboard, or hides it again.
    public void ToggleOnDesktop() => Post(w =>
    {
        if (Location != Parked) { Park(); return Task.CompletedTask; }
        FormBorderStyle = FormBorderStyle.FixedToolWindow; ClientSize = new Size(800, 480);
        var a = Screen.PrimaryScreen!.WorkingArea; Location = new Point(a.Left + (a.Width - Width) / 2, a.Top + (a.Height - Height) / 2);
        if (w.IsSuspended) w.Resume(); asleep = false; controller!.IsVisible = true; Activate(); controller!.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        if (w.Source == "about:blank") w.Navigate(Config.Current.VideoHomePage);
        return Task.CompletedTask;
    });
    void Park() { FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(800, 480); Location = Parked; }

    /// Which video an address is about, however it is written.
    public static string Id(string url) => System.Text.RegularExpressions.Regex.Match(url, @"youtu\.?be.*?(?:[?&]v=|youtu\.be/|/shorts/|/live/)([\w-]+)|youtu\.be/([\w-]+)") is { Success: true } m ? m.Groups[1].Value + m.Groups[2].Value : url;
    /// youtu.be, shorts and watch links become a plain watch link starting at `time`; anything else is untouched.
    public static readonly string? StandIn = Environment.GetEnvironmentVariable("AX310_HOME");
    public static string Normalise(string url, double time)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return url;
        string host = u.Host.ToLowerInvariant(), id = "", list = ""; var q = System.Web.HttpUtility.ParseQueryString(u.Query);
        if (host == "youtu.be") id = u.AbsolutePath.Trim('/');
        else if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "music.youtube.com")
        {
            if (u.AbsolutePath == "/watch") { id = q["v"] ?? ""; list = q["list"] ?? ""; }
            else if (u.AbsolutePath.StartsWith("/shorts/")) id = u.AbsolutePath[8..].Trim('/');
        }
        if (id == "") return url;
        if (time < 1 && double.TryParse(q["t"]?.TrimEnd('s'), NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) time = t;
        return $"https://www.youtube.com/watch?v={Uri.EscapeDataString(id)}" + (list != "" ? "&list=" + Uri.EscapeDataString(list) : "") + (time >= 1 ? $"&t={(int)time}s" : "");
    }
}
