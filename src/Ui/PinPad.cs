using AX310Hub.Data; using AX310Hub.Deck;
using SkiaSharp;
namespace AX310Hub.Ui;

/// The deck's own number pad for locks and doors that want a PIN. The PIN stays in here until it is handed to Google,
/// is wiped right after, and is never saved or logged.
sealed class PinPad(Engine e)
{
    enum Step { Typing, Opening, Checking, Done }
    static readonly string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "del", "0", "ok"]; static readonly SKRect cancel = new(90, 396, 290, 456);
    Entity? item; Step step; string pin = "", note = ""; bool bad; double since; int asked; string? down; GoogleHome G => e.Google;
    public bool Open => item is not null;
    public int WaitMs => step == Step.Typing ? 1000 : 150;

    /// Things known to ask for a PIN get the pad at the first tap; it takes the place of tapping twice.
    public bool Offer(Entity x) { if (x.On || !Config.Current.PinDevices.Contains(x.Id)) return false; Show(x); return true; }
    void Show(Entity x) { item = x; step = Step.Typing; pin = note = ""; bad = false; asked = 0; down = null; since = Engine.Now; e.Redraw(); }
    /// Google asked something after a tap. False: it is nothing this pad can answer.
    public bool Asked()
    {
        if (G.Prompt is not { } p || G.Tapped is not { } x) return false;
        if (p.Kind == "confirm" && x.Sensitive) { G.Answer(""); return true; } // it was tapped twice already
        if (p.Kind != "pin") return false; Learn(x); Show(x); return true;
    }
    static void Learn(Entity x) { if (Config.Current.PinDevices.Contains(x.Id)) return; Config.Current.PinDevices.Add(x.Id); Config.Save(); }
    public void Close() { if (item is null) return; pin = ""; if (step != Step.Done) G.Cancel(); item = null; e.Redraw(); }

    public bool Tick()
    {
        if (item is null) return false; var before = (step, note); bool opened = G.Entities.FirstOrDefault(x => x.Id == item.Id) is { } now && now.On && !item.On; double age = Engine.Now - since;
        void To(Step s, string n = "", bool wrong = false) { step = s; note = n; bad = wrong; since = Engine.Now; if (s is Step.Typing or Step.Done) pin = ""; }
        if (step is Step.Opening or Step.Checking)
        {
            if (opened) To(Step.Done);
            else if (G.Prompt is { } p && p.Id != asked)
            {
                if (step == Step.Checking) To(Step.Typing, "Wrong PIN. Try again.", true);
                else if (p.Kind == "other") { item = null; pin = ""; e.AskGoogle(); return true; }
                else { asked = p.Id; if (p.Kind == "pin") Learn(item); G.Answer(p.Kind == "pin" ? pin : ""); pin = ""; To(Step.Checking); }
            }
            else if (G.Note != "") To(Step.Typing, G.Note.Contains("maximum") ? "Too many tries. Wait a while." : G.Note, true);
            else if (age > 20) To(Step.Typing, "No answer. Check the door.", true);
        }
        else if (step == Step.Done && age > 1.6) { item = null; return true; }
        else if (step == Step.Typing && age > 45) { Close(); return true; }
        return before != (step, note);
    }
    static SKRect Key(int i) => SKRect.Create(396 + i % 3 * 132, 12 + i / 3 * 116, 124, 108);
    public void Paint(SKCanvas c)
    {
        var x = item!; bool cover = x.Domain == "cover", done = step == Step.Done; c.Clear(Draw.Bg);
        c.Glyph(done ? cover ? Icons.Check : Icons.Unlock : cover ? Icons.Window : Icons.Lock, 190, 92, 56, done ? Draw.Up : Draw.Accent);
        c.Label(done ? cover ? "Open" : "Unlocked" : (cover ? "Open " : "Unlock ") + x.Name, 190, 180, 26, done ? Draw.Up : Draw.Text, true, SKTextAlign.Center, 350);
        if (!done)
        {
            int n = step == Step.Typing ? pin.Length : 0; float gap = Math.Min(30, 330f / Math.Max(1, n)); for (int i = 0; i < n; i++) c.DrawCircle(190 + (i - (n - 1) / 2f) * gap, 236, 9, Draw.Fill(Draw.Text));
            string s = step == Step.Opening ? "Asking Google…" : step == Step.Checking ? "Checking…" : n > 0 ? "" : note != "" ? note : "Enter the PIN";
            c.Label(s, 190, n > 0 ? 290 : 243, 20, bad && n == 0 ? Draw.Down : Draw.Dim, bad && n == 0, SKTextAlign.Center, 360);
            c.Box(cancel, Draw.Raised, 30); c.Label("Cancel", cancel.MidX, cancel.MidY + 7, 20, Draw.Text, true, SKTextAlign.Center);
        }
        for (int i = 0; i < keys.Length; i++)
        {
            var r = Key(i); string k = keys[i]; bool ready = step == Step.Typing && (k is not ("ok" or "del") || pin != "");
            c.Box(r, k == down ? Draw.Line : k == "ok" && ready ? Draw.Accent : k is "ok" or "del" ? Draw.Panel : Draw.Raised, 16); var col = !ready ? Draw.Dim : k == "ok" ? Draw.OnAccent : Draw.Text;
            if (k == "del") c.Glyph(Icons.Delete, r.MidX, r.MidY, 28, col); else c.Label(k == "ok" ? "OK" : k, r.MidX, r.MidY + (k == "ok" ? 10 : 15), k == "ok" ? 28 : 42, col, true, SKTextAlign.Center);
        }
    }
    public void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Up) { down = null; e.Redraw(); return; }
        if (t.Phase != TouchPhase.Down || step == Step.Done) return; e.Redraw();
        if (t.X < 380) { if (t.Y > 380) Close(); return; }
        if (step != Step.Typing) return; int i = Math.Clamp((t.X - 392) / 132, 0, 2) + Math.Clamp((t.Y - 8) / 116, 0, 3) * 3; string k = down = keys[i]; since = Engine.Now;
        if (k == "del") { if (pin != "") pin = pin[..^1]; }
        else if (k != "ok") { if (pin.Length < 12) pin += k; }
        else if (pin != "") Send();
    }
    void Send()
    {
        note = ""; bad = false; since = Engine.Now;
        if (G.Entities.FirstOrDefault(x => x.Id == item!.Id) is { On: true }) { pin = ""; step = Step.Done; return; } // opened meanwhile: another press would lock it
        if (G.Prompt is { Kind: "pin" } p) { asked = p.Id; G.Answer(pin); pin = ""; step = Step.Checking; } else { asked = 0; step = Step.Opening; G.Tap(item!); }
    }
}
