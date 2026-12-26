namespace Knobwave.Data;

/// Says when something on the watchlist has moved a lot in a day: once at each full step (3%, 6%, 9%...), up or down.
public sealed class PriceWatch
{
    readonly Dictionary<string, (long Day, int Up, int Down)> told = [];
    /// What to say now, or null. What had already happened when the app started is not news.
    public string? Check(IEnumerable<Quote> quotes, double step, DateTimeOffset now)
    {
        if (step <= 0) { told.Clear(); return null; } var say = new List<string>();
        foreach (var q in quotes)
        {
            var phase = q.Phase(now); if (phase == Trading.Closed || q.PreviousClose <= 0) continue; double price = phase is Trading.Pre or Trading.After ? q.Extended ?? q.Price : q.Price;
            // before the opening, the day still counts from the last close; the crypto day is the one of its own prices
            double from = phase == Trading.Pre ? q.Price : q.PreviousClose, change = (price / from - 1) * 100; long day = q.Day.From != 0 && phase != Trading.Pre ? q.Day.From : q.Start; int at = (int)(Math.Abs(change) / step);
            bool known = told.TryGetValue(q.Symbol, out var t); if (!known) { told[q.Symbol] = (day, change > 0 ? at : 0, change < 0 ? at : 0); continue; }
            if (t.Day != day) t = (day, 0, 0); if (change > 0 && at > t.Up) { t.Up = at; say.Add($"{q.Name} is up {change:0.0}%, {q.Text(price)}"); } else if (change < 0 && at > t.Down) { t.Down = at; say.Add($"{q.Name} is down {-change:0.0}%, {q.Text(price)}"); } told[q.Symbol] = t;
        }
        return say.Count == 0 ? null : say.Count == 1 ? say[0] : $"{say[0]}   (+{say.Count - 1} more)";
    }
}
