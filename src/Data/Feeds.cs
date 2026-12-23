using System.Globalization;
using System.Net;
using System.Text.Json;
namespace Knobwave.Data;

/// Everything the hub page shows. Feeds only run while it is on screen, and refresh at once
/// if they went stale meanwhile. A failed refresh keeps the last good value.
public sealed class HubData : IDisposable
{
    public volatile IReadOnlyList<Quote> Watch = []; public volatile IReadOnlyList<Headline> News = [];
    public volatile object? Temperature;
    public volatile int Version; public event Action? Changed;

    public static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };
    static HttpClient http => Http;
    public IEnumerable<Quote> Quotes => Watch;
    readonly CancellationTokenSource cts = new(); volatile TaskCompletionSource wanted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// Before sign-in there are no keys to read and nothing private to show, so only quotes and weather run.
    public HubData(bool signedIn = true)
    {
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        if (!signedIn) { _ = Loop("quotes", RefreshQuotes, () => TimeSpan.FromMinutes(5), true); _ = Loop("weather", RefreshWeather, () => TimeSpan.FromMinutes(30), false); return; }
        _ = Loop("quotes", RefreshQuotes, () => TimeSpan.FromSeconds(Quotes.Any() && Quotes.All(q => q.Phase(DateTimeOffset.Now) == Trading.Closed) ? 300 : Config.Current.QuoteRefreshSeconds), true);
        _ = Loop("news", RefreshNews, () => TimeSpan.FromMinutes(Config.Current.NewsRefreshMinutes), true);
        _ = Loop("weather", RefreshWeather, () => TimeSpan.FromMinutes(30), false);
    }
    public void Dispose() => cts.Cancel();
    /// Set by the page that shows this data.
    public bool Wanted { set { if (value) wanted.TrySetResult(); else if (wanted.Task.IsCompleted) wanted = new(TaskCreationOptions.RunContinuationsAsynchronously); } }
    void Bump() { Version++; Changed?.Invoke(); }

    Task Loop(string name, Func<Task> work, Func<TimeSpan> every, bool onlyWhenWanted) => Task.Run(async () =>
    {
        string lastError = "";
        while (!cts.IsCancellationRequested)
        {
            var wait = every();
            try
            {
                if (onlyWhenWanted) await wanted.Task.WaitAsync(cts.Token);
                await work(); lastError = ""; Bump();
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { return; }
            catch (Exception e) { if (e.Message != lastError) Log.Write($"{name}: {lastError = e.Message}"); if (wait > TimeSpan.FromMinutes(1)) wait = TimeSpan.FromMinutes(1); }
            try { await Task.Delay(wait, cts.Token); } catch (OperationCanceledException) { return; }
        }
    });

    async Task RefreshQuotes()
    {
        var known = Watch.ToDictionary(q => q.Symbol);
        Watch = (await Task.WhenAll(Config.Current.Watchlist.DistinctBy(s => s.Symbol).Select(async s =>
        {
            try { return await Yahoo(s.Symbol, s.Name); } catch (Exception e) { Log.Write($"quote {s.Symbol}: {e.Message}"); return known.GetValueOrDefault(s.Symbol); }
        }))).OfType<Quote>().ToList();
    }

    string placeName = ""; double lat, lon;
    async Task RefreshWeather()
    {
        string city = Config.Current.City.Trim(); if (city == "") { Temperature = null; return; }
        if (city != placeName)
        {
            using var g = JsonDocument.Parse(await http.GetStringAsync("https://geocoding-api.open-meteo.com/v1/search?count=1&name=" + Uri.EscapeDataString(city)));
            if (!g.RootElement.TryGetProperty("results", out var r)) throw new Exception($"no place called {city}"); lat = r[0].GetProperty("latitude").GetDouble(); lon = r[0].GetProperty("longitude").GetDouble(); placeName = city;
        }
        using var d = JsonDocument.Parse(await http.GetStringAsync(string.Create(CultureInfo.InvariantCulture, $"https://api.open-meteo.com/v1/forecast?latitude={lat:0.00}&longitude={lon:0.00}&current=temperature_2m")));
        Temperature = d.RootElement.GetProperty("current").GetProperty("temperature_2m").GetDouble();
    }

    static Task<Quote> Yahoo(string symbol, string name) => Quote.Yahoo(http, symbol, name);
    async Task RefreshNews() => News = await Data.News.Read(http, Config.Current);
}
