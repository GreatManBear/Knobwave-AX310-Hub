using System.Text.Json;
namespace Knobwave.Data;

/// Always = trades around the clock.
public enum Trading { Closed, Pre, Open, After, Always }
/// One point of a price line, with the part of the day it belongs to.
public readonly record struct PricePoint(long Time, float Value, Trading Part);

/// One symbol: its price, its line, and the trading hours that go with them. Times are Unix seconds.
public sealed record Quote(string Symbol, string Name, string Currency, double Price, double PreviousClose, PricePoint[] Line)
{
    public string Kind { get; init; } = ""; public int Digits { get; init; } = 2; public bool HasExtended { get; init; }
    /// The current or next trading day.
    public long PreStart { get; init; } public long Start { get; init; } public long End { get; init; } public long AfterEnd { get; init; }
    /// The regular hours of the day the line shows, and with the hours around it.
    public (long From, long To) Day { get; init; } public (long From, long To) LongDay { get; init; }
    public long LastTrade { get; init; } public long Read { get; init; }
    public double Low { get; init; } public double High { get; init; } public double YearLow { get; init; } public double YearHigh { get; init; }
    /// The last price outside regular hours, while there has been no regular trade since.
    public double? Extended { get; init; } public Trading ExtendedPart { get; init; }

    public double Change => Price - PreviousClose;
    public double ChangePercent => PreviousClose > 0 ? (Price / PreviousClose - 1) * 100 : 0;
    public double ExtendedPercent => Extended is { } x && Price > 0 ? (x / Price - 1) * 100 : 0;
    public string Text(double v) => v.ToString(Digits > 2 ? "#,##0.0000" : "#,##0.00");
    public string Short(double v) => v >= 10000 ? v.ToString("#,##0") : Text(v);

    bool RoundTheClock => End - Start > 20 * 3600;
    public Trading Phase(DateTimeOffset at)
    {
        long now = at.ToUnixTimeSeconds(); if (Kind == "CRYPTOCURRENCY") return Trading.Always;
        bool quiet = Read - LastTrade > 45 * 60 && Read - Start > 45 * 60; // a holiday, or a weekend for currencies; many prices come 15 minutes late
        if (RoundTheClock) return quiet || Start == 0 ? Trading.Closed : Trading.Always;
        if (now >= Start && now < End) return quiet ? Trading.Closed : Trading.Open;
        if (HasExtended && now >= PreStart && now < Start) return Trading.Pre; if (HasExtended && now >= End && now < AfterEnd) return Trading.After; return Trading.Closed;
    }
    static string Clock(long t) => DateTimeOffset.FromUnixTimeSeconds(t).LocalDateTime.ToString("t");
    public string Words(DateTimeOffset at)
    {
        string opens = Start > at.ToUnixTimeSeconds() ? (DateTimeOffset.FromUnixTimeSeconds(Start).LocalDateTime.Date == at.LocalDateTime.Date ? "" : DateTimeOffset.FromUnixTimeSeconds(Start).LocalDateTime.ToString("ddd") + " ") + Clock(Start) : "";
        return Phase(at) switch { Trading.Always => "Open around the clock", Trading.Open => "Open until " + Clock(End), Trading.Pre => "Pre-market, opens " + opens, Trading.After => "After hours until " + Clock(AfterEnd), _ => opens != "" && !RoundTheClock ? "Closed, opens " + opens : "Closed" };
    }

    public static async Task<Quote> Yahoo(HttpClient http, string symbol, string name, string range = "1d", string step = "5m") =>
        Parse(await http.GetStringAsync($"https://query1.finance.yahoo.com/v8/finance/chart/{Uri.EscapeDataString(symbol)}?range={range}&interval={step}{(range == "1d" ? "&includePrePost=true" : "")}"), symbol, name, DateTimeOffset.UtcNow, range == "1d");

    public static Quote Parse(string json, string symbol, string name, DateTimeOffset at, bool oneDay = true)
    {
        using var d = JsonDocument.Parse(json); var r = d.RootElement.GetProperty("chart").GetProperty("result")[0]; var m = r.GetProperty("meta");
        double Number(string key, double other = 0) => m.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : other; string Word(string key) => m.TryGetProperty(key, out var v) ? v.GetString() ?? "" : "";
        double price = Number("regularMarketPrice"); long last = (long)Number("regularMarketTime"); bool extended = m.TryGetProperty("hasPrePostMarketData", out var h) && h.ValueKind == JsonValueKind.True;
        (long From, long To) pre = default, regular = default, post = default;
        if (m.TryGetProperty("currentTradingPeriod", out var now)) { pre = Span(now, "pre"); regular = Span(now, "regular"); post = Span(now, "post"); }
        // The line may belong to an earlier day than the current period: before the next opening it still shows the last one.
        var day = regular; var longDay = (From: pre.From, To: post.To);
        if (m.TryGetProperty("tradingPeriods", out var shown))
        {
            if (shown.ValueKind == JsonValueKind.Object) { day = Inner(shown, "regular", day); longDay = (Inner(shown, "pre", pre).From, Inner(shown, "post", post).To); }
            else if (shown.ValueKind == JsonValueKind.Array && shown.GetArrayLength() > 0 && shown[0].ValueKind == JsonValueKind.Array && shown[0].GetArrayLength() > 0) longDay = day = Span(shown[0][0]);
        }
        var line = new List<PricePoint>();
        if (r.TryGetProperty("timestamp", out var times) && r.GetProperty("indicators").GetProperty("quote")[0].TryGetProperty("close", out var c))
            for (int i = 0; i < Math.Min(times.GetArrayLength(), c.GetArrayLength()); i++)
                if (c[i].ValueKind == JsonValueKind.Number) { long t = times[i].GetInt64(); line.Add(new(t, (float)c[i].GetDouble(), !oneDay || !extended || t >= day.From && t < day.To ? Trading.Open : t < day.From ? Trading.Pre : Trading.After)); }
        PricePoint? outside = oneDay && extended && line.Count > 0 && line[^1].Part != Trading.Open ? line[^1] : null;
        return new Quote(symbol, name, Word("currency"), price, oneDay ? Number("previousClose", Number("chartPreviousClose", price)) : Number("chartPreviousClose", price), [.. line])
        {
            Kind = Word("instrumentType"), Digits = (int)Number("priceHint", 2), HasExtended = extended, PreStart = pre.From, Start = regular.From, End = regular.To, AfterEnd = post.To, Day = day, LongDay = longDay, LastTrade = last, Read = at.ToUnixTimeSeconds(),
            Low = Number("regularMarketDayLow"), High = Number("regularMarketDayHigh"), YearLow = Number("fiftyTwoWeekLow"), YearHigh = Number("fiftyTwoWeekHigh"), Extended = outside?.Value, ExtendedPart = outside?.Part ?? Trading.Closed,
        };
        static (long, long) Span(JsonElement e, string? key = null) { if (key is not null && !e.TryGetProperty(key, out e)) return default; return (e.GetProperty("start").GetInt64(), e.GetProperty("end").GetInt64()); }
        static (long From, long To) Inner(JsonElement e, string key, (long, long) other) => e.TryGetProperty(key, out var a) && a.GetArrayLength() > 0 && a[a.GetArrayLength() - 1].GetArrayLength() > 0 ? Span(a[a.GetArrayLength() - 1][0]) : other;
    }
}
