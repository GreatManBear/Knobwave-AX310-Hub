using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// The tabs of the deck: which are shown, and in what order.
static class Tabs
{
    public static string Glyph(string name) => Actions.All.FirstOrDefault(a => a.Do.Equals("tab:" + name, StringComparison.OrdinalIgnoreCase))?.Glyph ?? Icons.Card;
    public static bool Hidden(string name) => Config.Current.HiddenTabs.Contains(name, StringComparer.OrdinalIgnoreCase);
    /// All of them, sorted as chosen. A tab that came with an update goes to its usual place, behind the one it normally follows.
    public static List<string> Sorted(IReadOnlyList<string> all)
    {
        var l = Config.Current.TabOrder.Select(o => all.FirstOrDefault(a => a.Equals(o, StringComparison.OrdinalIgnoreCase))).OfType<string>().Distinct().ToList(); if (l.Count == 0) return [.. all];
        for (int i = 0; i < all.Count; i++) if (!l.Contains(all[i])) l.Insert(i == 0 ? 0 : l.IndexOf(all[i - 1]) + 1, all[i]); return l;
    }
    public static List<string> Shown(IReadOnlyList<string> all) => Sorted(all).Where(n => !Hidden(n)).ToList() is { Count: > 0 } l ? l : [all[0]];
    public static void Hide(string name, bool hide, IReadOnlyList<string> all)
    {
        var l = Config.Current.HiddenTabs.Where(h => !h.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList(); if (hide && Shown(all).Count > 1) l.Add(name.ToLowerInvariant()); Config.Current.HiddenTabs = l;
    }
    public static bool Move(string name, int by, IReadOnlyList<string> all)
    {
        var l = Sorted(all); int i = l.IndexOf(name), to = i + by; if (i < 0 || to < 0 || to >= l.Count) return false; (l[i], l[to]) = (l[to], l[i]); Config.Current.TabOrder = [.. l.Select(n => n.ToLowerInvariant())]; return true;
    }
}

/// Opened by holding a tab: tap one, then move or hide it.
sealed class TabsPage(Engine e) : Page(e)
{
    public override string Name => "Tabs"; public override bool FullScreen => true; string chosen = "";
    public void Choose(string name) => chosen = name;
    static SKRect Cell(int i) => SKRect.Create(12 + i % 5 * 156, 78 + i / 5 * 142, 148, 134); static SKRect Button(int i) => SKRect.Create(12 + i * 195, 408, 187, 60);
    public override bool Tick() => false;
    public override void Paint(SKCanvas c)
    {
        c.Clear(Draw.Bg); c.Label("Tabs", 24, 48, 24, Draw.Text, true); c.Label("Tap one, then move or hide it", 96, 47, 18, Draw.Dim); var all = Tabs.Sorted(E.TabNames);
        for (int i = 0; i < all.Count; i++)
        {
            var r = Cell(i); bool off = Tabs.Hidden(all[i]); if (all[i] == chosen) c.Box(new SKRect(r.Left - 3, r.Top - 3, r.Right + 3, r.Bottom + 3), Draw.Accent, 15); c.Box(r, off ? Draw.Panel : Draw.Raised);
            c.Glyph(Tabs.Glyph(all[i]), r.MidX, r.Top + 48, 34, off ? Draw.Dim : Draw.Accent); c.Label(all[i], r.MidX, r.Top + 94, 18, off ? Draw.Dim : Draw.Text, true, SKTextAlign.Center); if (off) c.Label("Hidden", r.MidX, r.Top + 117, 15, Draw.Dim, false, SKTextAlign.Center);
        }
        string[] b = ["Move left", "Move right", Tabs.Hidden(chosen) ? "Show" : "Hide", "Done"]; for (int i = 0; i < 4; i++) { var r = Button(i); c.Box(r, i == 3 ? Draw.Accent : Draw.Raised); c.Label(b[i], r.MidX, r.MidY + 7, 18, i == 3 ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center); }
    }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase != TouchPhase.Down) return; E.Redraw(); var all = Tabs.Sorted(E.TabNames); for (int i = 0; i < all.Count; i++) if (Cell(i).Contains(t.X, t.Y)) { chosen = all[i]; return; }
        for (int i = 0; i < 4; i++) if (Button(i).Contains(t.X, t.Y))
            {
                if (i == 3) { E.Back(); return; } if (i < 2) Tabs.Move(chosen, i == 0 ? -1 : 1, E.TabNames); else { bool hide = !Tabs.Hidden(chosen); Tabs.Hide(chosen, hide, E.TabNames); if (hide && !Tabs.Hidden(chosen)) E.Toast("One tab has to stay"); } E.Arrange(); Config.Save(); return;
            }
    }
}
