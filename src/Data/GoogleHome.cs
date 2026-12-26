using System.Text.Json;
using System.Text.Json.Nodes;
using Knobwave.Video;
namespace Knobwave.Data;

/// Google Home through its own website, signed in once in the hub's browser. The page runs only while the Home or
/// Security page is showing. It is not an official API, so a redesign by Google can break it (Video/HomeScript.js).
public sealed class GoogleHome : ISmartHome
{
    /// AX310_HOME: a folder with a stand-in page, for tests.
    static readonly string Url = "https://home.google.com/" + (WebPlayer.StandIn is null ? "login" : "index.html"); public readonly WebPlayer Web; int users; bool opened; double sleptAt; string? camera;
    public IReadOnlyList<Entity> Entities { get; private set; } = []; public bool Connected { get; private set; } public bool CameraLive { get; private set; }
    public volatile Command? Last; Command? ISmartHome.Last => Last;
    public bool SignedOut => Web.State?.Url.StartsWith("https://accounts.google.") == true || Web.State?.Url.Contains("home.google.com/") == true && Web.State.Url.Contains("/welcome");
    public string Status => Web.Error is { } x ? "Google Home: " + x : SignedOut ? "Sign in to Google Home on your PC" : "Opening Google Home…";
    public event Action? Changed; public event Action<string>? Said;
    /// What the camera on screen can do: sound to hear, a speaker to talk through.
    public (bool Sound, bool Talk, bool Hearing, bool Talking) Call { get; private set; }
    public void Hear(bool on) => Js($"hear({B(on)})");
    /// The microphone is on only between these two.
    public void Talk(bool on) { Web.AllowMicUntil = on ? Ui.Engine.Now + 10 : 0; Js(on ? "talk()" : "hush()"); }
    /// Speaks a text through the camera with the voice Windows uses.
    public async Task Say(string text)
    {
        using var voice = new Windows.Media.SpeechSynthesis.SpeechSynthesizer(); using var wav = await voice.SynthesizeTextToStreamAsync(text); using var all = new MemoryStream(); await wav.AsStreamForRead().CopyToAsync(all); Js($"say('{Convert.ToBase64String(all.ToArray())}')");
    }

    public GoogleHome(WebPlayer web) { Web = web; web.Home += Read; web.Changed += () => Changed?.Invoke(); }

    /// Pages call this as they come and go.
    public void Use(bool on)
    {
        users += on ? 1 : -1;
        if (on && users == 1 && awake) Js("refresh()");
        else if (on && users == 1)
        {
            awake = true; Web.Wake(); if (!opened || Ui.Engine.Now - sleptAt > 600) { opened = true; Web.Open(Url); } else Js("refresh()"); // a page that slept for long may have lost its sign-in
        }
        else if (!on && users == 0) { ShowCamera(null); sleptAt = Ui.Engine.Now; Rest(); }
    }
    public bool Awake => awake;
    volatile bool awake; int naps; /// Tests shorten it.
    public static TimeSpan Nap = TimeSpan.FromMinutes(10);
    /// The page sleeps while nobody looks, but not before a lock or door that was just pressed has reported back.
    void Rest()
    {
        if (users > 0 || !awake || Last is { Item.Sensitive: true, Reply: Reply.Sending or Reply.Sent } && Ui.Engine.Now - sentAt < 120 || Entities.Any(e => e.Sensitive && e.State is "unlocking" or "locking" or "opening" or "closing") && Ui.Engine.Now - sentAt < 120) return;
        awake = false; Web.Sleep(); int mine = ++naps; // after ten minutes the page would be loaded anew anyway, so its browser can go
        _ = Task.Delay(Config.Current.SmartHome.Equals("homeassistant", StringComparison.OrdinalIgnoreCase) ? Nap / 5 : Nap).ContinueWith(_ => { if (!awake && mine == naps) { opened = false; Web.Shut(); } });
    }
    /// Fills the hidden page with this camera's live picture; null puts the page back.
    public void ShowCamera(string? id) { if (id == camera) return; camera = id; Js($"camera({JsonSerializer.Serialize(id)})"); }

