using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// New mail, messages and alerts from the programs on the PC. Tap one to open its program there, x to close it here and in Windows.
sealed class InboxPage(Engine e) : Page(e)
{
    public override string Name => "Inbox"; public const string Mail = "Mail"; const int Top = 116, RowH = 94;
    readonly Glide list = new(); string filter = ""; int downX, downY; bool moved; DateTimeOffset seen; double clearAt = -9;
    public override void Enter() { list.Reset(); filter = ""; seen = Config.Current.NoticesSeen; E.Notices.See(); }
    public override void Leave() => E.Notices.See();
    public void Only(string what) { filter = what; list.Reset(); E.Redraw(); }
    public override bool Reselect() { bool was = filter != "" || list.Pos > 0; Only(""); return was; }
    static bool On => Config.Current.Notices;
    List<Notice> Shown => [.. E.Notices.Items.Where(n => filter == "" || (filter == Mail ? n.Mail : n.App == filter))];
    /// All, mail, and the programs with the most.
    List<(string Text, string Value, int Count)> Pills
    {
        get
        {
            var all = E.Notices.Items; int mail = all.Count(n => n.Mail); var l = new List<(string, string, int)> { ("All", "", all.Count) }; if (mail > 0) l.Add((Mail, Mail, mail));
            foreach (var g in all.Where(n => !n.Mail).GroupBy(n => n.App).OrderByDescending(g => g.Count()).Take(3)) l.Add((g.Key, g.Key, g.Count())); if (filter != "" && l.All(p => p.Item2 != filter)) l.Add((filter, filter, 0)); return l;
        }
    }
    List<(SKRect R, string Text, string Value)> Placed()
    {
        float x = 12; var l = new List<(SKRect, string, string)>(); foreach (var (text, value, n) in Pills) { string s = $"{(text.Length > 14 ? text[..13] + "…" : text)}  {n}"; float w = Draw.Measure(s, 17, true) + 34; if (x + w > Clear.Left - 8) break; l.Add((SKRect.Create(x, 64, w, 42), s, value)); x += w + 8; } return l;
    }
    static readonly SKRect Clear = new(688, 64, 788, 106), Start = new(250, 330, 550, 392); int Max(int n) => Math.Max(0, n * RowH - (480 - Top) + 4);
    public override int WaitMs => list.Moving ? 25 : clearAt > 0 ? 500 : 60000;
    public override bool Tick() { bool c = list.Tick(Max(Shown.Count)); if (clearAt > 0 && Engine.Now - clearAt > 3) { clearAt = -9; c = true; } return c; }

    static SKRect Row(int i, int pos) => SKRect.Create(12, Top + i * RowH - pos, 776, RowH - 8);
    public override void Paint(SKCanvas c)
    {
        if (!On || E.Notices.Denied)
        {
            c.Glyph(Icons.Bell, 400, 160, 56, Draw.Accent); c.Label(On ? "Windows does not allow it" : "Mail, messages and alerts from your PC", 400, 240, 24, Draw.Text, true, SKTextAlign.Center);
            c.Label(On ? "Turn on notification access for desktop apps" : "What Windows' notifications show, also here. It stays on this PC.", 400, 276, 18, Draw.Dim, false, SKTextAlign.Center); c.Box(Start, Draw.Accent, 31); c.Label(On ? "Open Windows' settings" : "Turn on", Start.MidX, Start.MidY + 7, 20, Draw.OnAccent, true, SKTextAlign.Center); return;
        }
        var l = Shown; if (E.Notices.Items.Count == 0) { c.Glyph(Icons.Check, 400, 210, 48, Draw.Dim); c.Label("Nothing new", 400, 280, 22, Draw.Dim, false, SKTextAlign.Center); return; }
        foreach (var (r, text, value) in Placed()) { bool on = value == filter; c.Box(r, on ? Draw.Accent : Draw.Raised, 21); c.Label(text, r.MidX, r.MidY + 6, 17, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        if (l.Count > 0) { bool sure = clearAt > 0; c.Box(Clear, sure ? Draw.Down : Draw.Raised, 21); c.Label(sure ? "Sure?" : "Clear", Clear.MidX, Clear.MidY + 6, 17, sure ? Draw.Bg : Draw.Text, true, SKTextAlign.Center); }
        c.Save(); c.ClipRect(new SKRect(0, Top - 4, 800, 480));
        for (int i = 0; i < l.Count; i++)
        {
            var r = Row(i, list.Pos); if (r.Bottom < Top - 4 || r.Top > 480) continue; var n = l[i]; bool fresh = n.At > seen; c.Box(r, fresh ? Draw.Raised : Draw.Panel);
            c.AppIcon(Icon(n, E.Redraw), n.App, SKRect.Create(r.Left + 16, r.Top + 21, 44, 44), Draw.Accent); float x = r.Left + 78, end = r.Right - 64; string ago = NewsView.Ago(n.At); c.Label(ago, end, r.Top + 27, 15, fresh ? Draw.Accent : Draw.Dim, false, SKTextAlign.Right);
            c.Label(n.Title, x, r.Top + 28, 19, Draw.Text, true, max: end - x - Draw.Measure(ago, 15, false) - 14); if (n.More != "") { c.Label(n.Text, x, r.Top + 52, 17, Draw.Text, max: end - x); c.Label(n.More, x, r.Top + 74, 15, Draw.Dim, max: end - x); } else c.Wrapped(n.Text, x, r.Top + 52, 17, Draw.Dim, end - x, 2, 22);
            c.Glyph(Icons.Close, r.Right - 30, r.MidY, 18, Draw.Dim);
        }
        c.Restore(); int max = Max(l.Count); if (max > 0) { float view = 480 - Top, h = view * view / (view + max); c.Box(SKRect.Create(794, Top + (view - h) * list.Pos / max, 4, h), Draw.Line, 2); }
    }
    internal static SKImage? Icon(Notice n, Action ready) => n.Do == "" ? null : Shell.Icon(n.Do, ready);

    public override void Touch(TouchEvent t)
    {
        E.Redraw(); if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; moved = false; list.Down(); return; }
        if (!moved && Math.Abs(t.Y - downY) > 14) moved = true; var l = Shown; if (moved && downY >= Top) list.Move(downY - t.Y, Max(l.Count)); if (t.Phase != TouchPhase.Up) return; list.Up(); if (moved) return;
        if (!On) { if (Start.Contains(downX, downY)) { seen = Config.Current.NoticesSeen = DateTimeOffset.Now; Config.Current.Notices = true; Config.Save(); } return; }
        if (E.Notices.Denied) { if (Start.Contains(downX, downY)) Actions.Run(E, "ms-settings:privacy-notifications"); return; }
        if (downY < Top - 4)
        {
            if (Clear.Contains(downX, downY) && l.Count > 0) { if (clearAt < 0) clearAt = Engine.Now; else { clearAt = -9; E.Notices.Remove(l); filter = ""; list.Reset(); } }
            else if (Placed().FirstOrDefault(p => p.R.Contains(downX, downY)) is { Text: not null } p) Only(p.Value); return;
        }
        int i = (downY - Top + list.Pos) / RowH; if (i < 0 || i >= l.Count) return; var n = l[i]; if (downX > 726) { E.Notices.Remove([n]); return; }
        if (n.Do == "") E.Toast(n.App + " cannot be opened from here", 2.5); else { Actions.Run(E, n.Do); E.Toast($"{n.App} on your PC", 2); }
    }
}
