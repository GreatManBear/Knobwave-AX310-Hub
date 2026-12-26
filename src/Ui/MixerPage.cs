using Knobwave.Audio; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Mic and master stay on the left; the apps beside them slide under your finger. Drag up or down to set a level,
/// sideways to scroll, tap the bottom to mute, tap the Mic or Master icon to choose the device, and an app's icon to pin it to a knob.
sealed class MixerPage(Engine e) : Page(e)
{
    public override string Name => "Mixer";
    const float W = 800f / 6, Top = 150, Bottom = 372, Left = W * 2; const int MuteTop = 412, RowH = 64;
    /// How far the apps are scrolled. Pinned apps next to Master stay.
    public int First { get; private set; }
    float pos, finger, dragFrom; double lastTick; AudioState? last; readonly Dictionary<string, float> peaks = []; bool animating;
    int downX, downY, lastY, lastX; double lastMove; float speed; string? grabbed; enum Drag { None, Level, Scroll } Drag drag;
    string? picker; int pickScroll, pickFrom; // "mic" or "master" while choosing a device, "deck" for the deck's own sockets, "presets", "app:..." for an app's knob
    DeckLevel? deckGrab; int deckFrom;

    int Fixed => E.Audio.State.Fixed; float Slide => Left + Fixed * W;
    /// The app on one of the four places beside Master, as a place in the list.
    public int At(int place) => place < Fixed ? place : First + place;
    int MaxFirst => Math.Max(0, E.Audio.State.Apps.Count - 4);
    public override void Enter() { E.Audio.Fast = true; last = null; picker = null; }
    public override void Leave() { E.Audio.Fast = false; First = 0; pos = 0; } // the knobs go back to their own apps
    bool falling, metersMoved; double metersDrawn; const double MeterGap = .1; // meters alone redraw at 10 a second, touch at full speed
    public override int WaitMs => animating ? 25 : falling || metersMoved ? 80 : 60000; // otherwise woken by the audio service

    public override bool Tick()
    {
        double now = Engine.Now; float dt = (float)Math.Min(.1, now - lastTick); lastTick = now; bool changed = false;
        First = Math.Clamp(First, 0, MaxFirst);
        if (drag != Drag.Scroll && Math.Abs(pos - First) > .001f) { pos += (First - pos) * Math.Min(1, dt * 14); if (Math.Abs(pos - First) < .004f) pos = First; changed = true; }
        // The deck reports a finger 10 to 20 times a second, so glide between reports instead of jumping.
        if (drag == Drag.Scroll && picker is null && Math.Abs(pos - finger) > .002f) { pos += (finger - pos) * Math.Min(1, dt * 28); changed = true; }
        animating = pos != First && drag != Drag.Scroll || drag == Drag.Scroll && Math.Abs(pos - finger) > .002f;

        var s = E.Audio.State; if (s != last) { changed |= last is null || Look(s) != Look(last); last = s; }
        falling = false;
        foreach (var ch in Channels(s))
        {
            float old = peaks.GetValueOrDefault(ch.Key), n = ch.Peak > old ? ch.Peak : Math.Max(ch.Peak, old - dt * 1.4f);
            if (n != old) { peaks[ch.Key] = n; if (n > ch.Peak) falling |= n > .01f; if (Pixels(n) != Pixels(old)) metersMoved = true; } // skip moves too small to see
        }
        if (metersMoved && now - metersDrawn >= MeterGap) changed = true;
        if (changed) { metersMoved = false; metersDrawn = now; }
        return changed;
    }
    static int Pixels(float p) => (int)(MathF.Sqrt(Math.Clamp(p, 0, 1)) * 55);
    /// Everything the page draws except the meters.
    static string Look(AudioState s) => string.Join("|", Channels(s).Select(c => $"{c.Key}{c.Name}{c.Volume:0.000}{c.Muted}{c.Active}{c.Here}")) + string.Join("|", s.Outputs.Concat(s.Inputs).Select(d => d.Id + d.IsDefault));
    static IEnumerable<Channel> Channels(AudioState s) { if (s.Mic is { } a) yield return a; if (s.Master is { } b) yield return b; foreach (var c in s.Apps) yield return c; }

