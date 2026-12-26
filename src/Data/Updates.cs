using System.Net.Http.Headers;
using System.Text.Json;
namespace Knobwave.Data;

/// Whether GitHub has a newer release: once a day unless switched off, or when asked. It only tells; nothing is downloaded or installed.
static class Updates
{
    public const string Home = "https://github.com/GreatManBear/Knobwave-AX310-Hub", Page = Home + "/releases/latest"; const string Api = "https://api.github.com/repos/GreatManBear/Knobwave-AX310-Hub/releases/latest";
    public static Version Mine => typeof(Updates).Assembly.GetName().Version is { } v ? new(v.Major, v.Minor, v.Build) : new(0, 0, 0);
    /// The newer version, once one was seen. Says is the answer in words.
    public static Version? Newer { get; private set; } public static string Says { get; private set; } = ""; public static event Action<Version>? Found;
    /// Asks GitHub; the tests answer instead.
    internal static Func<CancellationToken, Task<string>> Ask = async ct =>
    {
        using var q = new HttpRequestMessage(HttpMethod.Get, Api); q.Headers.UserAgent.Add(new ProductInfoHeaderValue("Knobwave", null)); q.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var r = await HubData.Http.SendAsync(q, ct); r.EnsureSuccessStatusCode(); return await r.Content.ReadAsStringAsync(ct);
    };
    public static Version? Tag(string json) { using var d = JsonDocument.Parse(json); return Version.TryParse(d.RootElement.GetProperty("tag_name").GetString()?.TrimStart('v', 'V'), out var v) ? new(v.Major, v.Minor, Math.Max(0, v.Build)) : null; }
    /// With tell, a version that was never told about is: once, also after a restart.
    public static async Task Look(CancellationToken ct = default, bool tell = false)
    {
        try
        {
            var v = Tag(await Ask(ct)); if (v is null) { Says = "Could not check"; return; } if (v <= Mine) { Newer = null; Says = "Up to date"; return; }
            Newer = v; Says = $"{v} is available"; if (tell && Config.Current.UpdateTold != v.ToString()) { Config.Current.UpdateTold = v.ToString(); Config.Save(); Log.Write($"update: {v} is available"); Found?.Invoke(v); }
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { ct.ThrowIfCancellationRequested(); if (Newer is null) Says = "Could not check"; Log.Write("update check: " + e.Message); }
    }
    /// The first look waits a while, so it never slows the start down.
    public static async Task Daily(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(3), ct); while (true) { if (Config.Current.LookForUpdates) await Look(ct, true); await Task.Delay(TimeSpan.FromDays(1), ct); } } catch (OperationCanceledException) { }
    }
}
