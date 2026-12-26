using System.Diagnostics;
using System.Runtime.InteropServices;
using Knobwave.Data;
namespace Knobwave.Ui;

/// A tile on the Apps tab. Do is one of the actions below, or a program, file, folder or web address.
public sealed record Tile(string Name, string Do);

/// Everything a tile or a button can do. Written as text, so the settings file stays readable:
/// playpause, timer:5, keys:Ctrl+Shift+M, text:Hello, sound:C:\horn.mp3, tab:home, https://..., C:\...\app.exe.
/// Several in a row are joined with " && ".
static class Actions
{
    public sealed record Item(string Do, string Name, string Glyph);
    public static readonly Item[] All =
    [
        new("playpause", "Play / pause", Icons.Play), new("next", "Next track", Icons.Skip), new("previous", "Previous track", Icons.Previous), new("mutemic", "Microphone", Icons.Mic), new("mutepc", "Mute the PC", Icons.Mute), new("output", "Switch sound output", Icons.Volume), new("presets", "Sound presets", "\uE9E9"), new("nextpreset", "Next sound preset", "\uE9E9"),
        new("timer:5", "5 minute timer", "\uE916"), new("timer:25", "25 minute focus", "\uE916"), new("stopwatch", "Stopwatch", "\uE916"), new("clock", "Quick panel", "\uE823"), new("lights", "Lights", Icons.Bulb), new("display", "Display", Icons.Tv), new("clean", "Clean screen", Icons.Clean), new("coin", "Flip a coin", "\uE8EF"), new("dice", "Roll a die", "\uF158"),
        new("screenshot", "Screenshot", Icons.Snip), new("keys:Win+V", "Clipboard history", "\uE77F"), new("keys:Win+D", "Show the desktop", "\uE7F4"), new("keys:Win+.", "Emoji", "\uE76E"), new("keys:Win+Alt+R", "Record the game", "\uE7C8"), new("taskmgr.exe", "Task Manager", Icons.Gauge), new("ms-settings:", "Settings", "\uE713"),
        new("lock", "Lock the PC", Icons.Lock), new("screensoff", "Screens off", Icons.Moon), new("chrome", "Watch the PC's video here", Icons.Tv),
        new("discord:join", "Rejoin Discord call", "\uE717"), new("discord:leave", "Leave Discord call", "\uE778"), new("discord:mute", "Mute in Discord", Icons.Mic), new("discord:deafen", "Deafen in Discord", Icons.Mute),
        new("mail", "New mail", Icons.MailBox), new("deals", "Deals", "\uE719"), new("tab:mixer", "Mixer", Icons.Volume), new("tab:video", "Video", Icons.Play), new("tab:hub", "Hub", Icons.Globe), new("tab:home", "Home", Icons.Home), new("tab:security", "Security", Icons.Shield), new("tab:pc", "PC", Icons.Pc), new("tab:apps", "Apps", Icons.Apps), new("tab:inbox", "Inbox", Icons.Bell),
    ];
    public static bool IsProgram(string what) => Kind(what) == "";
    /// "timer:5" is a timer first, although it is also on the list above.
    public static string Kind(string what)
    {
        int i = what.IndexOf(':'); if (i > 1 && what[..i].ToLowerInvariant() is "timer" or "keys" or "text" or "sound" or "tab" or "time" or "discord" or "macro" or "preset") return what[..i].ToLowerInvariant();
        if (All.Any(a => a.Do.Equals(what, StringComparison.OrdinalIgnoreCase) && !a.Do.EndsWith(".exe") && a.Do != "ms-settings:")) return "own"; return what.Contains("://") ? "web" : "";
    }
    public static string Glyph(string what) => All.FirstOrDefault(a => a.Do.Equals(what, StringComparison.OrdinalIgnoreCase))?.Glyph ?? Kind(what) switch { "timer" => "\uE916", "keys" => Icons.Keyboard, "text" => "\uE8D2", "sound" => Icons.Volume, "tab" => Icons.Apps, "time" => "\uE823", "preset" => "\uE9E9", "macro" => "\uE945", "web" => Icons.Globe, _ => "" };