    public override void Paint(SKCanvas c)
    {
        var s = E.Audio.State;
        if (s.Mic is { } mic) Strip(c, 0, mic); if (s.Master is { } master) Strip(c, W, master);
        c.DrawRect(Left - 1, 72, 2, 390, Draw.Fill(Draw.Line));
        if (picker is not null) { PaintPicker(c); return; }
        for (int i = 0; i < Fixed && i < s.Apps.Count; i++) Strip(c, Left + i * W, s.Apps[i]);
        c.Save(); c.ClipRect(new SKRect(Slide + 1, 56, 800, 480));
        for (int i = Fixed; i < s.Apps.Count; i++) { float x = Left + (i - pos) * W; if (x > -W + Slide && x < 800) Strip(c, x, s.Apps[i]); }
        c.Restore();
        if (s.Apps.Count == 0) c.Label("Apps show up here when they play sound", 533, 260, 19, Draw.Dim, false, SKTextAlign.Center);
        if (s.Apps.Count > 4)
        {   // scroll position, where the eye already is when swiping
            int all = s.Apps.Count - Fixed; float total = 160, w = total * (4 - Fixed) / all, x0 = (Slide + 800) / 2 - total / 2;
            c.Box(new SKRect(x0, 472, x0 + total, 476), Draw.Raised, 2); float at = Math.Clamp(pos, 0, MaxFirst) / all * total; c.Box(new SKRect(x0 + at, 472, x0 + at + w, 476), Draw.Accent, 2);
        }
    }

    void Strip(SKCanvas c, float x, Channel ch)
    {
        if (ch.Key == "") return; float mid = x + W / 2; bool device = ch.Key is "mic" or "master";
        if (device) { c.Glyph(ch.Key == "mic" ? Icons.Mic : Icons.Volume, mid - 8, 88, 32, ch.Colour); c.Glyph(Icons.Down, mid + 22, 90, 12, picker == ch.Key ? Draw.Accent : Draw.Dim); }
        else c.AppIcon(ch.Icon, ch.Name, SKRect.Create(mid - 20, 68, 40, 40), ch.Colour);
        if (!device && KnobPlan.Pin(ch.Key) && Config.Current.KnobApps.Contains(ch.Key)) c.Glyph(Icons.Pin, mid + 34, 80, 13, Draw.Dim);
        c.Label(ch.Name, mid, 134, 17, ch.Active ? Draw.Text : Draw.Dim, true, SKTextAlign.Center, W - 12);

        if (!ch.Here) { c.Box(new SKRect(mid - 14, Top, mid + 14, Bottom), Draw.Panel, 14); c.Label("Not playing", mid, 402, 15, Draw.Dim, false, SKTextAlign.Center); return; }
        var col = ch.Muted ? Draw.Dim : ch.Colour; float y = Bottom - (Bottom - Top) * ch.Volume;
        c.Box(new SKRect(mid - 14, Top, mid + 14, Bottom), Draw.Raised, 14);
        if (ch.Volume > .005f) { c.Save(); using var rr = new SKRoundRect(new SKRect(mid - 14, Top, mid + 14, Bottom), 14); c.ClipRoundRect(rr, antialias: true); c.DrawRect(mid - 14, y, 28, Bottom - y, Draw.Fill(col)); c.Restore(); }
        c.Box(new SKRect(mid - 24, y - 5, mid + 24, y + 5), Draw.Text, 5);
        c.Box(new SKRect(mid + 32, Top, mid + 37, Bottom), Draw.Panel, 2);
        float p = MathF.Sqrt(Math.Clamp(peaks.GetValueOrDefault(ch.Key), 0, 1)) * (ch.Key == "mic" ? 1 : ch.Volume); if (ch.Muted) p = 0;
        if (p > .01f) c.Box(new SKRect(mid + 32, Bottom - (Bottom - Top) * p, mid + 37, Bottom), p > .97f ? Draw.Down : Draw.Up, 2);
        c.Label($"{ch.Volume * 100:0}%", mid, 402, 20, ch.Muted ? Draw.Dim : Draw.Text, true, SKTextAlign.Center);
        c.Box(new SKRect(x + 14, MuteTop, x + W - 14, 464), ch.Muted ? Draw.Down : Draw.Raised, 12);
        c.Glyph(ch.Key == "mic" ? (ch.Muted ? Icons.MicOff : Icons.Mic) : ch.Muted ? Icons.Mute : Icons.Volume, mid, MuteTop + 26, 22, ch.Muted ? Draw.Bg : Draw.Dim);
    }

