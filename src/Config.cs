using System.Text.Json;
namespace Knobwave;

/// User settings, stored as JSON in %APPDATA%\Knobwave and reloaded when the files change.
public sealed class Config
{
    public int VolumeStepPercent { get; set; } = 2;
    /// Pictures a second. Set by eye under Lights > Screen > Picture timing.
    public double MaxFps { get; set; } = 30;
    /// Keep every picture on that exact beat.
    public bool SteadyPictures { get; set; } = false;
    /// How loud videos on the deck are, 0 to 1: learned from the browser on the PC.
    public double? VideoVolume { get; set; }
    public int JpegQuality { get; set; } = 90;
    /// Compress only what changed on the screen, with Knobwave's own JPEG writer. Off: SkiaSharp's, for all of it, every time.
    public bool FastPictures { get; set; } = true;
    /// 25..100
    public int ScreenBrightness { get; set; } = 100;
    /// mixer | video | hub | home | security | pc
    public string StartPage { get; set; } = "mixer";
    /// Tabs you do not use: "home", "security", "pc", "apps". Read when the app starts.
    public List<string> HiddenTabs { get; set; } = [];
    /// auto, google, homeassistant or both.
    public string SmartHome { get; set; } = "auto";
    /// auto (from Windows' region), metric or imperial.
    public string Units { get; set; } = "auto";
    /// What knobs 3 to 6 are for: a program's name without .exe ("chrome"), "game" for the game that runs, or "" for any app.
    /// Easier on the deck: tap an app's icon in the mixer.
    public List<string> KnobApps { get; set; } = ["", "", "game", ""];
    /// Before 1.2: moved to KnobApps.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<string>? PinnedApps { get; set; }
    public List<string> HiddenApps { get; set; } = [];
    /// Process name -> label
    public Dictionary<string, string> AppNames { get; set; } = new() { ["msedgewebview2"] = "Web player" };
    public string VideoHomePage { get; set; } = "https://www.youtube.com/";
    /// YouTube at 480p at most: the deck shows no more, and it saves work and data.
    public bool LimitVideoTo480 { get; set; } = true;
    public bool AutoFullscreenYouTube { get; set; } = true;
    /// Yahoo Finance symbols. TSX tickers end in .TO
    public List<Quoted> Watchlist { get; set; } =
        [new("^GSPC", "S&P 500"), new("^IXIC", "Nasdaq"), new("EURUSD=X", "EUR / USD"), new("BTC-USD", "Bitcoin")];
    /// What the deck can say through a doorbell or camera with a speaker.
    public List<string> Replies { get; set; } = ["We'll be right there.", "Please leave it at the door.", "Sorry, we can't come to the door right now."];
    /// Websites with a button on the Security page: [{ "name": "...", "url": "https://..." }]
    public List<Ui.Site> SecuritySites { get; set; } = [];
    /// RSS or Atom addresses. google:top and google:business are Google News for this PC's region.
    public List<string> NewsFeeds { get; set; } = ["google:top"];
    public List<string> MarketFeeds { get; set; } = ["google:business", "https://www.cnbc.com/id/100003114/device/rss/rss.html", "https://feeds.content.dowjones.io/public/rss/mw_bulletins"];
    /// Also headlines about the watchlist.
    public bool StockNews { get; set; } = true;
    /// Amber, Coral, Mint, Ice, Violet or Paper. Also colours the buttons, knob rings and light strip.
    public string Theme { get; set; } = "Amber";
    /// Wave, Steady, Pulse, Blink, Rainbow pulse, Rainbow blink, Music, Windows, Off or Leave as is.
    public string LightStrip { get; set; } = "Wave";
    /// Harmony, Wave, Page, Steady, Pulse, Music or Off
    public string ButtonLights { get; set; } = "Harmony";
    /// Snake (crawls from knob to knob, and on through buttons and strip where those are on Wave), Wave (a rainbow turning inside each dial), Ripple, Drift, Rainbow, Steady, Pulse, Music or Off. While you turn a knob its ring shows the volume.
    public string RingLights { get; set; } = "Snake";
    /// "#RRGGBB", or empty for the theme colour.
    public string StripColour { get; set; } = "";
    public string ButtonColour { get; set; } = "";
    public string RingColour { get; set; } = "";
    /// 1..10
    public int LightSpeed { get; set; } = 5;
    /// 10..100
    public int LightBrightness { get; set; } = 100;
    public bool RedWhenMuted { get; set; } = true;
    /// The Apps tab: [{ "name": "...", "do": "..." }]. See Buttons and apps on the tray menu.
    public List<Ui.Tile>? Tiles { get; set; }
    /// Minutes without a touch on the deck until the screen saver (time, weather, markets, headlines), whatever the PC does. It also comes with the
    /// dimming below, and never over a video on the deck. 0 = no screen saver.
    public int IdleClockMinutes { get; set; } = 1;
    /// Switches the deck off with the PC's screens or on LumaGuard's Good night.
    public bool RestWhenAway { get; set; } = true;
    /// Dims after this many minutes without use, 0 = never. A video on the PC or the deck counts as use. And how far.
    public double DimAfterMinutes { get; set; } = 5;
    public int DimToPercent { get; set; } = 30;
    /// Dim the screen even while the PC is in use: only touching the deck counts. The lights stay as they are until nobody is there.
    public bool DimWhileInUse { get; set; }
    public string WhenOff { get; set; } = "picture"; // or "dark"
    /// What the four buttons do. Empty press = the usual page (or play / pause). Any action of a tile works here.
    public string PressMixerButton { get; set; } = "";
    public string PressVideoButton { get; set; } = "";
    public string PressHubButton { get; set; } = "";
    public string PressPlayButton { get; set; } = "";
    public string HoldMixerButton { get; set; } = "mutemic";
    public string HoldVideoButton { get; set; } = "chrome";
    public string HoldHubButton { get; set; } = "clock";
    public string HoldPlayButton { get; set; } = "next";
    /// Home Assistant ids to put first, e.g. "light.desk", or Google ones as "light.Kitchen/Lamp".
    public List<string> HomeFavourites { get; set; } = [];
    /// Locks and doors that asked for a PIN. The hub adds them by itself; PINs are never stored.
    public List<string> PinDevices { get; set; } = [];
    /// For the weather, e.g. "London". Empty = where Windows says this PC is, to about 10 km, if you allow it. "off" = no weather.
    public string City { get; set; } = "";
    public int QuoteRefreshSeconds { get; set; } = 60;
    public int NewsRefreshMinutes { get; set; } = 5;

