namespace Knobwave.Audio;

/// Volumes to come back to, 0 to 100, or -1 for muted. What is left out stays as it is.
/// Apps by program name ("chrome"), or "game" for the game that runs, "voice" for calls, and "*" for everything else.
public sealed record Preset(string Name, Dictionary<string, int>? Apps = null, int? Master = null, int? Mic = null, string? Output = null);

public static class Presets
{
    public const string Voice = "voice", Rest = "*";
    static readonly HashSet<string> calls = new(StringComparer.OrdinalIgnoreCase) { "discord", "discordptb", "discordcanary", "ms-teams", "teams", "zoom", "slack", "skype", "telegram", "whatsapp", "whatsapp.root", "signal", "webex", "ts3client_win64", "teamspeak", "mumble", "guilded", "vesktop" };
    /// The ones to start with. They only weigh programs against each other: master and the output stay as they are.
    public static List<Preset> Starters => [new("Game first", new() { [KnobPlan.Game] = 100, [Voice] = 80, [Rest] = 35 }), new("Call first", new() { [Voice] = 100, [Rest] = 25 }), new("Quiet", new() { [Rest] = 30 }), new("All equal", new() { [Rest] = 100 })];

    public static Preset? Find(string name) => Config.Current.Presets.FirstOrDefault(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    /// What a preset says about an app. Windows' own sounds only follow when they are named.
    public static int? Level(Preset p, string key, bool game)
    {
        if (p.Apps is not { } a) return null; if (a.TryGetValue(key, out int v)) return v;
        if (game && a.TryGetValue(KnobPlan.Game, out v) || calls.Contains(key) && a.TryGetValue(Voice, out v)) return v; return key != KnobPlan.System && a.TryGetValue(Rest, out v) ? v : null;
    }
    /// Everything as it is set now.
    public static Preset Take(string name, AudioState s)
    {
        static int Of(Channel c) => c.Muted ? -1 : (int)MathF.Round(c.Volume * 100);
        return new(name, s.Apps.Where(a => a.Here && a.Key != "").ToDictionary(a => a.Key, Of), s.Master is { } m ? Of(m) : null, s.Mic is { } i ? Of(i) : null, s.Outputs.FirstOrDefault(o => o.IsDefault)?.Id);
    }
    /// In a few words, loudest first.
    public static string Says(Preset p, AudioState s)
    {
        string Name(string k) => k switch { KnobPlan.Game => "games", Voice => "calls", Rest => p.Apps!.Count == 1 ? "all apps" : "the rest", _ => s.Apps.FirstOrDefault(a => a.Key == k)?.Name ?? k };
        var l = (p.Apps ?? []).OrderBy(a => a.Key == Rest).ThenByDescending(a => a.Value).Select(a => Name(a.Key) + (a.Value < 0 ? " off" : " " + a.Value)).ToList(); if (p.Master is { } m) l.Insert(0, "master " + (m < 0 ? "off" : m)); if (l.Count == 0) return ""; string all = string.Join(", ", l); return char.ToUpper(all[0]) + all[1..];
    }
}
