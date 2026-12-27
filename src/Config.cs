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
    /// Colours as sharp as the brightness (4:4:4 instead of 4:2:0), and a fine grain in shades, which the deck shows in 65,000 colours. Both are compared under Picture timing; together they looked best on the deck. Videos and animations go without the first: their files would take too long to send.
    public bool SharpColours { get; set; } = true;
    public bool SmoothShades { get; set; } = true;
    /// Compress only what changed on the screen, with Knobwave's own JPEG writer. Off: SkiaSharp's, for all of it, every time.
    public bool FastPictures { get; set; } = true;
    /// 25..100
    public int ScreenBrightness { get; set; } = 100;
    /// mixer | video | hub | home | security | pc
    public string StartPage { get; set; } = "mixer";
    /// Tabs you do not use: "home", "security", "pc", "apps". Easier on the deck: hold a tab.
    public List<string> HiddenTabs { get; set; } = [];
    /// The tabs from left to right. Easier on the deck: hold one.
    public List<string> TabOrder { get; set; } = [];
    /// The Inbox tab: what Windows' notifications show (mail, messages, alerts). Read on this PC only, and only while this is on.
    public bool Notices { get; set; }
    /// When one arrives: text, app (says only which program) or count (only the number on the tab).
    public string NoticeCards { get; set; } = "text";
    /// Programs the Inbox leaves out, by the name they show.
    public List<string> NoticesHidden { get; set; } = [];
    /// Up to when the Inbox was looked at.
    public DateTimeOffset NoticesSeen { get; set; }
    /// auto, google, homeassistant or both.
    public string SmartHome { get; set; } = "auto";
    /// Google Home has shown devices before, so it stays when Home Assistant joins.
    public bool GoogleSeen { get; set; }
    /// Things of the home the deck leaves out, by id; * stands for anything: "button.bed_program_*".
    public List<string> HomeHidden { get; set; } = [];
    /// auto (from Windows' region), metric or imperial.
    public string Units { get; set; } = "auto";
    /// What knobs 3 to 6 are for: a program's name without .exe ("chrome"), "game" for the game that runs, or "" for any app.
    /// Easier on the deck: tap an app's icon in the mixer.
    public List<string> KnobApps { get; set; } = ["", "", "game", ""];
    /// Before 1.2: moved to KnobApps.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<string>? PinnedApps { get; set; }
    public List<string> HiddenApps { get; set; } = [];
    /// Sets of volumes, made under Settings > Audio. "game", "voice" and "*" stand for the game that runs, calls and everything else; -1 is muted.
    public List<Audio.Preset> Presets { get; set; } = Audio.Presets.Starters;
    /// The preset that counts while a game runs, or empty.
    public string GamePreset { get; set; } = "";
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
    /// The Deals list, next to the headlines: RSS or Atom addresses, and websites that open on the deck itself.
    public List<string> DealFeeds { get; set; } = [];
    public List<Ui.Site> DealSites { get; set; } = [];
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
    /// The deck lights its rings in the ring colour by itself when it powers on, before Knobwave runs. This is stored on the deck.
    public bool StartLights { get; set; }
    /// The Apps tab: [{ "name": "...", "do": "..." }]. See Settings on the tray menu.
    public List<Ui.Tile>? Tiles { get; set; }
    /// Several actions in a row, for a button or a tile as "macro:Name". Made under Settings > Macros.
    public List<Ui.Macro> Macros { get; set; } = [];
    /// Minutes without a touch on the deck until the screen saver (time, weather, markets, headlines), whatever the PC does. It also comes with the
    /// dimming below, and never over a video on the deck. 0 = no screen saver.
    public int IdleClockMinutes { get; set; } = 1;
    /// Asks GitHub once a day whether there is a newer version. Nothing is downloaded.
    public bool LookForUpdates { get; set; } = true;
    /// The version the deck has told about. Each one is told once, ever.
    public string UpdateTold { get; set; } = "";
    /// Switches the deck off with the PC's screens or on LumaGuard's Good night.
    public bool RestWhenAway { get; set; } = true;
    /// Dims after this many minutes without use, 0 = never. A video on the PC or the deck counts as use. And how far.
    public double DimAfterMinutes { get; set; } = 5;
    public int DimToPercent { get; set; } = 30;
    /// Dim the screen even while the PC is in use: only touching the deck counts. The lights stay as they are until nobody is there.
    public bool DimWhileInUse { get; set; }
    /// The screen saver shows your photos and animations instead, each for this long (86400 = one a night). Empty folder name = Pictures\Knobwave.
    public bool SaverPhotos { get; set; }
    public int PhotoSeconds { get; set; } = 30;
    public string PhotoFolder { get; set; } = "";
    /// What stays on the deck while the PC is off or asleep, or Knobwave is closed. Screen: dark, picture, photo or own. Lights: off, colour (the rings) or keep.
    public string WhenOff { get; set; } = "picture";
    public string LightsWhenOff { get; set; } = "off";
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
    /// A line on the deck when something on the watchlist has moved this many percent in a day, and again at each multiple. 0 = never.
    public double PriceAlertPercent { get; set; } = 3;
    /// Shows the camera when a doorbell in Home Assistant rings.
    public bool DoorbellPopup { get; set; } = true;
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
        if (!File.Exists(FilePath) && !File.Exists(Good)) Write(FilePath, JsonSerializer.Serialize(new Config(), Json));
        if (Load()) try { string now = File.ReadAllText(FilePath); if (!File.Exists(Good) || File.ReadAllText(Good) != now) Write(Good, now); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("copy of the settings: " + e.Message); }
        else if (File.Exists(Good))
        {   // cut off by a crash, or a typing mistake: starting with nothing would lose everything at the next change
            Log.Write("config.json is damaged: the settings of the last start are back, the damaged file is config.damaged.json"); try { if (File.Exists(FilePath)) File.Copy(FilePath, Path.Combine(Dir, "config.damaged.json"), true); Write(FilePath, File.ReadAllText(Good)); Load(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write("settings: " + e.Message); }
        }
        watcher = new FileSystemWatcher(Dir, "config.json") { EnableRaisingEvents = true };
        watcher.Changed += (_, _) => { Thread.Sleep(200); Load(); };
        watcher.Renamed += (_, _) => { Thread.Sleep(200); Load(); };
    }

    static string Good => Path.Combine(Dir, "config.good.json"); static readonly object saving = new();
    /// All or nothing: a new file takes the place of the old one only once it is on the disk.
    public static void Write(string path, string text) => Write(path, System.Text.Encoding.UTF8.GetBytes(text));
    public static void Write(string path, byte[] data)
    {
        lock (saving)
        {
            string fresh = path + ".new"; using (var f = File.Create(fresh)) { f.Write(data); f.Flush(true); }
            for (int i = 0; ; i++) try { File.Move(fresh, path, true); return; } catch (Exception e) when (i < 10 && e is IOException or UnauthorizedAccessException) { Thread.Sleep(20); } // somebody is reading it
        }
    }
    static volatile string written = "";
    public static void Save() { try { string s = JsonSerializer.Serialize(Current, Json); lock (saving) { written = s; Write(FilePath, s); } } catch (Exception e) { Log.Write("config.json not saved: " + e.Message); } }

    static bool Load()
    {
        try
        {
            string text; bool ours; lock (saving) { text = File.ReadAllText(FilePath); ours = text == written; } if (ours) { Changed?.Invoke(); return true; } // our own save: a finger may already be changing the next thing
            var c = JsonSerializer.Deserialize<Config>(text, Json);
            if (c is null) return false;
            c.MaxFps = Math.Clamp(c.MaxFps, 5, 60);
            var asked = c.KnobApps ?? []; if (c.PinnedApps is { Count: > 0 } old && !asked.Any(Audio.KnobPlan.Pin)) asked = [.. old, .. asked.Skip(old.Count)];
            c.PinnedApps = null; var knobs = asked.Take(4).Select(k => k.Trim().ToLowerInvariant()).Select(k => k.EndsWith(".exe") ? k[..^4] : k).ToList(); while (knobs.Count < 4) knobs.Add("");
            for (int i = 1; i < 4; i++) if (knobs[i] != "" && knobs.IndexOf(knobs[i]) < i) knobs[i] = ""; c.KnobApps = knobs;
            c.LightSpeed = Math.Clamp(c.LightSpeed, 1, 10); c.LightBrightness = Math.Clamp(c.LightBrightness, 10, 100);
            c.JpegQuality = Math.Clamp(c.JpegQuality, 40, 95);
            c.VolumeStepPercent = Math.Clamp(c.VolumeStepPercent, 1, 20);
            c.ScreenBrightness = Math.Clamp(c.ScreenBrightness, 25, 100); if (!c.RestWhenAway && !text.Contains("dimWhileInUse", StringComparison.OrdinalIgnoreCase)) c.DimAfterMinutes = 0; /* it used to switch off both */ c.DimAfterMinutes = Math.Clamp(c.DimAfterMinutes, 0, 600); c.DimToPercent = Math.Clamp(c.DimToPercent, 5, 100);
            c.WhenOff = c.WhenOff?.ToLowerInvariant() is ("dark" or "photo" or "own") and var off ? off : "picture"; c.LightsWhenOff = c.LightsWhenOff?.ToLowerInvariant() is ("colour" or "keep") and var lit ? lit : "off";
            if (c.WhenOff == "picture" && !text.Contains("lightsWhenOff", StringComparison.OrdinalIgnoreCase)) c.WhenOff = Ui.Standby.HasOwn ? "own" : c.SaverPhotos ? "photo" : "picture"; // it used to choose by itself
            c.Presets = [.. (c.Presets ?? []).Where(p => !string.IsNullOrWhiteSpace(p?.Name))]; c.GamePreset ??= "";
            c.QuoteRefreshSeconds = Math.Max(20, c.QuoteRefreshSeconds);
            c.NewsRefreshMinutes = Math.Max(2, c.NewsRefreshMinutes);
            // Settings added by an update get written out so they are there to edit.
            if (!text.Contains("\"marketFeeds\"")) { if (c.NewsFeeds is ["https://www.cbc.ca/webfeed/rss/rss-topstories"] or ["https://feeds.bbci.co.uk/news/world/rss.xml"]) c.NewsFeeds = new Config().NewsFeeds; if (c.NewsRefreshMinutes == 10) c.NewsRefreshMinutes = 5; } // the old single feed
            if (!text.Contains("\"marketFeeds\"")) Write(FilePath, JsonSerializer.Serialize(c, Json));
            written = ""; Current = c; Changed?.Invoke(); return true;
        }
        catch (Exception e) { Log.Write("config.json not loaded, keeping previous settings: " + e.Message); return false; }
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
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 1_000_000) File.Move(FilePath, Path.Combine(Config.Dir, "log.old.txt"), true);
                File.AppendAllText(FilePath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {s}\r\n");
            }
            catch { }
    }
}