    IReadOnlyList<Endpoint> Devices => picker == "mic" ? E.Audio.State.Inputs : E.Audio.State.Outputs;
    static readonly SKRect DeckPill = new(606, 62, 744, 100), PresetPill = new(490, 62, 598, 100);
    public void ShowPresets() { picker = "presets"; pickScroll = 0; E.Redraw(); }
    int Listed => picker == "presets" ? Config.Current.Presets.Count : Devices.Count;
    void PaintPresets(SKCanvas c)
    {
        var all = Config.Current.Presets; c.Label("Presets", Left + 20, 88, 19, Draw.Text, true); c.Glyph(Icons.Close, 772, 82, 18, Draw.Dim); if (all.Count == 0) c.Label("Made in the settings, under Audio", (Left + 800) / 2, 260, 19, Draw.Dim, false, SKTextAlign.Center);
        c.Save(); c.ClipRect(new SKRect(Left + 1, 104, 800, 480));
        for (int i = 0; i < all.Count; i++)
        {
            bool on = all[i].Name == E.Audio.Chosen; var r = SKRect.Create(Left + 14, 106 + i * RowH - pickScroll, 800 - Left - 28, RowH - 8); if (r.Bottom < 100 || r.Top > 480) continue;
            c.Box(r, on ? Draw.Raised : Draw.Panel); if (on) c.Glyph(Icons.Check, r.Right - 28, r.MidY, 20, Draw.Accent); c.Label(all[i].Name, r.Left + 16, r.Top + 24, 18, Draw.Text, true, max: 420); c.Label(Presets.Says(all[i], E.Audio.State), r.Left + 16, r.Top + 45, 15, Draw.Dim, max: 420);
        }
        c.Restore();
    }
    void PaintDeck(SKCanvas c)
    {
        c.Label("Sockets on the deck", Left + 20, 88, 19, Draw.Text, true); c.Glyph(Icons.Close, 772, 82, 18, Draw.Dim);
        if (E.Deck.Sound is not { } s) { c.Label("Asking the deck…", (Left + 800) / 2, 260, 19, Draw.Dim, false, SKTextAlign.Center); return; }
        foreach (var l in new[] { DeckLevel.Headphones, DeckLevel.LineOut, DeckLevel.MicGain })
        {
            float mid = Left + 89 + (int)l * 178, v = s[l] / (float)DeckSound.Max(l), y = Bottom - (Bottom - Top) * v;
            c.Glyph(l == DeckLevel.MicGain ? Icons.Mic : l == DeckLevel.Headphones ? "\uE7F6" : Icons.Volume, mid, 122, 24, Draw.Accent);
            c.Box(new SKRect(mid - 14, Top, mid + 14, Bottom), Draw.Raised, 14); if (v > .02f) c.Box(new SKRect(mid - 14, Math.Min(y, Bottom - 28), mid + 14, Bottom), Draw.Accent, 14); c.Box(new SKRect(mid - 24, y - 5, mid + 24, y + 5), Draw.Text, 5);
            c.Label($"{v * 100:0}%", mid, 402, 20, Draw.Text, true, SKTextAlign.Center); c.Label(l switch { DeckLevel.Headphones => "Headphones", DeckLevel.LineOut => "Line out", _ => "Mic gain" }, mid, 432, 18, Draw.Dim, false, SKTextAlign.Center);
        }
    }
    void TouchDeck(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down) { deckGrab = null; if (E.Deck.Sound is { } s && t.Y > 104) { deckGrab = (DeckLevel)Math.Clamp((int)((t.X - Left) / 178), 0, 2); deckFrom = s[deckGrab.Value]; } }
        else if (t.Phase == TouchPhase.Move && deckGrab is { } g) { int v = Math.Clamp(deckFrom + (int)MathF.Round((downY - t.Y) / (Bottom - Top) * DeckSound.Max(g)), 0, DeckSound.Max(g)); if (E.Deck.Sound![g] != v) { E.Deck.SetSound(g, v); E.Redraw(); } }
        else if (t.Phase == TouchPhase.Up && downY < 104) { picker = null; E.Redraw(); }
    }
    void PaintPicker(SKCanvas c)
    {
        if (picker == "deck") { PaintDeck(c); return; } if (picker == "presets") { PaintPresets(c); return; } if (picker!.StartsWith("app:")) { PaintPin(c, picker[4..]); return; }
        if (picker == "master") { c.Box(PresetPill, Draw.Raised, 19); c.Label("Presets", PresetPill.MidX, PresetPill.MidY + 6, 16, Draw.Text, true, SKTextAlign.Center); } c.Box(DeckPill, Draw.Raised, 19); c.Label("Deck sockets", DeckPill.MidX, DeckPill.MidY + 6, 16, Draw.Text, true, SKTextAlign.Center);
        c.Label(picker == "mic" ? "Microphone" : "Play sound through", Left + 20, 88, 19, Draw.Text, true); c.Glyph(Icons.Close, 772, 82, 18, Draw.Dim);
        c.Save(); c.ClipRect(new SKRect(Left + 1, 104, 800, 480));
        for (int i = 0; i < Devices.Count; i++)
        {
            var d = Devices[i]; var r = SKRect.Create(Left + 14, 106 + i * RowH - pickScroll, 800 - Left - 28, RowH - 8); if (r.Bottom < 100 || r.Top > 480) continue;
            c.Box(r, d.IsDefault ? Draw.Raised : Draw.Panel); if (d.IsDefault) c.Glyph(Icons.Check, r.Right - 28, r.MidY, 20, Draw.Accent);
            c.Label(d.Name, r.Left + 16, r.Top + 24, 18, Draw.Text, true, max: 420); c.Label(d.Device, r.Left + 16, r.Top + 45, 15, Draw.Dim, max: 420);
        }
        c.Restore();
    }

    // Which knob an app keeps: four places as they are on the deck, and "any" to let it go.
    static SKRect Place(int i) => i < 4 ? SKRect.Create(Left + 16 + i * 126, 176, 116, 132) : new(Left + 16, 336, 784, 396);
    void PaintPin(SKCanvas c, string key)
    {
        var s = E.Audio.State; var a = s.Apps.FirstOrDefault(x => x.Key == key); var slots = Config.Current.KnobApps; int now = slots.IndexOf(key);
        c.AppIcon(a?.Icon, a?.Name ?? key, SKRect.Create(Left + 20, 66, 36, 36), a?.Colour ?? Draw.Accent); c.Label(a?.Name ?? key, Left + 68, 92, 20, Draw.Text, true, max: 380); c.Glyph(Icons.Close, 772, 82, 18, Draw.Dim);
        c.Label("Keep on knob", Left + 20, 150, 18, Draw.Dim);
        for (int i = 0; i < 4; i++)
        {
            var r = Place(i); bool on = now == i; c.Box(r, on ? Draw.Accent : Draw.Raised, 16); c.Label($"{i + 3}", r.MidX, r.Top + 62, 40, on ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center);
            string there = on ? "Here now" : slots[i] == KnobPlan.Game ? "Games" : KnobPlan.Pin(slots[i]) ? s.Apps.FirstOrDefault(x => x.Key == slots[i])?.Name ?? slots[i] : "Any app"; c.Label(there, r.MidX, r.Top + 104, 15, on ? Draw.OnAccent : Draw.Dim, false, SKTextAlign.Center, 104);
        }
        var any = Place(4); c.Box(any, now < 0 ? Draw.Panel : Draw.Raised, 16); c.Label(now < 0 ? "Not pinned: takes any free knob" : "Unpin", any.MidX, any.MidY + 6, 18, now < 0 ? Draw.Dim : Draw.Text, now >= 0, SKTextAlign.Center);
    }

    public override bool Reselect()
    {
        if (picker is not null) picker = null; else First = First >= MaxFirst ? 0 : Math.Min(MaxFirst, First + 4 - Fixed);
        E.Redraw(); return true;
    }

    public override void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down)
        {
            downX = lastX = t.X; downY = lastY = t.Y; drag = Drag.None; speed = 0; lastMove = Engine.Now; dragFrom = finger = pos; pickFrom = pickScroll;
            if (picker == "deck" && t.X > Left) { TouchDeck(t); return; }
            var s = E.Audio.State; int i = (int)Math.Floor((t.X - Left) / W + (t.X < Slide ? 0 : pos));
            grabbed = t.X < W ? s.Mic?.Key : t.X < Left ? s.Master?.Key : picker is null && i >= 0 && i < s.Apps.Count ? s.Apps[i].Key : null;
            return;
        }
        if (picker == "deck" && downX > Left) { TouchDeck(t); return; }
        int dx = t.X - downX, dy = t.Y - downY; bool overList = picker is not null && downX > Left;
        if (t.Phase == TouchPhase.Move)
        {
            if (drag == Drag.None)
            {
                if (overList) { if (Math.Abs(dy) > 12) drag = Drag.Scroll; }
                else if (Math.Abs(dx) > 14 && Math.Abs(dx) > Math.Abs(dy) && downX > Left) drag = Drag.Scroll;
                else if (Math.Abs(dy) > 10 && Math.Abs(dy) >= Math.Abs(dx) && downY < MuteTop && grabbed is not null) { drag = Drag.Level; lastY = t.Y; }
            }
            if (overList && drag == Drag.Scroll) { if (!picker!.StartsWith("app:")) pickScroll = Math.Clamp(pickFrom - dy, 0, Math.Max(0, Listed * RowH - 370)); E.Redraw(); }
            else if (drag == Drag.Scroll)
            {
                double now = Engine.Now; float dt = (float)Math.Max(.005, now - lastMove); speed = speed * .4f + -(t.X - lastX) / W / dt * .6f; lastX = t.X; lastMove = now;
                finger = dragFrom - dx / W; if (finger < 0) finger *= .35f; else if (finger > MaxFirst) finger = MaxFirst + (finger - MaxFirst) * .35f; // soft ends
                E.Redraw();
            }
            else if (drag == Drag.Level) { E.Audio.Change(grabbed!, (lastY - t.Y) / (Bottom - Top)); lastY = t.Y; }
            return;
        }
        if (drag == Drag.Scroll && !overList) First = Math.Clamp((int)MathF.Round(finger + Math.Clamp(speed * .18f, -3, 3)), 0, MaxFirst);
        else if (drag == Drag.None && Math.Abs(dx) < 20 && Math.Abs(dy) < 20)
        {
            if (overList)
            {
                int i = (downY - 106 + pickScroll) / RowH;
                if (picker!.StartsWith("app:")) { int p = Enumerable.Range(0, 5).FirstOrDefault(n => Place(n).Contains(downX, downY), -1); if (p >= 0) E.PinApp(picker[4..], p == 4 ? -1 : p); if (p >= 0 || downY < 104) picker = null; }
                else if (picker == "presets") { if (downY >= 104 && i < Config.Current.Presets.Count) E.Audio.Use(Config.Current.Presets[i]); if (downY < 104) picker = null; }
                else if (picker == "master" && PresetPill.Contains(downX, downY)) ShowPresets(); else if (DeckPill.Contains(downX, downY)) { picker = "deck"; E.Deck.ReadSound(); } else if (downY < 104) picker = null; else if (i < Devices.Count) { E.Audio.SetDefault(Devices[i].Id, picker == "mic"); picker = null; }
            }
            else if (downX < Left && downY < 142) { string k = downX < W ? "mic" : "master"; picker = picker == k ? null : k; pickScroll = 0; }
            else if (downY < 142 && !string.IsNullOrEmpty(grabbed)) picker = "app:" + grabbed;
            else if (downY >= MuteTop - 4 && grabbed is not null) E.Audio.ToggleMute(grabbed);
        }
        drag = Drag.None; lastTick = Engine.Now; E.Redraw();
    }
}
