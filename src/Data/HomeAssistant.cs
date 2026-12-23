using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Knobwave.Data;

/// Live link to Home Assistant over its WebSocket API. Home Assistant pushes changes, so nothing is polled.
/// Connects only once an address and token are set. https://developers.home-assistant.io/docs/api/websocket
public sealed class HomeAssistant : ISmartHome, IDisposable
{
    IReadOnlyList<Entity> ISmartHome.Entities => Entities; string ISmartHome.Status => Status; bool ISmartHome.Connected => Connected; public volatile Command? Last; Command? ISmartHome.Last => Last; int number, asked;
    static readonly string[] shown = ["light", "switch", "scene", "script", "climate", "media_player", "fan", "cover", "lock", "alarm_control_panel", "vacuum", "lawn_mower", "humidifier", "valve", "siren", "input_boolean", "button", "input_button", "sensor", "binary_sensor", "camera"];
    static readonly string[] guards = ["door", "window", "garage_door", "opening", "lock", "motion", "occupancy", "smoke", "gas", "carbon_monoxide", "moisture", "safety", "tamper"];
    public volatile IReadOnlyList<Entity> Entities = []; public volatile string Status = "Not set up"; public volatile bool Connected; public event Action? Changed;
    readonly ConcurrentDictionary<string, JsonObject> states = []; Dictionary<string, string> areas = [];
    readonly CancellationTokenSource cts = new(); CancellationTokenSource session = new(); ClientWebSocket? socket; readonly SemaphoreSlim sending = new(1), again = new(0); int id;

    public HomeAssistant() => _ = Task.Run(Run);
    public void Dispose() { cts.Cancel(); session.Cancel(); }
    /// Call after the address or token changed.
    public void Reconnect() { session.Cancel(); again.Release(); }
    public static bool Configured => Secrets.Get("ha.url") != "" && Secrets.Get("ha.token") != "";
    void Say(string s) { if (s == Status) return; Status = s; Log.Write("home assistant: " + s); Changed?.Invoke(); }

    async Task Run()
    {
        int wait = 5;
        while (!cts.IsCancellationRequested)
        {
            if (!Configured) { states.Clear(); Entities = []; Say("Not set up"); try { await again.WaitAsync(cts.Token); } catch (OperationCanceledException) { return; } continue; }
            session = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
            try { await Session(session.Token, () => wait = 5); Say("Disconnected"); }
            catch (OperationCanceledException) when (session.IsCancellationRequested) { }
            catch (UnauthorizedAccessException) { Say("Home Assistant refused the token"); wait = 300; }
            catch (Exception e) { Say("Cannot reach Home Assistant: " + (e.InnerException ?? e).Message); }
            Connected = false; Changed?.Invoke();
            try { if (await again.WaitAsync(TimeSpan.FromSeconds(wait), cts.Token)) wait = 5; else wait = Math.Min(120, wait * 2); } catch (OperationCanceledException) { return; }
        }
    }

    public static Uri SocketAddress(string url)
    {
        if (!url.Contains("://")) url = "http://" + url; var b = new UriBuilder(url.TrimEnd('/')); b.Scheme = b.Scheme is "https" or "wss" ? "wss" : "ws"; b.Path = b.Path.TrimEnd('/') + "/api/websocket"; return b.Uri;
    }

