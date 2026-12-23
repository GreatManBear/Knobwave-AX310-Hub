using System.Globalization;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
namespace AX310Hub.Video;

public sealed record PlayerState(string Url, string Title, bool HasVideo, bool Filled, bool Typing, double Time, double Duration, bool Paused, double Rate, bool Ad, bool Captions)
{
    /// Where the text field being typed in ends, from the top of the page.
    public double TypingY { get; init; }
    public double At { get; init; } = Ui.Engine.Now;
    /// Reported about twice a second; run it forward in between.
    public double Position => Paused ? Time : Math.Min(Duration > 0 ? Duration : double.MaxValue, Time + (Ui.Engine.Now - At) * Rate);
}

/// A real 800x480 browser window parked off-screen. The deck shows it and its touches are sent into it.
/// Public members can be called from any thread.
public sealed class WebPlayer : Form
{
    static readonly Point Parked = new(-20000, -20000);
    readonly SynchronizationContext ui; Task<CoreWebView2>? init; CoreWebView2Controller? controller; bool muted; readonly double zoom;
    public nint CaptureHandle { get; private set; }
    public volatile bool Ready; public volatile string? Error; public volatile PlayerState? State;
    public event Action? Changed; public event Action<System.Text.Json.Nodes.JsonNode>? Home;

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
        catch (Exception e) { Error = e.Message; Log.Write("web player: " + e.Message); if (controller is null) init = null; Changed?.Invoke(); }
    }, null);

    async Task<CoreWebView2> Start()
    {
        Show(); CaptureHandle = Handle;
        // Keep rendering although no monitor shows the window; keep video out of overlays the capture handles poorly.
        var opt = new CoreWebView2EnvironmentOptions("--disable-features=CalculateNativeWinOcclusion --disable-direct-composition-video-overlays --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --autoplay-policy=no-user-gesture-required");
        var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AX310Hub", Environment.GetEnvironmentVariable("AX310_TEST") is null or "google" ? "WebView2" : "WebView2-test"), opt);
        controller = await env.CreateCoreWebView2ControllerAsync(Handle);
        controller.ShouldDetectMonitorScaleChanges = false; controller.RasterizationScale = 1; controller.ZoomFactor = zoom; controller.Bounds = new Rectangle(0, 0, 800, 480);
        var web = controller.CoreWebView2; web.IsMuted = muted;
        web.NewWindowRequested += (_, e) => { e.Handled = true; web.Navigate(e.Uri); };
        web.WebMessageReceived += (_, e) =>
        {
            if (e.Source.StartsWith("https://home.google.com/") && e.WebMessageAsJson.StartsWith("{\"home\"")) { try { Home?.Invoke(System.Text.Json.Nodes.JsonNode.Parse(e.WebMessageAsJson)!["home"]!); } catch (Exception x) when (x is JsonException or InvalidOperationException or KeyNotFoundException) { Log.Write("google home page: " + x.Message); } return; }
            try { State = JsonSerializer.Deserialize<PlayerState>(e.WebMessageAsJson, Config.Json); } catch (JsonException) { return; }
            Changed?.Invoke();
        };
        static string Script(string name) { using var r = new StreamReader(typeof(WebPlayer).Assembly.GetManifestResourceStream(name)!); return r.ReadToEnd(); }
        await web.AddScriptToExecuteOnDocumentCreatedAsync(Script("HomeScript.js").Replace("dry = false", Environment.GetEnvironmentVariable("AX310_TEST") is null || StandIn is not null ? "dry = false" : "dry = true"));
        if (StandIn is not null) web.SetVirtualHostNameToFolderMapping("home.google.com", StandIn, CoreWebView2HostResourceAccessKind.Allow);
        await web.AddScriptToExecuteOnDocumentCreatedAsync(Script("PlayerScript.js").Replace("auto: true", Config.Current.AutoFullscreenYouTube ? "auto: true" : "auto: false"));
        Ready = true;
        return web;
    }

    public void Open(string url) => Post(w => { State = null; w.Navigate(url); return Task.CompletedTask; });
    /// Stops the page while nobody looks at it, so a camera does not keep streaming.
    public void Sleep() => Post(async w => { if (Location != Parked) return; controller!.IsVisible = false; try { await w.TrySuspendAsync(); } catch (InvalidOperationException) { } }, false);
    public void Wake() => Post(w => { if (w.IsSuspended) w.Resume(); controller!.IsVisible = true; return Task.CompletedTask; }, false);
    public void ShowOnDesktop(string url) { Open(url); Wake(); Post(w => { if (Location == Parked) ToggleOnDesktop(); return Task.CompletedTask; }); }
    public void OpenHome() => Post(w => { if (w.Source is "about:blank" or "") w.Navigate(Config.Current.VideoHomePage); return Task.CompletedTask; });
    public void GoBack() => Post(w => { if (w.CanGoBack) w.GoBack(); return Task.CompletedTask; }, false);
    /// Calls one of the functions PlayerScript.js puts in the page. userGesture lets the page accept it like a tap.
    public void Call(string js) => Post(w => w.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new { expression = "window.__ax&&__ax." + js, userGesture = true })), false);
    public void Eval(string js) => Post(w => w.ExecuteScriptAsync(js), false);
    /// Runs a script that answers [from x, to x, y] and drags the mouse along it, for sliders that ignore anything else.
    public void Drag(string js) => Post(async w =>
    {
        if (JsonSerializer.Deserialize<double[]?>(await w.ExecuteScriptAsync(js)) is not { Length: 3 } p) return;
        Task Mouse(string type, double x, string button) => w.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", JsonSerializer.Serialize(new { type, x, y = p[2], button, buttons = type == "mouseReleased" ? 0 : 1, clickCount = 1 }));
        await Mouse("mousePressed", p[0], "left"); for (int i = 1; i <= 8; i++) { await Mouse("mouseMoved", p[0] + (p[1] - p[0]) * i / 8, "left"); await Task.Delay(16); } await Mouse("mouseReleased", p[1], "left");
    }, false);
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
        Activate(); controller!.MoveFocus(CoreWebView2MoveFocusReason.Programmatic);
        if (w.Source == "about:blank") w.Navigate(Config.Current.VideoHomePage);
        return Task.CompletedTask;
    });
    void Park() { FormBorderStyle = FormBorderStyle.None; ClientSize = new Size(800, 480); Location = Parked; }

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
