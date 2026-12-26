using System.Globalization;
using System.Net;
using System.Xml.Linq;
namespace Knobwave.Data;

public enum Topic { Top, Markets, Stocks, Deals }
public sealed record Headline(string Title, string Link, DateTimeOffset Published, string Source, Topic Topic);

/// Headlines from RSS and Atom feeds, newest first. Feeds keep odd things pinned for years, so age decides, not order.
public static class News
{
    static readonly TimeSpan Oldest = TimeSpan.FromHours(36);

    /// "google:top" and "google:business" are Google News for this PC's region and language.
    static string Address(string feed)
    {
        if (!feed.StartsWith("google:", StringComparison.OrdinalIgnoreCase)) return feed;
        string land = RegionInfo.CurrentRegion.TwoLetterISORegionName, tongue = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, topic = feed[7..].ToLowerInvariant();
        return $"https://news.google.com/rss{(topic is "" or "top" ? "" : "/headlines/section/topic/" + Uri.EscapeDataString(topic.ToUpperInvariant()))}?hl={tongue}-{land}&gl={land}&ceid={land}:{tongue}";
    }

    public static async Task<IReadOnlyList<Headline>> Read(HttpClient http, Config g)
    {
        var feeds = g.NewsFeeds.Select(f => (Address(f), Topic.Top)).Concat(g.MarketFeeds.Select(f => (Address(f), Topic.Markets))).ToList();
        if (g.StockNews && g.Watchlist.Count > 0) feeds.Add((Yahoo(g.Watchlist.Select(s => s.Symbol)), Topic.Stocks));
        int read = 0; var all = await Task.WhenAll(feeds.Select(async f =>
        {
            try { var got = await Load(http, f.Item1, f.Item2); Interlocked.Increment(ref read); return got; }
            catch (Exception e) { Log.Write($"feed {new Uri(f.Item1).Host}: {e.Message}"); return []; }
        }));
        if (read == 0 && feeds.Count > 0) throw new Exception("no feed could be read"); return Fresh(all.SelectMany(x => x), DateTimeOffset.Now);
    }

    /// Deals have a list of their own: there are so many that no headline would be left between them.
    public static async Task<IReadOnlyList<Headline>> Deals(HttpClient http, Config g)
    {
        var all = await Task.WhenAll(g.DealFeeds.Select(async f => { try { return await Load(http, f, Topic.Deals); } catch (Exception e) { Log.Write($"deals {(Uri.TryCreate(f, UriKind.Absolute, out var u) ? u.Host : f)}: {e.Message}"); return []; } })); return Fresh(all.SelectMany(x => x), DateTimeOffset.Now);
    }

    static string Yahoo(IEnumerable<string> symbols) => "https://feeds.finance.yahoo.com/rss/2.0/headline?region=US&lang=en-US&s=" + string.Join(',', symbols.Select(Uri.EscapeDataString));
    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (System.Net.Http.Headers.EntityTagHeaderValue? Tag, DateTimeOffset? At, List<Headline> Had)> last = new();
    /// Where a site can say "nothing new", the feed is not downloaded again.
    static async Task<List<Headline>> Load(HttpClient http, string address, Topic topic)
    {
        using var q = new HttpRequestMessage(HttpMethod.Get, address); if (last.TryGetValue(address, out var was)) { if (was.Tag is { } t) q.Headers.IfNoneMatch.Add(t); q.Headers.IfModifiedSince = was.At; }
        using var r = await http.SendAsync(q, HttpCompletionOption.ResponseHeadersRead); if (r.StatusCode == HttpStatusCode.NotModified && was.Had is { } had) return [.. had.Select(h => h with { Topic = topic })]; r.EnsureSuccessStatusCode();
        using var s = await r.Content.ReadAsStreamAsync(); var got = Parse(await XDocument.LoadAsync(s, LoadOptions.None, default), topic); if (r.Headers.ETag is not null || r.Content.Headers.LastModified is not null) last[address] = (r.Headers.ETag, r.Content.Headers.LastModified, got); return got;
    }
    public static Task<List<Headline>> About(HttpClient http, string symbol) => Load(http, Yahoo([symbol]), Topic.Stocks);

    public static List<Headline> Parse(XDocument doc, Topic topic)
    {
        XNamespace atom = "http://www.w3.org/2005/Atom"; var list = new List<Headline>();
        void Add(string? title, string? link, string? date, string? source)
        {
            title = WebUtility.HtmlDecode(title ?? "").Trim(); link = (link ?? "").Trim(); if (title == "" || Date(date) is not { } when) return;
            if (source is { Length: > 0 } && title.EndsWith(" - " + source)) title = title[..^(source.Length + 3)]; list.Add(new(title, link, when, source is { Length: > 0 } ? source : Site(link), topic));
        }
        foreach (var i in doc.Descendants("item")) Add((string?)i.Element("title"), (string?)i.Element("link"), (string?)i.Element("pubDate"), (string?)i.Element("source"));
        foreach (var i in doc.Descendants(atom + "entry")) Add((string?)i.Element(atom + "title"), (string?)i.Element(atom + "link")?.Attribute("href"), (string?)(i.Element(atom + "published") ?? i.Element(atom + "updated")), null);
        return list;
    }

    /// Newest first, each story once, nothing old unless there is nothing else.
    public static List<Headline> Fresh(IEnumerable<Headline> all, DateTimeOffset now)
    {
        var seen = new HashSet<string>(); var list = all.Where(h => h.Published < now.AddHours(1)).OrderByDescending(h => h.Published).Where(h => seen.Add(new string([.. h.Title.ToLowerInvariant().Where(char.IsLetterOrDigit).Take(48)]))).ToList();
        var fresh = list.Where(h => now - h.Published < Oldest).ToList(); return fresh.Count >= 5 ? fresh : [.. list.Where(h => now - h.Published < TimeSpan.FromDays(7)).Take(20)];
    }

    /// "CNBC" from https://www.cnbc.com/…
    static string Site(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var u)) return ""; var p = u.Host.Split('.'); string s = p.Length < 2 ? u.Host : p[^2].Length <= 3 && p.Length > 2 && p[^1].Length == 2 && p[^2] is "co" or "com" ? p[^3] : p[^2];
        return s.Length <= 4 ? s.ToUpperInvariant() : char.ToUpperInvariant(s[0]) + s[1..];
    }
    static DateTimeOffset? Date(string? s) => DateTimeOffset.TryParse(s?.Trim().Replace("EST", "-0500").Replace("EDT", "-0400"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}
