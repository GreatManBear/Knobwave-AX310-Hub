using System.IO.Enumeration;
namespace Knobwave.Data;

/// One list from both homes. What Home Assistant has as well is left out of Google Home's part, while Home Assistant is there.
public static class Doubles
{
    static string said = "";
    public static List<Entity> Merge(IReadOnlyList<Entity> ha, IReadOnlyList<Entity> google, bool connected)
    {
        var hidden = Config.Current.HomeHidden; bool Shown(Entity e) => !hidden.Any(h => FileSystemName.MatchesSimpleExpression(h, e.Id));
        var a = ha.Where(Shown).ToList(); var b = google.Where(Shown).ToList(); if (!connected || a.Count == 0 || b.Count == 0) return [.. a, .. b];
        // Only a clear pair counts: the same kind and name, and one of it on each side.
        var twice = b.Where(g => a.Count(h => Same(h, g)) == 1 && a.First(h => Same(h, g)) is var one && b.Count(x => Same(one, x)) == 1).ToList();
        string now = string.Join(", ", twice.Select(x => x.Id)); if (now != said) { said = now; Log.Write("in both homes, taken from Home Assistant: " + (now == "" ? "none" : now)); }
        return [.. a, .. b.Except(twice)];
    }
    /// The same camera at Google Home, which can talk and answer the door: one name on each side, or none.
    public static Entity? Twin(Entity h, IEnumerable<Entity> things)
    {
        static bool Camera(Entity x) => x.Domain is "camera" or "live"; var all = things.Where(Camera).ToList(); var g = all.Where(x => x.FromGoogle && Named(h, x)).ToList();
        return g.Count == 1 && all.Count(x => !x.FromGoogle && Named(x, g[0])) == 1 ? g[0] : null;
    }
    /// Cameras stay in the list: see Twin.
    static bool Same(Entity h, Entity g) => h.Domain == g.Domain && h.Domain is not ("camera" or "live" or "sensor" or "binary_sensor") && Named(h, g);
    static bool Named(Entity h, Entity g) => Is(h.Name, g.Name) || g.Area is { Length: > 0 } r && Is(h.Name, r + " " + g.Name);
    static bool Is(string h, string g) => h.Equals(g, StringComparison.OrdinalIgnoreCase) || h.Equals(g + " " + g, StringComparison.OrdinalIgnoreCase); // "Hallway Hallway": a device and its only part
}
