using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Presses things for the Home and Security pages and follows what comes of it. A lock, door or alarm that wants a PIN
/// gets a number pad, which closes as soon as the PIN is accepted. The tile then says "Unlocking" and the deck announces
/// "Unlocked", on any page, once the lock itself reports it. The PIN is wiped at once and never saved or logged.
sealed class PinPad(Engine e)
{
    enum Step { Typing, Checking, Accepted, Done }
    static readonly string[] keys = ["1", "2", "3", "4", "5", "6", "7", "8", "9", "del", "0", "ok"]; static readonly SKRect cancel = new(90, 396, 290, 456);
    Entity? item, pressed; bool want, follow; int no; Step step; string pin = "", note = ""; bool bad; double since; string? down; ISmartHome H => e.HomeOf((item ?? pressed)!);
    public bool Open => item is not null; public int WaitMs => step == Step.Typing ? 1000 : 150;
    /// The tile that waits for a second tap.
    public string Confirm { get; private set; } = ""; double confirmAt;

    static bool Known(Entity x) => x.NeedsPin || Config.Current.PinDevices.Contains(x.Id);
    static void Learn(Entity x) { if (Known(x)) return; Config.Current.PinDevices.Add(x.Id); Config.Save(); }
    /// A tap on a tile.
    public void Press(Entity x)
    {
        if (x.Readable || x.Domain == "climate") return; if (x.Moving) { e.Toast(x.Words); return; }
        bool on = !x.On; if (on && x.Domain is not "alarm_control_panel" && Known(x) || !on && x.Domain == "alarm_control_panel" && Known(x)) { Confirm = ""; Show(x, on); return; }
        if (x.Sensitive && Confirm != x.Id) { Confirm = x.Id; confirmAt = Engine.Now; e.Redraw(); return; }
        Confirm = ""; pressed = x; want = on; follow = true; H.Send(x, on, "", x.Sensitive); no = H.Last!.No; e.Redraw();
    }
    void Show(Entity x, bool on) { item = x; want = on; follow = false; To(Step.Typing); down = null; }
    void To(Step s, string n = "", bool wrong = false) { step = s; note = n; bad = wrong; since = Engine.Now; pin = ""; e.Redraw(); }
    public void Close() { if (item is null) return; pin = ""; item = null; e.Redraw(); }
    public void Leave() { if (follow || item is not null && step == Step.Checking) e.Watch((item ?? pressed)!, want, no); Close(); Confirm = ""; follow = false; }

    /// Returns true when something changed.
    public bool Tick()
    {
        if (Confirm != "" && Engine.Now - confirmAt > 6) { Confirm = ""; return true; }
        if (item is null)
        {
            if (!follow || H.Last is not { } r || r.No != no || r.Reply == Reply.Sending) return false; var x = pressed!; follow = false; if (r.Reply is Reply.Sent or Reply.Done) { if (x.Sensitive) e.Watch(x, want, no); return true; }
            switch (r.Reply)
            {
                case Reply.Pin or Reply.Wrong: Learn(x); Show(x, want); break;
                case Reply.Yes: Confirm = x.Id; confirmAt = Engine.Now; pressed = x; break;
                case Reply.Blocked: e.Toast("Too many tries. Wait a while."); break;
                case Reply.Failed: e.Toast($"{x.Name}: {(r.Note == "" ? "did not work" : r.Note)}"); break;
                case Reply.Quiet: e.Toast($"{x.Name} has not answered. Check it."); break;
            }
            return true;
        }
        double age = Engine.Now - since;
        if (step == Step.Done && age > 1.5 || step == Step.Accepted && age > 1.2 || step == Step.Typing && age > 45) { Close(); return true; }
        if (step is Step.Typing or Step.Accepted or Step.Done || H.Last is not { } a || a.No != no) return false; var now = H.Entities.FirstOrDefault(x => x.Id == item.Id);
        switch (a.Reply)
        {
            case Reply.Pin or Reply.Wrong: To(Step.Typing, "Wrong PIN. Try again.", true); return true;
            case Reply.Blocked: To(Step.Typing, "Too many tries. Wait a while.", true); return true;
            case Reply.Failed or Reply.Yes: To(Step.Typing, a.Note == "" ? "That did not work." : a.Note, true); return true;
            case Reply.Sent or Reply.Done when now?.Is(want) == true: To(Step.Done); return true;
            case Reply.Sent or Reply.Done or Reply.Quiet: e.Watch(item, want, no); To(Step.Accepted); return true;
        }
        if (age > 25) { To(Step.Typing, "No answer. Try again.", true); return true; }
        return false;
    }
    static string Verb(Entity x, bool on) => x.Domain switch { "lock" => on ? "Unlock" : "Lock", "alarm_control_panel" => on ? "Arm" : "Disarm", "cover" or "valve" => on ? "Open" : "Close", _ => on ? "Turn on" : "Turn off" };
    public static string Ask(Entity x) => "Tap again to " + Verb(x, !x.On).ToLowerInvariant();
    static SKRect Key(int i) => SKRect.Create(396 + i % 3 * 132, 12 + i / 3 * 116, 124, 108);
    public void Paint(SKCanvas c)
    {
        var x = item!; bool ok = step == Step.Accepted, done = step == Step.Done || ok; c.Clear(Draw.Bg);
        c.Glyph(ok ? Icons.Check : done ? x.Domain == "lock" && want ? Icons.Unlock : Icons.Check : HomePage.Glyph(x), 190, 92, 56, done ? Draw.Up : Draw.Accent);
        c.Label(ok ? "PIN accepted" : done ? H.Entities.FirstOrDefault(y => y.Id == x.Id)?.Words ?? "Done" : Verb(x, want), 190, 176, 26, done ? Draw.Up : Draw.Text, true, SKTextAlign.Center, 350); c.Label(x.Name, 190, 206, 19, Draw.Dim, false, SKTextAlign.Center, 350);
        if (!done)
        {
            int n = step == Step.Typing ? pin.Length : 0; float gap = Math.Min(30, 330f / Math.Max(1, n)); for (int i = 0; i < n; i++) c.DrawCircle(190 + (i - (n - 1) / 2f) * gap, 262, 9, Draw.Fill(Draw.Text));
            string s = step == Step.Checking ? "Checking the PIN…" : n > 0 ? "" : note != "" ? note : "Enter the PIN";
            c.Label(s, 190, 269, 20, bad && n == 0 ? Draw.Down : Draw.Dim, bad && n == 0, SKTextAlign.Center, 360);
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
        if (t.Phase != TouchPhase.Down || step is Step.Done or Step.Accepted) return; e.Redraw();
        if (t.X < 380) { if (t.Y > 380) Close(); return; }
        if (step != Step.Typing) return; int i = Math.Clamp((t.X - 392) / 132, 0, 2) + Math.Clamp((t.Y - 8) / 116, 0, 3) * 3; string k = down = keys[i]; since = Engine.Now;
        if (k == "del") { if (pin != "") pin = pin[..^1]; }
        else if (k != "ok") { if (pin.Length < 12) pin += k; }
        else if (pin != "") { string typed = pin; To(Step.Checking); H.Send(item!, want, typed, true); no = H.Last!.No; }
    }
}