    public record Quoted(string Symbol, string Name);

    public static readonly string Dir = Environment.GetEnvironmentVariable("AX310_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Knobwave");
    public static readonly string FilePath = Path.Combine(Dir, "config.json");
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static volatile Config Current = new();
    static FileSystemWatcher? watcher;
    public static event Action? Changed;

    /// The app was called AX310 Hub and then Sixdeck: bring its settings and sign-ins along, newest first.
    static void MoveOld()
    {
        if (Environment.GetEnvironmentVariable("AX310_DIR") is not null) return;
        foreach (var name in new[] { "Six" + "deck", "AX310" + "Hub" })
            foreach (var (root, item) in new[] { (Environment.SpecialFolder.ApplicationData, ""), (Environment.SpecialFolder.LocalApplicationData, "WebView2") })
            {
                string old = Path.Combine(Environment.GetFolderPath(root), name, item).TrimEnd('\\'), now = Path.Combine(Environment.GetFolderPath(root), "Knobwave", item).TrimEnd('\\');
                try { if (Directory.Exists(old) && !Directory.Exists(now)) { if (item != "") Directory.CreateDirectory(Path.GetDirectoryName(now)!); Directory.Move(old, now); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Directory.CreateDirectory(Dir); Log.Write("old settings not moved: " + e.Message); }
            }
    }

    public static void Init()
    {
        MoveOld();
        Directory.CreateDirectory(Dir);
        if (!File.Exists(FilePath)) File.WriteAllText(FilePath, JsonSerializer.Serialize(new Config(), Json));
        Load();
        watcher = new FileSystemWatcher(Dir, "config.json") { EnableRaisingEvents = true };
        watcher.Changed += (_, _) => { Thread.Sleep(200); Load(); };
        watcher.Renamed += (_, _) => { Thread.Sleep(200); Load(); };
    }

    static volatile string written = "";
    public static void Save() { try { string s = JsonSerializer.Serialize(Current, Json); written = s; File.WriteAllText(FilePath, s); } catch (Exception e) { Log.Write("config.json not saved: " + e.Message); } }

    static void Load()
    {
        try
        {
            string text = File.ReadAllText(FilePath); if (text == written) { Changed?.Invoke(); return; } // our own save: a finger may already be changing the next thing
            var c = JsonSerializer.Deserialize<Config>(text, Json);
            if (c is null) return;
            c.MaxFps = Math.Clamp(c.MaxFps, 5, 60);
            var asked = c.KnobApps ?? []; if (c.PinnedApps is { Count: > 0 } old && !asked.Any(Audio.KnobPlan.Pin)) asked = [.. old, .. asked.Skip(old.Count)];
            c.PinnedApps = null; var knobs = asked.Take(4).Select(k => k.Trim().ToLowerInvariant()).Select(k => k.EndsWith(".exe") ? k[..^4] : k).ToList(); while (knobs.Count < 4) knobs.Add("");
            for (int i = 1; i < 4; i++) if (knobs[i] != "" && knobs.IndexOf(knobs[i]) < i) knobs[i] = ""; c.KnobApps = knobs;
            c.LightSpeed = Math.Clamp(c.LightSpeed, 1, 10); c.LightBrightness = Math.Clamp(c.LightBrightness, 10, 100);
            c.JpegQuality = Math.Clamp(c.JpegQuality, 40, 95);
            c.VolumeStepPercent = Math.Clamp(c.VolumeStepPercent, 1, 20);
            c.ScreenBrightness = Math.Clamp(c.ScreenBrightness, 25, 100); if (!c.RestWhenAway && !text.Contains("dimWhileInUse", StringComparison.OrdinalIgnoreCase)) c.DimAfterMinutes = 0; /* it used to switch off both */ c.DimAfterMinutes = Math.Clamp(c.DimAfterMinutes, 0, 600); c.DimToPercent = Math.Clamp(c.DimToPercent, 5, 100);
            c.QuoteRefreshSeconds = Math.Max(20, c.QuoteRefreshSeconds);
            c.NewsRefreshMinutes = Math.Max(2, c.NewsRefreshMinutes);
            // Settings added by an update get written out so they are there to edit.
            if (!text.Contains("\"marketFeeds\"")) { if (c.NewsFeeds is ["https://www.cbc.ca/webfeed/rss/rss-topstories"] or ["https://feeds.bbci.co.uk/news/world/rss.xml"]) c.NewsFeeds = new Config().NewsFeeds; if (c.NewsRefreshMinutes == 10) c.NewsRefreshMinutes = 5; } // the old single feed
            if (!text.Contains("\"marketFeeds\"")) File.WriteAllText(FilePath, JsonSerializer.Serialize(c, Json));
            written = ""; Current = c; Changed?.Invoke();
        }
        catch (Exception e) { Log.Write("config.json not loaded, keeping previous settings: " + e.Message); }
    }
}

public static class Log
{
    static readonly object gate = new();
    public static readonly string FilePath = Path.Combine(Config.Dir, "log.txt");
    public static void Write(string s)
    {
        lock (gate)
            try
            {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Delete(FilePath);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {s}\r\n");
            }
            catch { }
    }
}