    async Task Session(CancellationToken ct, Action up)
    {
        using var ws = new ClientWebSocket(); ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct)) { limit.CancelAfter(10000); await ws.ConnectAsync(SocketAddress(Secrets.Get("ha.url")), limit.Token); }
        socket = ws; id = 0; int getStates = 0, getAreas = 0, getDevices = 0, getEntities = 0; JsonArray? areaList = null, deviceList = null, entityList = null;
        while (await Receive(ws, ct) is { } m)
            switch ((string?)m["type"])
            {
                case "auth_required": await Send(new JsonObject { ["type"] = "auth", ["access_token"] = Secrets.Get("ha.token") }, false); break;
                case "auth_invalid": throw new UnauthorizedAccessException();
                case "auth_ok":
                    await Send(new JsonObject { ["type"] = "subscribe_events", ["event_type"] = "state_changed" }); getStates = await Send(new JsonObject { ["type"] = "get_states" });
                    getAreas = await Send(new JsonObject { ["type"] = "config/area_registry/list" }); getDevices = await Send(new JsonObject { ["type"] = "config/device_registry/list" }); getEntities = await Send(new JsonObject { ["type"] = "config/entity_registry/list" });
                    break;
                case "event":
                    if (m["event"]?["data"] is not JsonObject d || (string?)d["entity_id"] is not { } eid) break;
                    if (!Wanted(eid)) break;
                    if (d["new_state"] is JsonObject n) states[eid] = n; else states.TryRemove(eid, out _); Publish(); break;
                case "result":
                    int rid = (int?)m["id"] ?? 0; bool ok = (bool?)m["success"] == true; var list = m["result"] as JsonArray;
                    if (rid == asked && Last is { } sent) { string why = (string?)m["error"]?["message"] ?? ""; Last = sent with { Reply = ok ? Reply.Sent : why.Contains("code", StringComparison.OrdinalIgnoreCase) ? Reply.Wrong : Reply.Failed, Note = why }; Changed?.Invoke(); }
                    if (!ok) { Log.Write("home assistant: " + m["error"]?["message"]); break; }
                    if (rid == getStates && list is not null)
                    {
                        states.Clear(); foreach (var s in list.OfType<JsonObject>()) if ((string?)s["entity_id"] is { } k && Wanted(k)) states[k] = s;
                        Connected = true; up(); Publish(); Say("Connected");
                    }
                    else if (rid == getAreas) areaList = list; else if (rid == getDevices) deviceList = list; else if (rid == getEntities) entityList = list; else break;
                    if (areaList is not null && deviceList is not null && entityList is not null) { areas = Rooms(areaList, deviceList, entityList); areaList = null; Publish(); }
                    break;
            }
    }

    static bool Wanted(string e) => e.IndexOf('.') is > 0 and var d && shown.Contains(e[..d]);
    static Dictionary<string, string> Rooms(JsonArray a, JsonArray d, JsonArray e)
    {
        var names = a.OfType<JsonObject>().ToDictionary(x => (string)x["area_id"]!, x => (string)x["name"]!); var devices = d.OfType<JsonObject>().ToDictionary(x => (string)x["id"]!, x => (string?)x["area_id"]);
        var r = new Dictionary<string, string>();
        foreach (var x in e.OfType<JsonObject>())
        {
            string? dev = (string?)x["device_id"], area = (string?)x["area_id"] ?? (dev is null ? null : devices.GetValueOrDefault(dev));
            if (area is not null && names.TryGetValue(area, out var n)) r[(string)x["entity_id"]!] = n;
        }
        return r;
    }

    void Publish()
    {
        var fav = Config.Current.HomeFavourites;
        Entities = states.Values.Select(Read).Where(e => e.Available && (e.Domain != "sensor" || e.DeviceClass is "temperature" or "humidity") && (e.Domain != "binary_sensor" || guards.Contains(e.DeviceClass)) || fav.Contains(e.Id))
            .OrderBy(e => fav.IndexOf(e.Id) is >= 0 and var i ? i : 9999).ThenBy(e => Array.IndexOf(shown, e.Domain)).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        Changed?.Invoke();
    }
    Entity Read(JsonObject s)
    {
        string eid = (string)s["entity_id"]!; var a = s["attributes"] as JsonObject; double? N(string k) => a?[k] is JsonValue v && v.TryGetValue(out double x) ? x : null; string T(string k) => a?[k] is JsonValue v && v.TryGetValue(out string? x) ? x : "";
        double? level = N("brightness") / 255 ?? N("volume_level") ?? N("percentage") / 100 ?? N("current_position") / 100;
        return new Entity(eid, T("friendly_name") is { Length: > 0 } n ? n : eid[(eid.IndexOf('.') + 1)..].Replace('_', ' '), (string?)s["state"] ?? "", areas.GetValueOrDefault(eid), level, N("temperature"), N("current_temperature"), T("unit_of_measurement"), eid.StartsWith("camera.") ? "stream" : T("device_class")) { NeedsPin = a?["code_format"] is not null, White = Kinds(a?["supported_color_modes"]).Contains("color_temp"), Colour = Kinds(a?["supported_color_modes"]).Any(k => k is "hs" or "rgb" or "rgbw" or "rgbww" or "xy"), Modes = Kinds(a?["hvac_modes"]) };
        static List<string> Kinds(JsonNode? n) => n is JsonArray l ? [.. l.Select(k => (string?)k ?? "")] : [];
    }

    /// Switches, runs, opens, locks or arms it, whatever fits.
    public void Send(Entity e, bool want, string pin = "", bool yes = false)
    {
        Last = new(++number, e, want, Reply.Sending); object data = e.NeedsPin && pin != "" ? pin : "";
        Call(e.Domain switch { "scene" or "script" => "turn_on", "button" or "input_button" => "press", "cover" => want ? "open_cover" : "close_cover", "valve" => want ? "open_valve" : "close_valve", "lock" => want ? "unlock" : "lock", "alarm_control_panel" => want ? "alarm_arm_away" : "alarm_disarm", "media_player" => "media_play_pause", "vacuum" => want ? "start" : "return_to_base", "lawn_mower" => want ? "start_mowing" : "dock", _ => want ? "turn_on" : "turn_off" }, e, true, ("code", data));
    }
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(8), MaxResponseContentBufferSize = 8 << 20 };
    /// A camera's current picture.
    public static async Task<byte[]> Picture(Entity e)
    {
        var u = new UriBuilder(SocketAddress(Secrets.Get("ha.url"))); u.Scheme = u.Scheme == "wss" ? "https" : "http"; u.Path = u.Path.Replace("/api/websocket", "/api/camera_proxy/" + e.Id);
        using var q = new HttpRequestMessage(HttpMethod.Get, u.Uri); q.Headers.Authorization = new("Bearer", Secrets.Get("ha.token")); using var r = await http.SendAsync(q); r.EnsureSuccessStatusCode(); return await r.Content.ReadAsByteArrayAsync();
    }
    public void SetLevel(Entity e, double v)
    {
        v = Math.Clamp(v, 0, 1);
        if (e.Domain == "light") Call("turn_on", e, false, ("brightness_pct", Math.Max(1, Math.Round(v * 100)))); else if (e.Domain == "media_player") Call("volume_set", e, false, ("volume_level", Math.Round(v, 2)));
        else if (e.Domain == "fan") Call("set_percentage", e, false, ("percentage", Math.Round(v * 100))); else if (e.Domain == "cover") Call("set_cover_position", e, false, ("position", Math.Round(v * 100)));
    }
    public void Choose(Entity e, string what, object value)
    {
        if (what == "mode") Call("set_hvac_mode", e, false, ("hvac_mode", value)); else if (what == "white") Call("turn_on", e, false, ("color_temp_kelvin", value)); else if (value is int c) Call("turn_on", e, false, ("rgb_color", new JsonArray(c >> 16 & 255, c >> 8 & 255, c & 255)));
    }
    public void SetTarget(Entity e, double t) => Call("set_temperature", e, false, ("temperature", t));
    void Call(string service, Entity e, bool followed, params (string, object)[] data)
    {
        var body = new JsonObject(); foreach (var (k, v) in data) if (v is not "") body[k] = v as JsonNode ?? JsonValue.Create(v);
        _ = Send(new JsonObject { ["type"] = "call_service", ["domain"] = e.Domain, ["service"] = service, ["service_data"] = body, ["target"] = new JsonObject { ["entity_id"] = e.Id } }, true, followed)
            .ContinueWith(t => { string why = t.Exception!.InnerException!.Message; Log.Write("home assistant: " + why); if (followed && Last is { } l) { Last = l with { Reply = Reply.Failed, Note = why }; Changed?.Invoke(); } }, TaskContinuationOptions.OnlyOnFaulted);
    }

    async Task<int> Send(JsonObject m, bool numbered = true, bool followed = false)
    {
        await sending.WaitAsync();
        try { int n = 0; if (numbered) m["id"] = n = ++id; if (followed) asked = n; if (socket is not { State: WebSocketState.Open } s) throw new Exception("not connected"); await s.SendAsync(JsonSerializer.SerializeToUtf8Bytes(m), WebSocketMessageType.Text, true, cts.Token); return n; }
        finally { sending.Release(); }
    }
    static async Task<JsonObject?> Receive(ClientWebSocket ws, CancellationToken ct)
    {
        using var ms = new MemoryStream(); var buf = new byte[32768];
        while (true) { var r = await ws.ReceiveAsync(buf.AsMemory(), ct); if (r.MessageType == WebSocketMessageType.Close) return null; ms.Write(buf, 0, r.Count); if (r.EndOfMessage) return JsonNode.Parse(ms.ToArray()) as JsonObject ?? []; }
    }
}
