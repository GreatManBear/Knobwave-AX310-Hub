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
    public static List<string> Line(IEnumerable<Heard> apps, IReadOnlyList<string> slots, string playing = "")
    {
        var all = apps.ToList(); var at = new string?[Count];
        for (int i = 0; i < Count; i++) if (Pin(slots[i])) at[i] = slots[i];
        all.RemoveAll(a => at.Contains(a.Key));
        int g = slots.ToList().IndexOf(Game);
        if (g >= 0 && all.Where(a => a.IsGame).OrderByDescending(a => a.Active).ThenByDescending(a => a.Key == playing).ThenBy(a => a.Idle).Select(a => a.Key).FirstOrDefault() is { } game) { at[g] = game; all.RemoveAll(a => a.Key == game); }

        var rest = all.OrderBy(a => a.Key == System).ToList(); int free = at.Count(x => x is null);
        for (int j = free; j < rest.Count; j++)
        {   // The order stays put, so a knob never changes meaning under your hand. Only a sound replaces an app that has been silent for a while.
            if (!rest[j].Active || rest[j].Key == System) continue;
            int quiet = -1; for (int i = 0; i < free; i++) if (!rest[i].Active && (rest[i].Idle > 30000 || rest[i].Key == System) && (quiet < 0 || rest[i].Key == System || rest[quiet].Key != System && rest[i].Idle > rest[quiet].Idle)) quiet = i;
            if (quiet >= 0) (rest[quiet], rest[j]) = (rest[j], rest[quiet]);
        }
        var line = new List<string>(); int next = 0;
        for (int i = 0; i < Count; i++) line.Add(at[i] ?? (next < rest.Count ? rest[next++].Key : ""));
        while (next < rest.Count) line.Add(rest[next++].Key);
        while (line.Count > 0 && line[^1] == "") line.RemoveAt(line.Count - 1);
        return line;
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