    static Stopwatch watch = new(); static string last = ""; static double lastAt = -10; static int lastFor; static Windows.Media.Playback.MediaPlayer? player;
    public static bool Ticking => watch.IsRunning;
    static string Clock(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    /// What a tile shows instead of its name while there is something to tell, and whether it is on.
    public static (string? Big, string? Small, bool On) Live(Engine e, Tile t)
    {
        string what = t.Do.ToLowerInvariant();
        if (what == "stopwatch" && watch.Elapsed > TimeSpan.Zero) return (Clock(watch.Elapsed), watch.IsRunning ? "Tap to stop" : "Tap to clear", watch.IsRunning);
        if (what.StartsWith("timer:") && e.TimerEnds > 0 && e.TimerFrom == what) return (Clock(TimeSpan.FromSeconds(Math.Ceiling(e.TimerLeft))), "Tap to cancel", true);
        if (what == "mutemic") return (null, e.Audio.State.Mic is { Muted: true } ? "Mic is muted" : "Mic is on", e.Audio.State.Mic is { Muted: true });
        if (what is "mail" or "tab:inbox" && e.Notices.Fresh.Count(n => what != "mail" || n.Mail) is > 0 and var fresh) return (null, what == "mail" ? $"{fresh} new mail" : $"{fresh} new", true);
        if (what == "mutepc" && e.Audio.State.Master is { Muted: true }) return (null, "PC is muted", true);
        if (what == "output") return (null, e.Audio.State.Outputs.FirstOrDefault(o => o.IsDefault)?.Name, false);
        if (what.StartsWith("preset:") && e.Audio.Chosen.Equals(what[7..], StringComparison.OrdinalIgnoreCase)) return (null, null, true); if (what is "presets" or "nextpreset" && e.Audio.Chosen != "") return (null, e.Audio.Chosen, false);
        if (what.StartsWith("macro:") && Macros.Running(what[6..])) return (null, "Running, tap to stop", true);
        if (what.StartsWith("discord:") && e.Discord is { Connected: true } dc)
            return what switch { "discord:join" => (null, dc.Now is { } on ? "In " + on.Name : dc.Last is { } c ? "Join " + c.Name : null, dc.Now is not null), "discord:mute" => (null, dc.Muted ? "Muted" : null, dc.Muted), "discord:deafen" => (null, dc.Deaf ? "Deafened" : null, dc.Deaf), _ => (null, null, false) };
        if (what is "coin" or "dice" && last.StartsWith(what) && Engine.Now - lastAt < 8) return (last[5..], t.Name, true);
        if (what.StartsWith("time:")) try { var now = TimeZoneInfo.ConvertTimeBySystemTimeZoneId(DateTime.Now, t.Do[5..].Trim()); return (now.ToString("t"), t.Name + (now.Date > DateTime.Today ? ", tomorrow" : now.Date < DateTime.Today ? ", yesterday" : ""), false); } catch (Exception x) when (x is TimeZoneNotFoundException or InvalidTimeZoneException) { return (null, "Unknown time zone", false); }
        return (null, null, false);
    }

    /// Runs on the UI thread.
    public static void Run(Engine e, string what)
    {
        what = what.Trim(); if (what == "") return;
        if (what.Contains(" && ")) { var steps = what.Split(" && "); _ = Task.Run(async () => { foreach (var s in steps) { e.Post(() => Run(e, s)); await Task.Delay(400); } }); return; }
        string low = what.ToLowerInvariant(), arg = what.Contains(':') ? what[(what.IndexOf(':') + 1)..] : "";
        switch (Kind(what) is "own" or "" or "web" or "discord" ? low : Kind(what))
        {
            case "mutemic": bool on = e.Audio.State.Mic is { Muted: true }; e.Audio.ToggleMute("mic"); e.Toast(on ? "Mic on" : "Mic muted"); return;
            case "mutepc": bool sound = e.Audio.State.Master is { Muted: true }; e.Audio.ToggleMute("master"); e.Toast(sound ? "Sound on" : "Sound off"); return;
            case "output":
                var o = e.Audio.State.Outputs; if (o.Count < 2) { e.Toast("There is only one sound output"); return; } int at = 0; while (at < o.Count && !o[at].IsDefault) at++; var to = o[(at + 1) % o.Count]; e.Audio.SetDefault(to.Id, false); e.Toast(to.Device == "" ? to.Name : $"{to.Name}, {to.Device}", 2.5); return;
            case "playpause": e.PlayPause(); return; case "next": Media.Next(); e.Toast("Next track"); return; case "previous": Media.Previous(); e.Toast("Previous track"); return;
            case "chrome": e.TakeOver(); return; case "lock": Power.LockWorkStation(); return; case "screensoff": Power.ScreensOff(); return; case "clock": e.OpenClock(); return; case "lights": e.OpenLights(); return; case "deals": e.OpenDeals(); return; case "mail": e.OpenInbox(InboxPage.Mail); return; case "display": e.OpenDisplay(); return; case "clean": e.Clean(); return;
            case "discord:join": Tell(e, e.Discord.Rejoin()); return; case "discord:leave": Tell(e, e.Discord.Leave()); return; case "discord:mute": Tell(e, e.Discord.Mute()); return; case "discord:deafen": Tell(e, e.Discord.Deafen()); return;
            case "screenshot": Open(e, "ms-screenclip:"); return;
            case "stopwatch": if (watch.IsRunning) watch.Stop(); else if (watch.Elapsed > TimeSpan.Zero) watch = new(); else watch.Start(); return;
            case "timer": if (e.TimerEnds > 0 && e.TimerFrom == low) e.StartTimer(0); else if (double.TryParse(arg, System.Globalization.CultureInfo.InvariantCulture, out var min) && min > 0) e.StartTimer(min * 60, low); return;
            case "coin": Tell(e, "coin", Random.Shared.Next(2) == 0 ? "Heads" : "Tails"); return; case "dice": Tell(e, "dice", (Random.Shared.Next(6) + 1).ToString()); return;
            case "tab": e.Go(arg.Trim()); return; case "time": return;
            case "keys": if (!Keys.Press(arg)) e.Toast("Unknown key in " + arg); return; case "text": Keys.Type(arg); return;
            case "macro": Macros.Toggle(e, arg); return; case "presets": e.OpenPresets(); return;
            case "preset": if (Audio.Presets.Find(arg) is { } p) { e.Audio.Use(p); e.Toast(p.Name); } else e.Toast("That preset is gone"); return;
            case "nextpreset": var l = Config.Current.Presets; if (l.Count == 0) { e.Toast("No presets yet"); return; } var n = l[(l.FindIndex(x => x.Name == e.Audio.Chosen) + 1) % l.Count]; e.Audio.Use(n); e.Toast(n.Name); return;
            case "sound": try { player ??= new(); player.Source = Windows.Media.Core.MediaSource.CreateFromUri(new Uri(Path.GetFullPath(arg.Trim()))); player.Play(); } catch (Exception x) { e.Toast("Could not play that"); Log.Write("sound: " + x.Message); } return;
            default: Open(e, what); return;
        }
    }
    static void Tell(Engine e, string kind, string s) { last = kind + ":" + s; lastAt = Engine.Now; e.Toast(s); int no = ++lastFor; _ = Task.Delay(8100).ContinueWith(_ => { if (no == lastFor) e.Redraw(); }); }
    static async void Tell(Engine e, Task<string> work) { try { e.Toast(await work, 2.5); } catch (Exception x) { Log.Write("action: " + x.Message); } }
    static void Open(Engine e, string what) => _ = Task.Run(() => { if (Launcher.Open(what) is { } why) e.Toast(why); });
}

/// Sends keys and text to the program in front.
static class Keys
{
    [StructLayout(LayoutKind.Explicit, Size = 40)] struct Input { [FieldOffset(0)] public int Type; [FieldOffset(8)] public ushort Vk; [FieldOffset(10)] public ushort Scan; [FieldOffset(12)] public uint Flags; }
    [DllImport("user32", SetLastError = true)] static extern uint SendInput(uint n, Input[] i, int size); [DllImport("user32", CharSet = CharSet.Unicode)] static extern short VkKeyScan(char c);
    static readonly Dictionary<string, ushort> names = new(StringComparer.OrdinalIgnoreCase) { ["ctrl"] = 0x11, ["control"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["enter"] = 0x0D, ["tab"] = 9, ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["backspace"] = 8, ["delete"] = 0x2E, ["del"] = 0x2E, ["insert"] = 0x2D,
        ["home"] = 0x24, ["end"] = 0x23, ["pageup"] = 0x21, ["pagedown"] = 0x22, ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28, ["printscreen"] = 0x2C, ["pause"] = 0x13, ["capslock"] = 0x14, ["plus"] = 0xBB, ["minus"] = 0xBD };
    static bool Extended(ushort vk) => vk is 0x5B or (>= 0x21 and <= 0x28) or 0x2C or 0x2D or 0x2E;
    /// Null if a part of it is not a key.
    public static List<ushort>? Parse(string combo)
    {
        var l = new List<ushort>(); foreach (var raw in combo.Split('+', StringSplitOptions.TrimEntries))
            if (names.TryGetValue(raw, out var vk)) l.Add(vk); else if (raw.Length > 1 && raw[0] is 'F' or 'f' && int.TryParse(raw[1..], out int f) && f is >= 1 and <= 24) l.Add((ushort)(0x6F + f)); else if (raw.Length == 1 && VkKeyScan(char.ToLowerInvariant(raw[0])) is var k && k != -1) l.Add((ushort)(k & 0xFF)); else return null;
        return l.Count > 0 ? l : null;
    }
    static Input Key(ushort vk, bool up) => new() { Type = 1, Vk = vk, Flags = (up ? 2u : 0) | (Extended(vk) ? 1u : 0) };
    /// Tests must not type into whatever is open: what would have been sent is kept here instead.
    public static List<string>? Kept;
    static void Send(Input[] i) { if (SendInput((uint)i.Length, i, Marshal.SizeOf<Input>()) != i.Length) Log.Write("keys were not accepted: the program in front may run as administrator"); }
    public static bool Press(string combo) { if (Parse(combo) is not { } k) return false; if (Kept is { } l) { lock (l) l.Add(combo); return true; } Send([.. k.Select(v => Key(v, false)), .. Enumerable.Reverse(k).Select(v => Key(v, true))]); return true; }
    public static void Type(string s) { if (Kept is { } l) { lock (l) l.Add("text " + s); return; } Send([.. s.SelectMany(c => new[] { new Input { Type = 1, Scan = c, Flags = 4 }, new Input { Type = 1, Scan = c, Flags = 6 } })]); }
}
