using System.Text.Json;
using System.Text.Json.Nodes;
using Knobwave.Data;
namespace Knobwave.Video;

/// A Home Assistant camera's live picture over WebRTC, straight from the camera or its maker. It is only asked for while somebody
/// looks: makers limit how often a stream may be started, and a battery camera should not run for nothing.
public sealed class LiveCamera
{
    readonly HomeAssistant ha; public readonly WebPlayer Web; readonly object gate = new(); string? id, session; int run, offer = -1, tries; bool played; List<JsonNode> early = [];
    public volatile bool Live, Sound, Hearing; /// Why there is no picture, or nothing.
    public volatile string Problem = ""; public event Action? Changed;
    static readonly string page = Load(); static string Load() { using var r = new StreamReader(typeof(LiveCamera).Assembly.GetManifestResourceStream("CameraPage.html")!); return r.ReadToEnd(); }

    public LiveCamera(WebPlayer web, HomeAssistant ha) { Web = web; this.ha = ha; web.Camera += Heard; web.Changed += () => { if (web.Error is { } x && id is not null) Failed(run, x); }; }

    /// Opens this camera; null closes whatever is open.
    public void Show(string? camera)
    {
        lock (gate) { if (camera == id) return; Close(); id = camera; tries = 0; played = false; Problem = ""; if (camera is not null) Open(350); else Rest(); }
        Changed?.Invoke();
    }
    /// Once more, after it gave up.
    public void Again() { lock (gate) { if (id is null || Problem == "") return; tries = 0; Problem = ""; Open(0); } Changed?.Invoke(); }
    public void Hear(bool on) { if (Hearing == on) return; Hearing = on; Web.Eval($"hear({(on ? "true" : "false")})"); Changed?.Invoke(); }

    void Open(int after)
    {
        int n = ++run; _ = Task.Run(async () =>
        {
            await Task.Delay(after); lock (gate) { if (n != run) return; Web.Wake(); Web.Page(page.Replace("run = 0", "run = " + n)); } // swiping past a camera does not start it
            await Task.Delay(25000); if (n == run && !Live) Failed(n, "the camera did not answer");
        });
    }
    void Close()
    {
        run++; if (offer >= 0) { ha.Unsubscribe(offer); Web.Eval("bye()"); } offer = -1; session = null; early = []; Live = Sound = Hearing = false;
    }
    void Rest() { Web.Page(""); Web.Sleep(); int n = run; _ = Task.Delay(GoogleHome.Nap).ContinueWith(_ => { if (n == run) Web.Shut(); }); }
    void Failed(int n, string why)
    {
        lock (gate)
        {
            if (n != run || id is null) return; Log.Write("camera: " + why); bool again = tries++ < (played ? 3 : 1); Close(); Problem = again ? "" : char.ToUpper(why[0]) + why[1..]; if (again) Open(4000 * tries);
        }
        Changed?.Invoke();
    }
    async void Heard(JsonNode m)
    {
        int n = (int)m["run"]!; string? cam; lock (gate) { if (n != run) return; cam = id; } if (cam is null) return;
        try
        {
            if (m["ready"] is not null) { var c = await ha.Request(new() { ["type"] = "camera/webrtc/get_client_config", ["entity_id"] = cam }); if (n == run) Web.Eval($"go({c?.ToJsonString() ?? "{}"})"); }
            else if ((string?)m["offer"] is { } sdp) await ha.Request(new() { ["type"] = "camera/webrtc/offer", ["entity_id"] = cam, ["offer"] = sdp }, e => Told(n, cam, e), number => { lock (gate) if (n == run) offer = number; });
            else if (m["candidate"] is { } c) { string? to; lock (gate) { to = session; if (to is null) early.Add(c.DeepClone()); } if (to is not null) await Candidate(cam, to, c.DeepClone()); }
            else if ((string?)m["track"] is { } kind) { if (kind == "audio") { Sound = true; Changed?.Invoke(); } }
            else if (m["playing"] is not null) { if (!Live) { Live = played = true; tries = 0; Log.Write("camera: live"); Changed?.Invoke(); } }
            else if ((string?)m["failed"] is { } why) Failed(n, why);
        }
        catch (Exception x) { Failed(n, x.Message); }
    }
    Task Candidate(string cam, string to, JsonNode c) => ha.Request(new() { ["type"] = "camera/webrtc/candidate", ["entity_id"] = cam, ["session_id"] = to, ["candidate"] = c });
    /// What Home Assistant says about the stream.
    async void Told(int n, string cam, JsonNode e)
    {
        try
        {
            if (n != run) return;
            switch ((string?)e["type"])
            {
                case "session": List<JsonNode> waiting; string to = (string)e["session_id"]!; lock (gate) { session = to; waiting = early; early = []; } foreach (var c in waiting) await Candidate(cam, to, c); break;
                case "answer": Web.Eval($"answer({JsonSerializer.Serialize((string)e["answer"]!)})"); break;
                case "candidate": Web.Eval($"candidate({e["candidate"]!.ToJsonString()})"); break;
                case "error": Failed(n, (string?)e["message"] is { Length: > 0 } why ? why : "the camera refused"); break;
            }
        }
        catch (Exception x) { Failed(n, x.Message); }
    }
}
