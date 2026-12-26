using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Everything one light, thermostat, speaker or blind can do, opened by holding its tile or tapping its dots.
sealed class OptionsPage(Engine e)
{
    static readonly (string Name, int Kelvin, SKColor Look)[] whites = [("Warm", 2700, new(0xFF, 0xD0, 0x90)), ("Neutral", 4000, new(0xFF, 0xF0, 0xDC)), ("Cool", 6000, new(0xDC, 0xEA, 0xFF))];
    static readonly int[] colours = [0xFF3B30, 0xFF9500, 0xFFD60A, 0x34C759, 0x32ADE6, 0x3A5BFF, 0xAF52DE, 0xFF4F9A];
    static readonly (string Name, int Minutes)[] fans = [("Off", 0), ("5 min", 5), ("15 min", 15), ("30 min", 30), ("1 hour", 60)];
    static readonly SKRect slider = new(24, 0, 776, 56); string id = ""; double drag = -1; string picked = "";
    Entity? Item => e.Things.FirstOrDefault(x => x.Id == id); public bool Open => id != "";
    public void Show(Entity x) { id = x.Id; drag = -1; picked = ""; e.Redraw(); }
    public void Close() { id = ""; e.Redraw(); }

    /// The parts this thing has, from top to bottom.
    List<(string Kind, float Y)> Rows(Entity x)
    {
        float y = 118; var l = new List<(string, float)>(); void Add(string k, float h) { l.Add((k, y)); y += h; }
        if (x.Level is not null) Add("level", 104); if (x.Modes.Count > 1) Add("modes", 100); if (x.FanTimer) Add("fan", 100); if (x.White) Add("white", 98); if (x.Colour) Add("colour", 98); return l;
    }
    static SKRect Cell(int i, int n, float y, float h) { float w = (752 - 8 * (n - 1)) / (float)n; return SKRect.Create(24 + i * (w + 8), y, w, h); }
    static readonly SKRect power = new(520, 18, 716, 74);
    static string Nice(string mode) => mode switch { "heatcool" or "heat_cool" => "Auto", "fan_only" => "Fan", _ => char.ToUpper(mode[0]) + mode[1..].Replace('_', ' ') };
    public void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); VideoPage.PaintCorner(c, false); if (Item is not { } x) { c.Label("It is not there any more", 400, 240, 24, Draw.Text, true, SKTextAlign.Center); return; }
        c.Glyph(HomePage.Glyph(x), 48, 46, 30, x.On ? Draw.Accent : Draw.Dim); c.Label(x.Name, 84, 44, 24, Draw.Text, true, max: 420); c.Label(x.Words, 84, 72, 18, Draw.Dim, max: 420);
        if (x.Domain != "climate") { c.Box(power, x.On ? Draw.Raised : Draw.Accent, 28); c.Label(x.Domain == "cover" ? x.On ? "Close" : "Open" : x.On ? "Turn off" : "Turn on", power.MidX, power.MidY + 7, 20, x.On ? Draw.Text : Draw.OnAccent, true, SKTextAlign.Center); }
        foreach (var (kind, y) in Rows(x))
        {
            c.Label(kind switch { "level" => x.Domain == "media_player" ? "Volume" : x.Domain == "cover" ? "Position" : x.Domain == "fan" ? "Speed" : "Brightness", "modes" => "Mode", "fan" => x.FanOn ? "Fan, running" : "Fan", "white" => "White", _ => "Colour" }, 24, y, 18, Draw.Dim);
            if (kind == "level") { double v = drag >= 0 ? drag : x.On || x.Domain is "media_player" or "cover" ? x.Level ?? 0 : 0; var r = slider with { Top = y + 14, Bottom = y + 70 }; c.Label($"{v * 100:0}%", 776, y, 18, Draw.Text, true, SKTextAlign.Right); c.Box(r, Draw.Raised, 16); if (v > 0) { c.Save(); using var rr = new SKRoundRect(r, 16); c.ClipRoundRect(rr, antialias: true); c.DrawRect(r.Left, r.Top, r.Width * (float)v, r.Height, Draw.Fill(Draw.Accent)); c.Restore(); } }
            else if (kind == "modes") for (int i = 0; i < Math.Min(6, x.Modes.Count); i++) { var r = Cell(i, Math.Min(6, x.Modes.Count), y + 14, 60); bool on = x.State == x.Modes[i]; c.Box(r, on ? Draw.Accent : Draw.Raised, 14); c.Label(Nice(x.Modes[i]), r.MidX, r.MidY + 7, 19, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 8); }
            else if (kind == "fan") for (int i = 0; i < fans.Length; i++) { var r = Cell(i, fans.Length, y + 14, 60); bool on = fans[i].Minutes == 0 && !x.FanOn; c.Box(r, on ? Draw.Accent : Draw.Raised, 14); c.Label(fans[i].Name, r.MidX, r.MidY + 7, 19, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, r.Width - 8); }
            else if (kind == "white") for (int i = 0; i < 3; i++) { var r = Cell(i, 3, y + 14, 58); c.Box(r, whites[i].Look, 14); c.Label(whites[i].Name, r.MidX, r.MidY + 7, 19, Draw.OnAccent, true, SKTextAlign.Center); if (picked == "w" + i) c.Glyph(Icons.Check, r.Left + 26, r.MidY, 20, Draw.OnAccent); }
            else for (int i = 0; i < colours.Length; i++) { var r = Cell(i, colours.Length, y + 14, 58); c.Box(r, new SKColor((uint)colours[i] | 0xFF000000), 14); if (picked == "c" + i) c.Glyph(Icons.Check, r.MidX, r.MidY, 24, Draw.OnAccent); }
        }
    }
    public void Touch(TouchEvent t)
    {
        e.Redraw(); if (t.Phase == TouchPhase.Down && t.X > 730 && t.Y < 64) { Close(); return; } if (Item is not { } x) return; var home = e.HomeOf(x); var rows = Rows(x);
        if (drag >= 0 || t.Phase == TouchPhase.Down && rows.Any(r => r.Kind == "level" && t.Y >= r.Y && t.Y <= r.Y + 78)) { if (t.Phase != TouchPhase.Up) drag = Math.Clamp((t.X - 24) / 752.0, 0, 1); else { home.SetLevel(x, drag); drag = -1; } return; }
        if (t.Phase != TouchPhase.Down) return;
        if (x.Domain != "climate" && power.Contains(t.X, t.Y)) { if (!x.Moving) home.Send(x, !x.On); return; }
        foreach (var (kind, y) in rows) if (t.Y >= y + 8 && t.Y <= y + 80)
            {
                int n = kind == "modes" ? Math.Min(6, x.Modes.Count) : kind == "fan" ? fans.Length : kind == "white" ? 3 : colours.Length, i = Math.Clamp((int)((t.X - 24) / (760f / n)), 0, n - 1);
                if (kind == "modes") home.Choose(x, "mode", x.Modes[i]); else if (kind == "fan") { home.Choose(x, "fan", fans[i].Minutes); e.Toast(fans[i].Minutes == 0 ? "Fan off" : $"Fan on for {fans[i].Name}"); } else if (kind == "white") { picked = "w" + i; home.Choose(x, "white", whites[i].Kelvin); } else if (kind == "colour") { picked = "c" + i; home.Choose(x, "colour", colours[i]); } return;
            }
    }
}
