using System.Globalization;
using System.Net;
using System.Text.Json;
namespace Knobwave.Data;

/// The weather in Celsius. Code is the WMO number, Rain the chance of rain or snow today in percent.
public sealed record Weather(double Now, int Code, bool Day, double High, double Low, int Rain);
/// Everything the hub page shows. Feeds only run while it is on screen, and refresh at once
/// if they went stale meanwhile. A failed refresh keeps the last good value.
public sealed class HubData : IDisposable
{
    public volatile IReadOnlyList<Quote> Watch = []; public volatile IReadOnlyList<Headline> News = [], Deals = [];
    public volatile object? Temperature;
    public volatile Weather? Sky;
    public volatile int Version; public event Action? Changed;

    public static readonly HttpClient Http = new(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, ConnectCallback = Traffic.Connect, PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20) }) { Timeout = TimeSpan.FromSeconds(20) };
    static HttpClient http => Http;
    public IEnumerable<Quote> Quotes => Watch;
    readonly CancellationTokenSource cts = new(); volatile TaskCompletionSource wanted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// Before sign-in there are no keys to read and nothing private to show, so only quotes and weather run.
    public HubData(bool signedIn = true)
    {
        mayLocate = signedIn; http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        if (!signedIn) { _ = Loop("quotes", RefreshQuotes, () => TimeSpan.FromMinutes(5), true); _ = Loop("weather", RefreshWeather, () => TimeSpan.FromMinutes(30), false); return; }
        if (Environment.GetEnvironmentVariable("AX310_TEST") is null) _ = Updates.Daily(cts.Token);
        _ = Loop("quotes", RefreshQuotes, () => TimeSpan.FromSeconds(Quotes.Any() && Quotes.All(q => q.Phase(DateTimeOffset.Now) == Trading.Closed) ? 300 : Passing ? Math.Max(300, Config.Current.QuoteRefreshSeconds) : Config.Current.QuoteRefreshSeconds), true); _ = Traffic.Tell(cts.Token);
        // for the lines about big moves, also while no page shows prices: every 5 minutes, every half hour while all is closed
        int round = 0; _ = Loop("price watch", () => Config.Current.PriceAlertPercent <= 0 || wanted.Task.IsCompleted || round++ % 6 != 0 && Watch.All(q => q.Phase(DateTimeOffset.Now) == Trading.Closed) ? Task.CompletedTask : RefreshQuotes(), () => TimeSpan.FromMinutes(5), false);
        _ = Loop("news", RefreshNews, () => TimeSpan.FromMinutes(Passing ? Math.Max(15, Config.Current.NewsRefreshMinutes) : Config.Current.NewsRefreshMinutes), true);
        _ = Loop("weather", RefreshWeather, () => TimeSpan.FromMinutes(30), false);
    }
    public void Dispose() => cts.Cancel();
    /// Set by the page that shows this data.
    public bool Wanted { set { if (value) wanted.TrySetResult(); else if (wanted.Task.IsCompleted) wanted = new(TaskCreationOptions.RunContinuationsAsynchronously); } }
    /// Only the screen saver shows it: prices every 5 minutes and headlines every 15 do. A page that opens has what it needs at once.
    public bool Passing { get => passing; set { if (passing == value) return; passing = value; if (!value) Interlocked.Exchange(ref hurry, new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult(); } }
    volatile bool passing; TaskCompletionSource hurry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    void Bump() { Version++; Changed?.Invoke(); }

    internal Task Loop(string name, Func<Task> work, Func<TimeSpan> every, bool onlyWhenWanted) => Task.Run(async () =>
    {
        string lastError = "";
        while (!cts.IsCancellationRequested)
        {
            long began = Environment.TickCount64; var most = TimeSpan.MaxValue;
            try
            {
                if (onlyWhenWanted) await wanted.Task.WaitAsync(cts.Token); began = Environment.TickCount64;
                await work(); lastError = ""; Bump();
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (Exception e) { if (e.Message != lastError) Log.Write($"{name}: {lastError = e.Message}"); most = TimeSpan.FromMinutes(1); }
            while (true)
            {   // how long may change while it waits: a page opens over the screen saver
                var sooner = hurry.Task; var wait = every(); if (wait > most) wait = most; double left = wait.TotalMilliseconds - (Environment.TickCount64 - began); if (left <= 0) break;
                using var over = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); await Task.WhenAny(Task.Delay((int)left, over.Token), sooner); over.Cancel(); if (cts.IsCancellationRequested) return; if (!sooner.IsCompleted) break;
            }
        }
    });

    readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTimeOffset> asked = new();
    async Task RefreshQuotes()
    {
        var known = Watch.ToDictionary(q => q.Symbol); var now = DateTimeOffset.Now;
        Watch = (await Task.WhenAll(Config.Current.Watchlist.DistinctBy(s => s.Symbol).Select(async s =>
        {
            // closed: nothing moves, so it is only asked now and then whether that is still so. One that trades day and night does not keep the others busy
            if (known.TryGetValue(s.Symbol, out var had) && had.Name == s.Name && had.Phase(now) == Trading.Closed && asked.TryGetValue(s.Symbol, out var at) && now - at < TimeSpan.FromMinutes(10)) return had;
            try { asked[s.Symbol] = now; return await Yahoo(s.Symbol, s.Name); } catch (Exception e) { Log.Write($"quote {s.Symbol}: {e.Message}"); return known.GetValueOrDefault(s.Symbol); }
        }))).OfType<Quote>().ToList();
    }

    /// Where this PC is, as far as Windows may tell, rounded to about 10 km: enough for the weather. Null when not allowed. Tests replace it.
    public static Func<Task<(double Lat, double Lon)?>> Here = async () =>
    {
        if (await Windows.Devices.Geolocation.Geolocator.RequestAccessAsync() != Windows.Devices.Geolocation.GeolocationAccessStatus.Allowed) return null;
        var p = (await new Windows.Devices.Geolocation.Geolocator { DesiredAccuracyInMeters = 5000 }.GetGeopositionAsync(TimeSpan.FromHours(1), TimeSpan.FromSeconds(20))).Coordinate.Point.Position; return (Math.Round(p.Latitude, 1), Math.Round(p.Longitude, 1));
    };
    /// Why there is no weather, or empty.
    public volatile string WeatherNote = ""; readonly bool mayLocate;
    string placeName = ""; double lat, lon;
    async Task RefreshWeather()
    {
        string city = Config.Current.City.Trim(); if (city == "")
        {
            (double Lat, double Lon)? here = null; if (mayLocate) try { here = await Here(); } catch (Exception e) { if (WeatherNote == "") Log.Write("location: " + e.Message); }
            if (here is null) { Temperature = null; Sky = null; WeatherNote = "For the weather, turn on location in Windows, or set your city in config.json from the tray icon."; return; } (lat, lon) = here.Value; placeName = "";
        }
        else if (city.Equals("off", StringComparison.OrdinalIgnoreCase)) { Temperature = null; Sky = null; WeatherNote = "Weather is off."; return; }
        else if (city != placeName)
        {
            using var g = JsonDocument.Parse(await http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city)));
            if (!g.RootElement.TryGetProperty("results", out var r)) throw new Exception($"no place called {city}"); lat = r[0].GetProperty("latitude").GetDouble(); lon = r[0].GetProperty("longitude").GetDouble(); placeName = city;
        }
        using var d = JsonDocument.Parse(await http.GetStringAsync(string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={lat:0.00}&longitude={lon:0.00}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max&timezone=auto&forecast_days=1")));
        var now = d.RootElement.GetProperty("current"); double t = now.GetProperty("temperature_2m").GetDouble(); Temperature = t; WeatherNote = ""; var today = d.RootElement.GetProperty("daily");
        double Of(string name, double none) => today.TryGetProperty(name, out var x) && x.GetArrayLength() > 0 && x[0].ValueKind == JsonValueKind.Number ? x[0].GetDouble() : none;
        Sky = new(t, now.GetProperty("weather_code").GetInt32(), now.GetProperty("is_day").GetInt32() == 1, Math.Max(t, Of("temperature_2m_max", t)), Math.Min(t, Of("temperature_2m_min", t)), (int)Of("precipitation_probability_max", 0));
    }

    static Task<Quote> Yahoo(string symbol, string name) => Quote.Yahoo(http, symbol, name);
    public async Task RefreshNews()
    {
        var deals = Data.News.Deals(http, Config.Current); try { News = await Data.News.Read(http, Config.Current); } finally { if (await deals is { Count: > 0 } got || Config.Current.DealFeeds.Count == 0) Deals = await deals; }
    }
}
