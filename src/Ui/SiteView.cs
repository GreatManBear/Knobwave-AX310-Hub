using Knobwave.Deck; using Knobwave.Video;
using SkiaSharp;
namespace Knobwave.Ui;

public sealed record Site(string Name, string Url);

/// A website shown full screen inside a page (cameras, banks). It is paused while nobody is looking at it.
sealed class SiteView(Engine e, WebPlayer web, bool pauses = true)
{
    readonly Keyboard keys = new(); WindowCapture? capture; int seen, downX, downY; bool overlay, typing, onKeys, consumed = true; double overlayAt, retryAt; Site? site;
    static string loaded = ""; // the browser is shared by the pages that use this
    WebPlayer Web => web;
    /// How far the page moves up so the keyboard does not cover the field being typed in.
    int lift; int Lift() => typing && Web.State is { TypingY: > 0 } s ? (int)Math.Clamp(s.TypingY + 24 - Keyboard.Top, 0, 480 - Keyboard.Top) : 0;
    public bool Open => site is not null;
    public int WaitMs => !Open ? 60000 : capture is null ? 300 : overlay ? 250 : 60000;

    /// Loads the site without showing it full screen, for a page that shows part of it.
    public void Load(Site s) { if (loaded != s.Url) { loaded = s.Url; Web.Open(s.Url); } }
    public void Show(Site s) { site = s; if (s.Url != "" && loaded != s.Url) { loaded = s.Url; Web.Open(s.Url); } overlay = typing = false; consumed = true; retryAt = 0; if (pauses) Web.Wake(); e.Redraw(); }
    public void Close() { Leave(); site = null; e.Redraw(); }
    public void Enter() { retryAt = 0; if (Open && pauses) Web.Wake(); }
    public void Leave() { capture?.Dispose(); capture = null; seen = 0; if (Open && pauses) Web.Sleep(); }

    public bool Tick()
    {
        if (!Open) return false; bool changed = false;
        bool t = Web.State is { Typing: true, Filled: false }; if (t != typing) { typing = t; keys.Reset(); changed = true; }
        if (Lift() is var up && up != lift) { lift = up; changed = true; }
        if (overlay && Engine.Now - overlayAt > 5) { overlay = false; changed = true; }
        if (capture is { Closed: true }) { capture.Dispose(); capture = null; seen = 0; changed = true; }
        if (capture is null && Engine.Now >= retryAt) { retryAt = Engine.Now + .4; changed = true; if (Web.Ready) try { capture = new WindowCapture(Web.CaptureHandle, e.Wake); } catch (Exception x) { Log.Write("site capture: " + x.Message); } }
        if (capture is not null && capture.FrameId != seen) { seen = capture.FrameId; changed = true; }
        return changed;
    }
    public void Paint(SKCanvas c)
    {
        if (capture is null || seen == 0) c.Label(Web.Error is { } x ? "Could not open it: " + x : $"Opening {site!.Name}…", 400, 246, 22, Draw.Dim, false, SKTextAlign.Center, 760); else { c.Save(); c.Translate(0, -lift); capture.Draw(c, false); c.Restore(); }
        if (typing) keys.Paint(c, "Enter"); else if (overlay) { c.DrawRect(0, 388, 800, 92, Draw.Fill(new SKColor(0x12, 0x14, 0x17, 0xEC))); VideoPage.Row(c, Buttons); }
        VideoPage.PaintCorner(c);
    }
    (string, string, Action)[] Buttons => [(Icons.Back, "Back", Web.GoBack), (Icons.Refresh, "Reload", () => { if (site!.Url == "") Web.Eval("location.reload()"); else Web.Open(site.Url); }), (Icons.Full, "Fill", () => Web.Call($"fill({(Web.State is { Filled: true } ? "false" : "true")})")), (Icons.Pc, "Use on PC", () => { Web.ToggleOnDesktop(); Close(); }), (Icons.Close, "Close", Close)];

    public void Touch(TouchEvent t)
    {
        bool down = t.Phase == TouchPhase.Down;
        if (down) { downX = t.X; downY = t.Y; consumed = false; onKeys = typing && t.Y >= Keyboard.Top; if (onKeys) { keys.Down(t.X, t.Y); e.Redraw(); return; } }
        if (onKeys)
        {
            if (t.Phase == TouchPhase.Up && keys.Up() is { } k) { if (k == Keyboard.Back) Web.Press("Backspace", 8); else if (k == Keyboard.Enter) Web.Press("Enter", 13); else if (k == Keyboard.Hide) typing = false; else Web.Type(k); }
            e.Redraw(); return;
        }
        if (down && t.X >= VideoPage.CornerX && t.Y < VideoPage.CornerH) { consumed = true; if (t.X >= 735) Close(); else { overlay = !overlay; overlayAt = Engine.Now; } e.Redraw(); return; }
        if (consumed) return;
        if (overlay && downY >= 388) { if (down) { consumed = true; overlayAt = Engine.Now; var b = Buttons; b[Math.Clamp(downX * b.Length / 800, 0, b.Length - 1)].Item3(); e.Redraw(); } return; }
        Web.Touch(t.Phase, t.X, Math.Min(479, t.Y + lift));
    }
}

