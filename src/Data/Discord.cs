using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace Knobwave.Data;

/// The Discord app on this PC, over its own local connection: which voice channel you are in, joining and leaving, mute and deafen.
/// Discord allows this to an application of your own (discord.com/developers, free) without asking them. It tells about changes by itself, so
/// nothing is polled. No secret is needed: sign-in uses PKCE. https://docs.discord.com/developers/topics/rpc
public sealed class Discord : IDisposable
{
    /// Direct is a call with a friend or a group: joining it rings them.
    public sealed record Channel(string Id, string Name, bool Direct);
    public volatile Channel? Now, Last; public volatile bool Connected, Muted, Deaf; public volatile string Status = "Not set up"; public event Action? Changed;
    public static bool Configured => Secrets.Get("discord.id") != "";
    /// Tests bring their own.
    public static string Pipe = "discord-ipc-"; public static Func<Dictionary<string, string>, Task<string>> Exchange = Post;
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(15) };
    readonly CancellationTokenSource cts = new(); readonly SemaphoreSlim again = new(0), sending = new(1); CancellationTokenSource session = new(); NamedPipeClientStream? pipe; volatile bool ask;
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, TaskCompletionSource<JsonNode?>> waiting = [];

    public Discord()
    {
        if (Secrets.Get("discord.last") is { Length: > 0 } s) try { Last = JsonSerializer.Deserialize<Channel>(s); } catch (JsonException) { }
        _ = Task.Run(Run);
    }
    public void Dispose() { cts.Cancel(); session.Cancel(); }
    /// After the application was entered or removed. Discord then asks you once whether it may.
    public void Reconnect(bool signIn) { ask = signIn; session.Cancel(); again.Release(); }
    void Say(string s) { if (s != Status) { Status = s; Log.Write("discord: " + s); } Changed?.Invoke(); }

    async Task Run()
    {
        while (!cts.IsCancellationRequested)
        {
            if (!Configured) Say("Not set up");
            else
            {
                session = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                try { await Session(session.Token); Say("Discord was closed"); }
                catch (OperationCanceledException) when (session.IsCancellationRequested) { }
                catch (Exception e) { Say(e is IOException or TimeoutException ? "Discord is not running" : e.Message); }
                pipe = null; Connected = false; Now = null; foreach (var w in waiting.Values) w.TrySetException(new Exception("Discord is not connected")); waiting.Clear(); Changed?.Invoke();
            }
            try { await again.WaitAsync(Configured ? TimeSpan.FromSeconds(30) : Timeout.InfiniteTimeSpan, cts.Token); } catch (OperationCanceledException) { return; }
        }
    }

    async Task Session(CancellationToken ct)
    {
        string id = Secrets.Get("discord.id"); if (Secrets.Get("discord.refresh") == "" && !ask) { Say("Not signed in"); await Task.Delay(Timeout.Infinite, ct); }
        // looked up first: trying to open one that is not there keeps a processor busy
        var there = Directory.GetFiles(@"\\.\pipe\").Select(p => Path.GetFileName(p)).Where(p => p.StartsWith(Pipe)).Order().FirstOrDefault() ?? throw new IOException("no Discord");
        using var p = new NamedPipeClientStream(".", there, PipeDirection.InOut, PipeOptions.Asynchronous); await p.ConnectAsync(2000, ct); pipe = p;
        await Write(0, new JsonObject { ["v"] = 1, ["client_id"] = id }, ct); var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reading = Read(p, ready, ct); if (await Task.WhenAny(ready.Task, reading, Task.Delay(8000, ct)) != ready.Task) { if (reading.IsCompleted) await reading; throw new Exception("Discord did not accept the application ID"); }
        var work = SignIn(id, ct); if (await Task.WhenAny(work, reading) == reading) { await reading; throw new Exception("Discord closed the connection"); } await work; await reading;
    }

    async Task SignIn(string id, CancellationToken ct)
    {
        if (ask)
        {
            ask = false; /* one question for one press */ Say("Waiting for your OK in Discord"); string? token = null; Exception? why = null;
            foreach (string back in new[] { "http://localhost", "" }) // some versions tie the code to the address, some do not
            {
                string proof = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('='), seal = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(proof))).Replace('+', '-').Replace('/', '_').TrimEnd('=');
                var got = await Ask("AUTHORIZE", new() { ["client_id"] = id, ["scopes"] = new JsonArray("rpc", "rpc.voice.read", "rpc.voice.write"), ["code_challenge"] = seal, ["code_challenge_method"] = "S256" }, 180);
                var form = new Dictionary<string, string> { ["client_id"] = id, ["grant_type"] = "authorization_code", ["code"] = (string)got!["code"]!, ["code_verifier"] = proof }; if (back != "") form["redirect_uri"] = back;
                try { token = Keep(await Exchange(form)); break; } catch (HttpRequestException e) { why = e; }
            }
            if (token is null) { throw new Exception("Discord did not sign in: " + why!.Message); }
        }
        else if (!DateTime.TryParse(Secrets.Get("discord.until"), null, System.Globalization.DateTimeStyles.RoundtripKind, out var until) || until < DateTime.UtcNow.AddHours(12))
            try { Keep(await Exchange(new() { ["client_id"] = id, ["grant_type"] = "refresh_token", ["refresh_token"] = Secrets.Get("discord.refresh") })); }
            catch (HttpRequestException e) when (e.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Unauthorized) { Secrets.Set(("discord.refresh", "")); throw new Exception("Signed out by Discord: connect again"); }
        await Ask("AUTHENTICATE", new() { ["access_token"] = Secrets.Get("discord.token") });
        await Ask("SUBSCRIBE", [], 10, "VOICE_CHANNEL_SELECT"); await Ask("SUBSCRIBE", [], 10, "VOICE_SETTINGS_UPDATE");
        Settings(await Ask("GET_VOICE_SETTINGS", [])); Joined(await Ask("GET_SELECTED_VOICE_CHANNEL", [])); Connected = true; Say("Connected");
    }
    static string Keep(string json)
    {
        var a = JsonNode.Parse(json)!; string t = (string)a["access_token"]!; Secrets.Set(("discord.token", t), ("discord.refresh", (string?)a["refresh_token"] ?? ""), ("discord.until", DateTime.UtcNow.AddSeconds((double?)a["expires_in"] ?? 0).ToString("O"))); return t;
    }
    static async Task<string> Post(Dictionary<string, string> form)
    {
        using var r = await http.PostAsync("https://discord.com/api/oauth2/token", new FormUrlEncodedContent(form)); string s = await r.Content.ReadAsStringAsync(); if (r.IsSuccessStatusCode) return s;
        string why = ""; try { why = (string?)JsonNode.Parse(s)?["error_description"] ?? (string?)JsonNode.Parse(s)?["error"] ?? ""; } catch (JsonException) { } throw new HttpRequestException(why == "" ? r.ReasonPhrase : why, null, r.StatusCode);
    }

    void Settings(JsonNode? d) { if ((bool?)d?["mute"] is { } m) Muted = m; if ((bool?)d?["deaf"] is { } f) Deaf = f; }
    void Joined(JsonNode? d)
    {
        if (d is not JsonObject o || (string?)o["id"] is not { } id) { Now = null; return; }
        string name = (string?)o["name"] ?? ""; bool direct = (int?)o["type"] is 1 or 3; var c = new Channel(id, name != "" ? name : direct ? "a direct call" : "voice", direct); Now = c;
        if (c != Last) { Last = c; Secrets.Set(("discord.last", JsonSerializer.Serialize(c))); }
    }
    async Task Moved(string? id) { try { if (id is null) Now = null; else Joined(await Ask("GET_CHANNEL", new() { ["channel_id"] = id })); } catch (Exception e) { Log.Write("discord: channel: " + e.Message); } Changed?.Invoke(); }

    async Task Read(Stream s, TaskCompletionSource ready, CancellationToken ct)
    {
        var head = new byte[8];
        while (true)
        {
            try { await s.ReadExactlyAsync(head, ct); } catch (EndOfStreamException) { return; }
            int op = BinaryPrimitives.ReadInt32LittleEndian(head), n = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(4)); if (n is < 0 or > 4 << 20) throw new Exception("Discord sent something unknown");
            var body = new byte[n]; await s.ReadExactlyAsync(body, ct); if (op == 3) { await Write(4, JsonNode.Parse(body)!, ct); continue; }
            var m = JsonNode.Parse(body); if (op == 2) throw new Exception("Discord: " + ((string?)m?["message"] ?? "closed")); if (op != 1 || m is null) continue;
            string evt = (string?)m["evt"] ?? ""; var data = m["data"];
            if ((string?)m["cmd"] == "DISPATCH")
            {
                if (evt == "READY") ready.TrySetResult(); else if (evt == "VOICE_CHANNEL_SELECT") _ = Moved((string?)data?["channel_id"]); else if (evt == "VOICE_SETTINGS_UPDATE") { Settings(data); Changed?.Invoke(); }
            }
            else if ((string?)m["nonce"] is { } no && waiting.TryRemove(no, out var w)) { if (evt == "ERROR") w.TrySetException(new Exception((string?)data?["message"] ?? "Discord said no")); else w.TrySetResult(data?.DeepClone()); }
        }
    }
    async Task Write(int op, JsonNode m, CancellationToken ct)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(m); var all = new byte[8 + body.Length]; BinaryPrimitives.WriteInt32LittleEndian(all, op); BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(4), body.Length); body.CopyTo(all, 8);
        await sending.WaitAsync(ct); try { if (pipe is not { } p) throw new Exception("Discord is not connected"); await p.WriteAsync(all, ct); } finally { sending.Release(); }
    }
    async Task<JsonNode?> Ask(string cmd, JsonObject args, int seconds = 10, string evt = "")
    {
        string no = Guid.NewGuid().ToString(); var t = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously); waiting[no] = t; var m = new JsonObject { ["cmd"] = cmd, ["args"] = args, ["nonce"] = no }; if (evt != "") m["evt"] = evt;
        try { await Write(1, m, session.Token); return await t.Task.WaitAsync(TimeSpan.FromSeconds(seconds), session.Token); } catch (TimeoutException) { throw new Exception("Discord did not answer"); } finally { waiting.TryRemove(no, out _); }
    }

    // ---- What the buttons do. Each says how it went.
    double askedAt = -99;
    async Task<string> Try(Func<Task<string>> work) { if (!Configured) return "Set up Discord first: tray icon, Connect accounts"; if (!Connected) { if (Status != "Not signed in") again.Release(); return Status == "Connected" ? "Discord is not connected" : Status; } try { return await work(); } catch (Exception e) { Log.Write("discord: " + e.Message); return "Discord: " + e.Message; } }
    /// Back into the voice channel you were in last. A direct call rings the others, so that takes a second press.
    public Task<string> Rejoin() => Try(async () =>
    {
        if (Now is { } on) return "Already in " + on.Name; if (Last is not { } c) return "Join a voice channel once, then this button knows it";
        if (c.Direct && Ui.Engine.Now - askedAt > 5) { askedAt = Ui.Engine.Now; return $"Press again to call {c.Name}"; } askedAt = -99;
        await Ask("SELECT_VOICE_CHANNEL", new() { ["channel_id"] = c.Id, ["timeout"] = 10 }, 15); return "Joined " + c.Name;
    });
    public Task<string> Leave() => Try(async () => { if (Now is not { } on) return "Not in a voice channel"; await Ask("SELECT_VOICE_CHANNEL", new() { ["channel_id"] = null }); return "Left " + on.Name; });
    public Task<string> Mute() => Try(async () => { bool to = !(Muted || Deaf); var a = new JsonObject { ["mute"] = to }; if (!to && Deaf) a["deaf"] = false; await Ask("SET_VOICE_SETTINGS", a); Muted = to; if (!to) Deaf = false; Changed?.Invoke(); return to ? "Muted in Discord" : "Unmuted in Discord"; });
    public Task<string> Deafen() => Try(async () => { bool to = !Deaf; await Ask("SET_VOICE_SETTINGS", new() { ["deaf"] = to }); Deaf = to; Changed?.Invoke(); return to ? "Deafened in Discord" : "Hearing Discord again"; });
}
