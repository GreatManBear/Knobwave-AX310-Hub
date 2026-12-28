using Knobwave.Data; using Knobwave.Deck; using Knobwave.Video;
using SkiaSharp;
namespace Knobwave.Ui;

/// What comes after the video in the browser's tab: picked here, YouTube's queue or playlist, and its suggestions. The tab is asked when this
/// opens and after a change, never in between. Tap one to play it now; + puts it next, x takes it out again.
sealed class UpNext(Engine e)
{
    const int Top = 72, RowH = 96; readonly Glide list = new(); readonly Dictionary<string, SKImage?> pictures = [];
    TabVideo? tab; bool suggested, chosen, moved; int downX, downY; double asked, used, again; string url = "";
    public bool Open => tab is not null;
    /// Tests bring their own pictures.
    public static Func<string, Task<byte[]>> Picture = id => HubData.Http.GetByteArrayAsync($"https://i.ytimg.com/vi/{id}/mqdefault.jpg");

    public void Show(TabVideo t) { tab = t; t.Upcoming = null; chosen = suggested = false; list.Reset(); url = t.Url; used = asked = Engine.Now; again = 0; downX = downY = -1; t.ListNext(); }
    public void Close() { tab = null; foreach (var p in pictures.Values) p?.Dispose(); pictures.Clear(); }

    (Next Video, bool Mine)[] Rows => tab?.Upcoming is not { } u ? [] : suggested ? [.. u.More.Select(v => (v, false))] : [.. u.Planned.Select(v => (v, true)), .. u.Queue.Select(v => (v, false))];
    int Max => Math.Max(0, Rows.Length * RowH - (480 - Top) + 4);
    public int WaitMs => list.Moving ? 25 : tab?.Upcoming is null || again > 0 ? 250 : 1000;
    public bool Tick()
    {
        if (tab is not { } t) return false; double now = Engine.Now; if (now - used > 30) { Close(); return true; } // back to the video
        if (t.Url != url) { url = t.Url; again = now + 1.5; } if (again > 0 && now >= again) { again = 0; t.ListNext(); } // another video, with other suggestions once its page is there
        bool changed = list.Tick(Max); if (t.Listed) { t.Listed = false; changed = true; if (!chosen && t.Upcoming is { } u) suggested = u.Planned.Count + u.Queue.Count == 0; }
        return changed || t.Upcoming is null && now - asked is > 3 and < 4;
    }

    static readonly SKRect Queue = new(12, 12, 172, 58), Suggested = new(182, 12, 342, 58);
    static SKRect Row(int i, int pos) => SKRect.Create(12, Top + i * RowH - pos, 776, RowH - 8);
    public void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); var u = tab!.Upcoming; int n = u is null ? 0 : u.Planned.Count + u.Queue.Count;
        foreach (var (r, text, on) in new[] { (Queue, n > 0 ? $"Up next  {n}" : "Up next", !suggested), (Suggested, "Suggested", suggested) }) { c.Box(r, on ? Draw.Accent : Draw.Raised, 23); c.Label(text, r.MidX, r.MidY + 6, 18, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
        c.Label(tab.Title, 360, 42, 17, Draw.Dim, max: 360); c.Glyph(Icons.Close, 764, 35, 20, Draw.Text); var l = Rows;
        if (u is null) { bool old = Engine.Now - asked > 3; c.Label(old ? "Your browser did not answer" : "Asking your browser…", 400, 250, 22, Draw.Dim, false, SKTextAlign.Center); if (old) c.Label("The Chrome button needs its new version: reload it on chrome://extensions, then refresh the tab", 400, 286, 17, Draw.Dim, false, SKTextAlign.Center, 770); return; }
        if (l.Length == 0) { c.Label(suggested ? "No suggestions on this page" : "Nothing in the queue", 400, 250, 22, Draw.Dim, false, SKTextAlign.Center); if (!suggested) c.Label("Tap + on a suggestion to play it next", 400, 286, 17, Draw.Dim, false, SKTextAlign.Center); return; }
        c.Save(); c.ClipRect(new SKRect(0, Top - 4, 800, 480));
        for (int i = 0; i < l.Length; i++)
        {
            var r = Row(i, list.Pos); if (r.Bottom < Top - 4 || r.Top > 480) continue; var (v, mine) = l[i]; c.Box(r, mine ? Draw.Raised : Draw.Panel); var at = SKRect.Create(r.Left + 8, r.Top + 6, 135, 76); bool side = mine || suggested;
            c.Box(at, Draw.Line, 6); if (Thumb(v.Id) is { } p) { c.Save(); using var round = new SKRoundRect(at, 6); c.ClipRoundRect(round, antialias: true); c.DrawImage(p, at, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); c.Restore(); }
            if (v.Length is { Length: > 0 } s) { float w = Draw.Measure(s, 14, true) + 10; c.Box(new SKRect(at.Right - w - 3, at.Bottom - 22, at.Right - 3, at.Bottom - 3), new SKColor(0, 0, 0, 0xC8), 4); c.Label(s, at.Right - 8, at.Bottom - 7, 14, SKColors.White, true, SKTextAlign.Right); }
            float x = at.Right + 14, end = r.Right - (side ? 76 : 14); c.Wrapped(v.Title, x, r.Top + 28, 18, Draw.Text, end - x, 2, 22, true); c.Label(v.By ?? "", x, r.Top + 76, 15, mine ? Draw.Accent : Draw.Dim, max: end - x);
            if (side) c.Glyph(mine ? Icons.Close : Icons.Add, r.Right - 36, r.MidY, 22, mine ? Draw.Dim : Draw.Accent);
        }
        c.Restore(); int max = Max; if (max > 0) { float view = 480 - Top, h = view * view / (view + max); c.Box(SKRect.Create(794, Top + (view - h) * list.Pos / max, 4, h), Draw.Line, 2); }
    }
    /// Fetched once it is on the screen, and forgotten when this closes.
    SKImage? Thumb(string id)
    {
        if (pictures.TryGetValue(id, out var have)) return have; pictures[id] = null;
        _ = Task.Run(async () => { SKImage? p = null; try { p = SKImage.FromEncodedData(await Picture(id)); } catch (Exception x) when (x is HttpRequestException or TaskCanceledException or IOException) { } if (p is not null) e.Post(() => { if (Open && pictures.TryGetValue(id, out var h) && h is null) { pictures[id] = p; e.Redraw(); } else p.Dispose(); }); }); return null;
    }

    public void Touch(TouchEvent t)
    {
        e.Redraw(); used = Engine.Now; if (t.Phase == TouchPhase.Down) { downX = t.X; downY = t.Y; moved = false; list.Down(); return; }
        if (!moved && Math.Abs(t.Y - downY) > 14) moved = true; if (moved && downY >= Top) list.Move(downY - t.Y, Max); if (t.Phase != TouchPhase.Up) return; list.Up(); if (moved || tab is not { } on) return;
        if (downY < Top - 4) { if (downX > 730) Close(); else if (Queue.Contains(downX, downY) || Suggested.Contains(downX, downY)) { suggested = Suggested.Contains(downX, downY); chosen = true; list.Reset(); } return; }
        int i = (downY - Top + list.Pos) / RowH; var l = Rows; if (i < 0 || i >= l.Length) return; var (v, mine) = l[i];
        if (downX > 712 && (mine || suggested)) { on.Plan(v); if (!mine) e.Toast("Plays next: " + v.Title, 2.5); return; }
        on.Open(v.Id); Close(); e.Toast(v.Title, 3);
    }
}