    void Read(JsonNode n)
    {
        if ((string?)n["did"] is { } did) { Log.Write("google home: " + did); return; }
        if ((string?)n["said"] is { } said) { Said?.Invoke(said); return; }
        if (n["exchange"] is JsonObject x) { _ = Exchange((int)x["id"]!, (string)x["url"]!, (string)x["token"]!, (string)x["body"]!); return; }
        if (n["reply"] is JsonObject r)
        {
            if (Last is { } sent && sent.No == (int)r["no"]! && Enum.TryParse<Reply>((string?)r["reply"], true, out var how)) { Last = sent with { Reply = how, Note = (string?)r["note"] ?? "" }; if (how is not (Reply.Sent or Reply.Done)) Log.Write($"google home: {sent.Item.Domain} {(sent.Want ? "on" : "off")}: {how} {Last.Note}"); Changed?.Invoke(); Rest(); }
            return;
        }
        if (n["devices"] is not JsonArray list) return;
        double? N(JsonNode? v) => v is null ? null : (double)v;
        var was = Entities; Entities = list.OfType<JsonObject>().Select(d => new Entity((string)d["id"]!, (string)d["name"]!, (string)d["state"]!, (string?)d["room"] is { Length: > 0 } room ? room : null, N(d["level"]), N(d["target"]), N(d["current"]), (string?)d["unit"] ?? "", (bool?)d["stream"] == true ? "stream" : (string?)d["cls"] ?? "") { Colour = (bool?)d["colour"] == true, White = (bool?)d["white"] == true, Modes = [.. (d["modes"] as JsonArray ?? []).Select(m => (string)m!)] })
            .Where(e => e.Available).OrderBy(e => Rank(e.Id)).ThenBy(e => Array.IndexOf(order, e.Domain) is >= 0 and var i ? i : 99).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (was.Count == 0 && Entities.Count > 0) { Log.Write($"google home: {Entities.Count} devices"); if (!Config.Current.GoogleSeen) { Config.Current.GoogleSeen = true; Config.Save(); } }
        bool live = (bool?)n["camera"] ?? false; bool C(string k) => (bool?)n["call"]?[k] == true; Call = (C("sound"), C("talk"), C("hearing"), C("talking")); Connected = Entities.Count > 0;
        // The page was rebuilt (reload, sign-in): put the camera back.
        if (camera is not null && !live && Entities.Any(e => e.Id == camera && (e.Domain == "live" && e.State == "live" || e is { Domain: "camera", On: true, DeviceClass: "stream" }))) Js($"camera({JsonSerializer.Serialize(camera)})");
        CameraLive = live; Changed?.Invoke(); Rest();
    }
    static readonly string[] order = ["light", "switch", "fan", "climate", "media_player", "lock", "cover", "vacuum", "appliance", "sensor", "binary_sensor"];
    static int Rank(string id) => Config.Current.HomeFavourites.IndexOf(id) is >= 0 and var i ? i : 9999;
    static readonly HttpClient http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 1 << 20 };
    /// Hands the page's stream request to the camera maker's server, which accepts apps but not web pages.
    async Task Exchange(int id, string url, string token, string body)
    {
        int status = 0; string text = "";
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != "https") throw new InvalidOperationException("not a secure address");
            using var q = new HttpRequestMessage(HttpMethod.Post, u) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") }; if (token != "") q.Headers.Authorization = new("Bearer", token);
            using var a = await http.SendAsync(q); status = (int)a.StatusCode; text = await a.Content.ReadAsStringAsync(); if (status != 200) Log.Write($"google home: {u.Host} answered {status}: {text[..Math.Min(200, text.Length)]}");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException) { Log.Write("google home: camera request: " + e.Message); }
        Js($"answer({id},{status},{JsonSerializer.Serialize(text)})");
    }
    public void Describe() => Js("describe()");
    void Js(string call) => Web.Eval("window.__gh&&__gh." + call);
    static string Q(Entity e) => JsonSerializer.Serialize(e.Id); static string B(bool b) => b ? "true" : "false";
    int number; double sentAt;
    /// The PIN goes straight to Google's page and is kept nowhere.
    public void Send(Entity e, bool want, string pin = "", bool yes = false) { sentAt = Ui.Engine.Now; Last = new(++number, e, want, Reply.Sending); Js($"set({number},{Q(e)},{B(want)},{JsonSerializer.Serialize(pin)},{B(yes)})"); }
    public void Choose(Entity e, string what, object value) => Js($"choose({Q(e)},'{what}',{JsonSerializer.Serialize(value)})");
    public void SetTarget(Entity e, double t) { if (e.Target is { } now) Js($"step({Q(e)},{(t > now ? 1 : -1)})"); }
    public void SetLevel(Entity e, double v) => Js(FormattableString.Invariant($"level({Q(e)},{Math.Clamp(v, 0, 1):0.###})"));
}
