namespace Knobwave.Audio;

/// Which app sits on which of knobs 3 to 6. A pinned app keeps its knob even while it is closed, a game goes to its own knob,
/// and the other knobs take what is left, first of all whatever makes a sound.
public static class KnobPlan
{
    public const string Game = "game", System = "system sounds"; public const int Count = 4;
    public readonly record struct Heard(string Key, bool Active, long Idle, bool IsGame);
    /// What a knob goes back to when its app is unpinned.
    public static string Usual(int slot) => slot == 2 ? Game : "";
    public static bool Pin(string s) => s is not ("" or Game);

    /// The apps from knob 3 on. "" is a knob with nothing on it; pinned apps are listed whether they run or not.
    /// seats: who sat on each knob last (Seat). A program that closes its sound and comes back gets its own knob again, and the others stay put.
    public static List<string> Line(IEnumerable<Heard> apps, IReadOnlyList<string> slots, string playing = "", IReadOnlyList<string>? seats = null)
    {
        var all = apps.ToList(); var at = new string?[Count];
        for (int i = 0; i < Count; i++) if (Pin(slots[i])) at[i] = slots[i];
        all.RemoveAll(a => at.Contains(a.Key));
        int g = slots.ToList().IndexOf(Game);
        if (g >= 0 && all.Where(a => a.IsGame).OrderByDescending(a => a.Active).ThenByDescending(a => a.Key == playing).ThenBy(a => a.Idle).Select(a => a.Key).FirstOrDefault() is { } game) { at[g] = game; all.RemoveAll(a => a.Key == game); }

        // The knobs that are left: first everyone back to their own, then the others where nobody sat, or where whoever sat there is gone.
        string Sat(int i) => seats is null ? "" : seats[i];
        var rest = all.OrderBy(a => a.Key == System).ToList(); var on = new Heard?[Count]; var free = Enumerable.Range(0, Count).Where(i => at[i] is null).ToList();
        foreach (int i in free) { int own = rest.FindIndex(a => a.Key == Sat(i) && a.Key != System); if (own >= 0) { on[i] = rest[own]; rest.RemoveAt(own); } }
        while (rest.Count > 0 && free.Where(i => on[i] is null).OrderBy(i => Sat(i) == rest[0].Key ? 0 : Sat(i) == "" ? 1 : 2).Cast<int?>().FirstOrDefault() is { } empty) { on[empty] = rest[0]; rest.RemoveAt(0); }
        for (int j = 0; j < rest.Count; j++)
        {   // A knob never changes meaning under your hand. Only a sound replaces an app that has been silent for a while.
            if (!rest[j].Active || rest[j].Key == System) continue;
            var quiet = free.Where(i => on[i] is { Active: false } a && (a.Idle > 30000 || a.Key == System)).OrderByDescending(i => on[i]!.Value.Key == System).ThenByDescending(i => on[i]!.Value.Idle).ToList();
            if (quiet.Count > 0) { var gone = on[quiet[0]]!.Value; on[quiet[0]] = rest[j]; rest[j] = gone; }
        }
        var line = Enumerable.Range(0, Count).Select(i => at[i] ?? on[i]?.Key ?? "").Concat(rest.Select(a => a.Key)).ToList();
        while (line.Count > 0 && line[^1] == "") line.RemoveAt(line.Count - 1);
        return line;
    }

    /// Remembers who sits where. A game only borrows its knob, and an empty knob still belongs to whoever sat there last.
    public static void Seat(string[] seats, List<string> line, Func<string, bool> isGame)
    {
        for (int i = 0; i < Count && i < line.Count; i++) if (line[i] is not "" and var k && !isGame(k)) { for (int j = 0; j < Count; j++) if (seats[j] == k) seats[j] = ""; seats[i] = k; }
    }

    /// Pinned knobs next to Master stay where they are while the other apps slide.
    public static int Fixed(IReadOnlyList<string> slots) { int n = 0; while (n < Count && Pin(slots[n])) n++; return n == Count ? 0 : n; }

    /// The knobs after pinning an app to one of them, or to none (-1). Two pinned apps change places.
    public static List<string> Move(IReadOnlyList<string> slots, string key, int to)
    {
        var s = slots.ToList(); int from = s.IndexOf(key); if (from == to) return s;
        string other = to >= 0 ? s[to] : ""; if (to >= 0) s[to] = key;
        if (from >= 0) s[from] = Pin(other) ? other : Usual(from);
        return s;
    }
}

/// Tells games from other programs: by the folder a store installs them to, or because Windows' Game Bar knows them.
static class Games
{
    static readonly string[] stores = [@"\steamapps\common\", @"\XboxGames\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\Riot Games\", @"\Ubisoft Game Launcher\games\", @"\EA Games\", @"\Origin Games\"];
    static readonly string[] tools = [@"\Epic Games\Launcher\", @"\Riot Client\", @"\wallpaper_engine\", @"\SteamVR\", @"\Lossless Scaling\", @"\OBS Studio\", @"\Soundpad\", @"\Blender\"];
    public static bool Is(string? path)
    {
        if (path is null || tools.Any(t => path.Contains(t, StringComparison.OrdinalIgnoreCase))) return false;
        if (stores.Any(t => path.Contains(t, StringComparison.OrdinalIgnoreCase))) return true;
        try
        {
            string? dir = Path.GetDirectoryName(path); for (int i = 0; i < 4 && dir is not null; i++, dir = Path.GetDirectoryName(dir)) if (File.Exists(Path.Combine(dir, "MicrosoftGame.config"))) return true;
            using var known = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children"); if (known is null) return false;
            foreach (var n in known.GetSubKeyNames()) { using var k = known.OpenSubKey(n); if (path.Equals(k?.GetValue("MatchedExeFullPath") as string, StringComparison.OrdinalIgnoreCase)) return true; }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }
}
