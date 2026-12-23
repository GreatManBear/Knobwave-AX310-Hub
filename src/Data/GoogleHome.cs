using System.Text.Json;
using System.Text.Json.Nodes;
using AX310Hub.Video;
namespace AX310Hub.Data;

/// What the Home and Security pages need from a smart home.
public interface ISmartHome
{
    IReadOnlyList<Entity> Entities { get; } string Status { get; } bool Connected { get; }
    void Tap(Entity e); void SetLevel(Entity e, double v); void SetTarget(Entity e, double t);
}

/// Google Home through its own website, signed in once in the hub's browser. The page runs only while the Home or
/// Security page is showing. It is not an official API, so a redesign by Google can break it (Video/HomeScript.js).
public sealed class GoogleHome : ISmartHome
{
    /// AX310_HOME: a folder with a stand-in page, for tests.
    static readonly string Url = "https://home.google.com/" + (WebPlayer.StandIn is null ? "login" : "index.html"); public readonly WebPlayer Web; int users; bool opened; double sleptAt; string? camera;
    public IReadOnlyList<Entity> Entities { get; private set; } = []; public bool Connected { get; private set; } public bool CameraLive { get; private set; } public string Note { get; private set; } = "";
    /// What Google asks before it opens something: "pin", "confirm" or "other".
    public sealed record Question(int Id, string Kind); public Question? Prompt { get; private set; } public Entity? Tapped { get; private set; }
    public bool SignedOut => Web.State?.Url.StartsWith("https://accounts.google.") == true || Web.State?.Url.Contains("home.google.com/") == true && Web.State.Url.Contains("/welcome");
    public string Status => Web.Error is { } x ? "Google Home: " + x : SignedOut ? "Sign in to Google Home on your PC" : "Opening Google Home…";
    public event Action? Changed;

    public GoogleHome(WebPlayer web) { Web = web; web.Home += Read; web.Changed += () => Changed?.Invoke(); }

    /// Pages call this as they come and go.
    public void Use(bool on)
    {
        users += on ? 1 : -1;
        if (on && users == 1)
        {
            Web.Wake(); if (!opened || Ui.Engine.Now - sleptAt > 600) { opened = true; Web.Open(Url); } // Google's updates do not reach a page that slept for long
        }
        else if (!on && users == 0) { ShowCamera(null); sleptAt = Ui.Engine.Now; Web.Sleep(); }
    }
    /// Fills the hidden page with this camera's live picture; null puts the page back.
    public void ShowCamera(string? name) { if (name == camera) return; camera = name; Js($"camera({JsonSerializer.Serialize(name)})"); }

    void Read(JsonNode n)
    {
        if ((string?)n["did"] is { } did) { Log.Write("google home: " + did); return; }
        if (n["exchange"] is JsonObject x) { _ = Exchange((int)x["id"]!, (string)x["url"]!, (string)x["token"]!, (string)x["body"]!); return; }
        if (n["devices"] is not JsonArray list) return;
        double? N(JsonNode? v) => v is null ? null : (double)v;
        var was = Entities; Entities = list.OfType<JsonObject>().Select(d =>
        {
            string kind = (string)d["kind"]!, state = (string)d["state"]!, unit = "";
            if (kind == "sensor") { int i = state.TakeWhile(c => char.IsDigit(c) || c is '.' or '-').Count(); unit = state[i..].Trim().ToUpperInvariant(); state = state[..i]; if (i == 0) state = "unavailable"; }
            return new Entity((string)d["id"]!, (string)d["name"]!, state, (string)d["room"]!, N(d["level"]), N(d["target"]), N(d["current"]), unit, kind == "cover" ? "garage" : (bool?)d["stream"] == true ? "stream" : "");
        }).Where(e => e.Available).ToList();
        if (was.Count == 0 && Entities.Count > 0) Log.Write($"google home: {Entities.Count} devices");
        Prompt = n["ask"] is JsonObject q ? new((int)q["id"]!, (string)q["kind"]!) : null; Note = (string?)n["note"] ?? ""; bool live = (bool?)n["camera"] ?? false; Connected = Entities.Count > 0;
        // The page was rebuilt (reload, sign-in): put the camera back.
        if (camera is not null && !live && Entities.Any(e => e.Name == camera && (e.Domain == "live" && e.State == "live" || e is { Domain: "camera", On: true, DeviceClass: "stream" }))) Js($"camera({JsonSerializer.Serialize(camera)})");
        CameraLive = live; Changed?.Invoke();
    }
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
    void Js(string call) => Web.Eval("window.__gh&&__gh." + call);
    static string Q(Entity e) => JsonSerializer.Serialize(e.Id);
    double tappedAt = -100;
    /// Google put up a question (a PIN, a confirmation) in answer to a tap.
    public bool NeedsAnswer => Prompt is not null && Ui.Engine.Now - tappedAt < 6; public void Answered() => tappedAt = -100;
    public void Tap(Entity e) { if (e.Domain == "climate") return; Tapped = e; Prompt = null; Note = ""; tappedAt = Ui.Engine.Now; Js($"tap({Q(e)})"); }
    public void Answer(string pin) { Prompt = null; Js($"reply({JsonSerializer.Serialize(pin)})"); } public void Cancel() { Prompt = null; Answered(); Js("cancel()"); }
    public void SetTarget(Entity e, double t) { if (e.Target is { } now) Js($"step({Q(e)},{(t > now ? 1 : -1)})"); }
    public void SetLevel(Entity e, double v) => Web.Drag(FormattableString.Invariant($"window.__gh&&__gh.drag({Q(e)},{Math.Clamp(v, .01, 1):0.###})"));
}
