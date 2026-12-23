using System.Text.Json;
namespace Sixdeck;

/// User settings, stored as JSON in %APPDATA%\Sixdeck and reloaded when the files change.
public sealed class Config
{
    public int VolumeStepPercent { get; set; } = 2;
    public int MaxFps { get; set; } = 30;
    public int JpegQuality { get; set; } = 90;
    /// 25..100
    public int ScreenBrightness { get; set; } = 100;
    /// mixer | video | hub | home | security | pc
    public string StartPage { get; set; } = "mixer";
    /// Tabs you do not use: "home", "security", "pc". Read when the app starts.
    public List<string> HiddenTabs { get; set; } = [];
    /// auto, google, homeassistant or both.
    public string SmartHome { get; set; } = "auto";
    /// auto (from Windows' region), metric or imperial.
    public string Units { get; set; } = "auto";
    /// Process names (no .exe) that always get the first mixer slots, in this order.
    public List<string> PinnedApps { get; set; } = [];
    public List<string> HiddenApps { get; set; } = [];
    /// Process name -> label
    public Dictionary<string, string> AppNames { get; set; } = new() { ["msedgewebview2"] = "Web player" };
    public string VideoHomePage { get; set; } = "https://www.youtube.com/";
    public bool AutoFullscreenYouTube { get; set; } = true;
    /// Yahoo Finance symbols. TSX tickers end in .TO
    public List<Quoted> Watchlist { get; set; } =
        [new("^GSPC", "S&P 500"), new("^IXIC", "Nasdaq"), new("EURUSD=X", "EUR / USD"), new("BTC-USD", "Bitcoin")];
    /// What the deck can say through a doorbell or camera with a speaker.
    public List<string> Replies { get; set; } = ["We'll be right there.", "Please leave it at the door.", "Sorry, we can't come to the door right now."];
    /// Websites with a button on the Security page: [{ "name": "...", "url": "https://..." }]
    public List<Ui.Site> SecuritySites { get; set; } = [];
    public List<string> NewsFeeds { get; set; } = ["https://feeds.bbci.co.uk/news/world/rss.xml"];
    /// Amber, Coral, Mint, Ice, Violet or Paper. Also colours the buttons, knob rings and light strip.
    public string Theme { get; set; } = "Amber";
    /// Colour, Pulse, Rainbow, Off or Leave as is.
    public string LightStrip { get; set; } = "Colour";
    /// Minutes untouched before the clock shows (never over a video). 0 = never.
    public int IdleClockMinutes { get; set; } = 15;
    /// Held for half a second: mutemic, chrome, lock, next, previous, screensoff, clock, or a program/link to open.
    public string WhenOff { get; set; } = "picture"; // or "dark"
    public string HoldMixerButton { get; set; } = "mutemic";
    public string HoldVideoButton { get; set; } = "chrome";
    public string HoldHubButton { get; set; } = "clock";
    public string HoldPlayButton { get; set; } = "next";
    /// Home Assistant ids to put first, e.g. "light.desk", or Google ones as "light.Kitchen/Lamp".
    public List<string> HomeFavourites { get; set; } = [];
    /// Locks and doors that asked for a PIN. The hub adds them by itself; PINs are never stored.
    public List<string> PinDevices { get; set; } = [];
    /// For the temperature beside the clock, e.g. "London". Empty = off.
    public string City { get; set; } = "";
    public int QuoteRefreshSeconds { get; set; } = 60;
    public int NewsRefreshMinutes { get; set; } = 10;

    public record Quoted(string Symbol, string Name);

    public static readonly string Dir = Environment.GetEnvironmentVariable("AX310_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sixdeck");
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

    /// The app was called AX310 Hub at first: bring its settings and sign-ins along.
    static void MoveOld()
    {
        if (Environment.GetEnvironmentVariable("AX310_DIR") is not null) return;
        foreach (var (root, item) in new[] { (Environment.SpecialFolder.ApplicationData, ""), (Environment.SpecialFolder.LocalApplicationData, "WebView2") })
        {
            string old = Path.Combine(Environment.GetFolderPath(root), "AX310" + "Hub", item), now = Path.Combine(Environment.GetFolderPath(root), "Sixdeck", item);
            try { if (Directory.Exists(old) && !Directory.Exists(now)) { if (item != "") Directory.CreateDirectory(Path.GetDirectoryName(now)!); Directory.Move(old.TrimEnd('\\'), now.TrimEnd('\\')); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Directory.CreateDirectory(Dir); Log.Write("old settings not moved: " + e.Message); }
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

    public static void Save() { try { File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Json)); } catch (Exception e) { Log.Write("config.json not saved: " + e.Message); } }

    static void Load()
    {
        try
        {
            var c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath), Json);
            if (c is null) return;
            c.MaxFps = Math.Clamp(c.MaxFps, 5, 60);
            c.JpegQuality = Math.Clamp(c.JpegQuality, 40, 95);
            c.VolumeStepPercent = Math.Clamp(c.VolumeStepPercent, 1, 20);
            c.ScreenBrightness = Math.Clamp(c.ScreenBrightness, 25, 100);
            c.QuoteRefreshSeconds = Math.Max(20, c.QuoteRefreshSeconds);
            c.NewsRefreshMinutes = Math.Max(2, c.NewsRefreshMinutes);
            // Settings added by an update get written out so they are there to edit.
            if (!File.ReadAllText(FilePath).Contains("\"smartHome\"")) File.WriteAllText(FilePath, JsonSerializer.Serialize(c, Json));
            Current = c; Changed?.Invoke();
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
