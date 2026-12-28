using System.Diagnostics; using System.Globalization; using Switch = Knobwave.Ui.Switch;
using Knobwave.Audio; using Knobwave.Data; using Knobwave.Deck; using Knobwave.Ui; using Keys = Knobwave.Ui.Keys;
namespace Knobwave;

/// Settings with mouse and keyboard. Changes count at once, on the deck too.
sealed class SettingsForm : Form
{
    sealed record Choice(string Name, string Do) { public override string ToString() => Name; }
    static Config Now => Config.Current; readonly Engine engine; readonly Action connect; readonly (string Name, string Glyph, Action Build)[] pages; readonly List<Flat> tabs = []; DeckView deck = null!;
    Sheet p = null!; int at; string macro = "", tab = ""; bool building;
    int Wide => this.S(852);

    public SettingsForm(Engine engine, Action connect)
    {
        this.engine = engine; this.connect = connect; Look.Load(); Text = "Knobwave - AX310 Hub"; Icon = Program.MakeIcon(); AutoScaleMode = AutoScaleMode.None; StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
        pages = [("Buttons", "\uE815", Buttons), ("Macros", "\uE945", MacroPage), ("Apps", Icons.Apps, AppsPage), ("Audio", Icons.Volume, AudioPage), ("Lights", Icons.Bulb, LightPage), ("Display", Icons.Tv, DisplayPage), ("Hub", Icons.Globe, HubPage), ("General", "\uE713", General)];
        Look.Dress(this); Build(); Size = new(Width + this.S(900) - ClientSize.Width, Height + Math.Min(this.S(784), Screen.FromControl(this).WorkingArea.Height * 9 / 10) - ClientSize.Height); MinimumSize = new(Width, this.S(500)); MaximumSize = new(Width, 9999); MaximizeBox = false;
        void FromElsewhere() { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { if (ActiveForm != this && !building) Open(at); }); } // changed on the deck
        Config.Changed += FromElsewhere; FormClosed += (_, _) => Config.Changed -= FromElsewhere;
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m); if (m.Msg == 0x1A && m.LParam != 0 && System.Runtime.InteropServices.Marshal.PtrToStringUni(m.LParam) == "ImmersiveColorSet") BeginInvoke(() => { Look.Load(); Look.Dress(this); Build(); });
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e) { MinimumSize = Size.Empty; MaximumSize = Size.Empty; base.OnDpiChanged(e); BeginInvoke(() => { Build(); MinimumSize = new(Width, this.S(500)); MaximumSize = new(Width, 9999); }); }
    /// The deck gets what the pages can spare: all of them stay in reach in a low window too.
    int Top => deck.Bottom + this.S(56);
    void Arrange()
    {
        if (p is null || deck.IsDisposed) return; deck.SetBounds(this.S(16), this.S(12), ClientSize.Width - this.S(32), Math.Clamp(ClientSize.Height - this.S(12 + 56 + 360), this.S(110), this.S(DeckView.High)));
        foreach (var t in tabs) t.Top = deck.Bottom + this.S(12); p.SetBounds(0, Top, ClientSize.Width, ClientSize.Height - Top);
    }
    protected override void OnResize(EventArgs e) { base.OnResize(e); if (WindowState != FormWindowState.Minimized) Arrange(); }
    /// A button or knob of the picture leads to its settings.
    void Picked(int part)
    {
        Open("Buttons"); string name = part < 4 ? new[] { "Top left", "Top right", "Bottom left", "Bottom right" }[part] + ", Press" : $"Knob {part - 3}";
        Control? Find(Control c) => c.Controls.Cast<Control>().Select(x => x is Drop && x.AccessibleName == name ? x : Find(x)).FirstOrDefault(x => x is not null); if (Find(p) is { } box) { p.ScrollControlIntoView(box); box.Focus(); } deck.Chosen = part;
    }
    protected override void OnKeyDown(KeyEventArgs e) { if (e is { Control: true, KeyCode: System.Windows.Forms.Keys.Tab }) { Open((at + (e.Shift ? pages.Length - 1 : 1)) % pages.Length); e.Handled = true; } base.OnKeyDown(e); }

    /// Everything anew, in the colours and size that count now.
    public void Build()
    {
        SuspendLayout(); foreach (Control c in Controls.Cast<Control>().ToList()) c.Dispose(); tabs.Clear(); BackColor = Look.Back; ForeColor = Look.Text; Font = Look.Body(this);
        for (int i = 0; i < pages.Length; i++)
        {
            int n = i; var b = new Flat { Tab = true, Text = pages[i].Name, Glyph = pages[i].Glyph, Parent = this, Bounds = new(this.S(24) + i * this.S(852) / pages.Length, 0, this.S(852) / pages.Length - this.S(4), this.S(40)), Font = Font, AccessibleRole = AccessibleRole.PageTab }; b.Click += (_, _) => Open(n); tabs.Add(b);
        }
        deck = new DeckView(engine) { Parent = this, Height = this.S(DeckView.High) }; deck.Picked += Picked;
        p = null!; Open(at); Arrange(); deck.Look(); ResumeLayout();
    }
    public int Pages => pages.Length; public string PageName => pages[at].Name; public Control Sheet => p; public DeckView Deck => deck;
    public void Open(string name) => Open(Array.FindIndex(pages, x => x.Name == name));
    public void Open(int i)
    {
        building = true; int marked = p is not null && i == at ? deck.Chosen : -1, down = p is null || i != at ? 0 : -p.AutoScrollPosition.Y; var old = p; at = i; foreach (var (b, n) in tabs.Select((b, n) => (b, n))) { b.Chosen = n == i; b.Invalidate(); }
        p = new Sheet(this, Wide) { Visible = false }; p.SetBounds(0, Top, ClientSize.Width, ClientSize.Height - Top); p.AccessibleName = pages[i].Name;
        p.SuspendLayout(); pages[i].Build(); p.Join(); p.Controls.Add(new Label { Bounds = new(0, p.Y, 1, this.S(8)) }); p.ResumeLayout(); p.Visible = true; if (down > 0) p.AutoScrollPosition = new(0, down); old?.Dispose(); deck.Chosen = marked; building = false;
    }
    void Again() { if (IsHandleCreated) BeginInvoke(() => { if (!IsDisposed) Open(at); }); else Open(at); }
    void Keep(bool lights = false) { Config.Save(); if (lights) engine.Post(engine.Lights); engine.Redraw(); }

    // ---- pieces
    void Toggle(string glyph, string name, string note, bool on, Action<bool> set, bool lights = false) { var s = new Switch { Checked = on }; s.CheckedChanged += (_, _) => { set(s.Checked); Keep(lights); }; p.Row(glyph, name, note, s, 46); }
    void Slide(string glyph, string name, string note, int from, int to, int step, int now, Func<int, string> says, Action<int> set, Action? done = null, bool lights = false)
    {
        var s = new Slider { Minimum = from, Maximum = to, SmallChange = step, LargeChange = step * 2, Value = Math.Clamp(now, from, to), Says = says }; s.ValueChanged += (_, _) => { set(s.Value); if (lights) engine.Post(engine.Lights); engine.Redraw(); }; s.Done += () => { done?.Invoke(); Keep(lights); }; p.Row(glyph, name, note, s, 330);
    }
    Drop Pick(string glyph, string name, string note, List<Choice> l, string now, Action<string> set, int width = 220, bool lights = false) => p.Row(glyph, name, note, Box(l, now, set, lights), width);
    Drop Box(List<Choice> l, string now, Action<string> set, bool lights = false)
    {
        if (l.All(x => !x.Do.Equals(now, StringComparison.OrdinalIgnoreCase))) l.Add(new(now, now)); var box = new Drop(); box.Items.AddRange([.. l]); box.SelectedIndex = l.FindIndex(x => x.Do.Equals(now, StringComparison.OrdinalIgnoreCase));
        box.SelectionChangeCommitted += (_, _) => { set(((Choice)box.SelectedItem!).Do); Keep(lights); }; box.DropDownWidth = Math.Clamp(l.Max(x => TextRenderer.MeasureText(x.Name, Look.Body(this)).Width) + this.S(36), this.S(120), this.S(380)); return box;
    }
    static string N(double v) => v.ToString(CultureInfo.InvariantCulture); static double D(string s) => double.TryParse(s, CultureInfo.InvariantCulture, out var v) ? v : 0;
    static Flat B(string text, string glyph, Action click) { var b = new Flat { Text = text, Glyph = glyph }; b.Click += (_, _) => click(); return b; }
    static Flat More(string text, string glyph, params (string Name, Action Do)[] items)
    {
        var b = new Flat { Text = text, Glyph = glyph }; var m = new ContextMenuStrip(); foreach (var (n, a) in items) m.Items.Add(n, null, (_, _) => a()); b.Click += (_, _) => m.Show(b, new Point(0, b.Height)); b.Disposed += (_, _) => m.Dispose(); return b;
    }
    /// A list to add to, sort and shorten.
    Rows Listed<T>(List<T> now, Func<T, Rows.Row> show, Action<List<T>> set, string empty, int height, params Flat[] first)
    {
        var box = new Rows { Empty = empty, AccessibleName = pages[at].Name }; box.Items.AddRange([.. now.Select(show)]); if (now.Count > 0) box.SelectedIndex = 0; p.Block(box, height);
        void Turn(Func<List<T>, int, int> change) { int i = box.SelectedIndex; if (i < 0) return; var l = now.ToList(); int to = change(l, i); if (to < -1) return; set(l); now = l; box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange([.. l.Select(show)]); if (l.Count > 0) box.SelectedIndex = Math.Clamp(to, 0, l.Count - 1); box.EndUpdate(); box.Invalidate(); Keep(); }
        int Shift(List<T> l, int i, int by) { int to = i + by; if (to < 0 || to >= l.Count) return -9; (l[i], l[to]) = (l[to], l[i]); return to; }
        p.Buttons([.. first, B("Up", "\uE70E", () => Turn((l, i) => Shift(l, i, -1))), B("Down", "\uE70D", () => Turn((l, i) => Shift(l, i, 1))), B("Remove", "\uE74D", () => Turn((l, i) => { l.RemoveAt(i); return i; }))]); return box;
    }

    internal static string Called(string what) => Actions.All.FirstOrDefault(a => a.Do.Equals(what, StringComparison.OrdinalIgnoreCase))?.Name ?? (Now.Tiles ?? []).FirstOrDefault(t => t.Do == what)?.Name ?? Actions.Kind(what) switch { "macro" => what[6..], "preset" => "Sound: " + what[7..], "wait" => "Wait", _ => what.Replace(Shell.Folder, "App: ") };
    /// What a button can do: the usual, everything there is, macros, the tiles, and something else.
    Drop Does(int part, string name, string who, string usual, string now, Action<string> set)
    {
        List<Choice> l = [new(usual, ""), .. Now.Macros.Select(m => new Choice("Macro: " + m.Name, "macro:" + m.Name)), .. Now.Presets.Select(x => new Choice("Sound: " + x.Name, "preset:" + x.Name)), .. Actions.All.Select(a => new Choice(a.Name, a.Do)), .. (Now.Tiles ?? []).Where(t => Actions.All.All(a => a.Do != t.Do)).Select(t => new Choice(t.Name, t.Do))];
        if (now != "" && l.All(x => !x.Do.Equals(now, StringComparison.OrdinalIgnoreCase))) l.Add(new(Called(now), now)); l.Add(new("Something else…", "?"));
        var box = Box(l, now, v => { if (v != "?") { set(v); return; } if (New(false) is { } t) set(t.Do); Again(); }); box.AccessibleName = $"{who}, {name}"; Marks(box, part); return box;
    }

    // ---- pages
    void Buttons()
    {
        var g = Now; p.Split(496); p.Head("Buttons");
        void One(int i, string where, string usual, string press, Action<string> setPress, string hold, Action<string> setHold) => p.Pair(where, Does(i, "Press", where, "Usual: " + usual, press, setPress), Does(i, "Hold", where, "Nothing", hold, setHold), i == 0 ? ["Press", "Hold"] : []);
        One(0, "Top left", "Mixer", g.PressMixerButton, v => Now.PressMixerButton = v, g.HoldMixerButton, v => Now.HoldMixerButton = v); One(1, "Top right", "Video", g.PressVideoButton, v => Now.PressVideoButton = v, g.HoldVideoButton, v => Now.HoldVideoButton = v);
        One(2, "Bottom left", "Hub, next tab", g.PressHubButton, v => Now.PressHubButton = v, g.HoldHubButton, v => Now.HoldHubButton = v); One(3, "Bottom right", "Play / pause", g.PressPlayButton, v => Now.PressPlayButton = v, g.HoldPlayButton, v => Now.HoldPlayButton = v);
        p.Note("Click a button or knob in the picture to find it here."); p.Next(); p.Head("Knobs"); p.Says(Icons.Mic, "Knob 1", "Microphone"); p.Says(Icons.Volume, "Knob 2", "Master volume");
        for (int i = 0; i < 4; i++)
        {
            int k = i; List<Choice> l = [new("Any app", ""), new("The game that runs", "game")]; foreach (var a in engine.Audio.State.Apps) if (a.Key != "" && l.All(x => x.Do != a.Key)) l.Add(new(a.Name, a.Key)); foreach (var a in g.KnobApps) if (l.All(x => x.Do != a)) l.Add(new(a.Length > 1 ? char.ToUpper(a[0]) + a[1..] : a, a));
            Marks(Pick(Icons.Volume, $"Knob {i + 3}", "", l, i < g.KnobApps.Count ? g.KnobApps[i] : "", v => { var n = Now.KnobApps.ToList(); while (n.Count < 4) n.Add(""); for (int j = 0; j < 4; j++) if (v != "" && n[j] == v) n[j] = ""; n[k] = v; Now.KnobApps = n; engine.Audio.Rescan(); Again(); }, 190), 6 + i);
        }
    }
    /// The picture shows which one is being set.
    void Marks(Drop box, int part) { box.GotFocus += (_, _) => deck.Chosen = part; box.LostFocus += (_, _) => { if (deck.Chosen == part) deck.Chosen = -1; }; }

    static readonly int[] beats = [100, 250, 500, 1000, 2000, 5000, 10000, 30000, 60000, 300000];
    static string Time(int ms) => ms < 1000 ? $"{ms / 1000.0:0.##} s" : ms < 60000 ? $"{ms / 1000.0:0.#} s" : $"{ms / 60000.0:0.#} min";
    static Rows.Row Step(string s) => s.StartsWith("wait:") ? new("\uE916", "Wait", Time(int.TryParse(s[5..], out int ms) ? ms : 0)) : Actions.Kind(s) switch { "keys" => new(Icons.Keyboard, "Press keys", s[5..]), "text" => new("\uE8D2", "Type text", s[5..]), "sound" => new(Icons.Volume, "Play a sound", Path.GetFileName(s[6..])), "web" => new(Icons.Globe, "Open website", s), "" when Actions.All.All(a => a.Do != s) => new(Icons.Apps, "Open", Called(s)), _ => new(Actions.Glyph(s), Called(s), "") };
    void MacroPage()
    {
        var all = Now.Macros; if (all.All(m => m.Name != macro)) macro = all.FirstOrDefault()?.Name ?? "";
        void Set(Macro old, Macro to) { Now.Macros = [.. Now.Macros.Select(m => m.Name == old.Name ? to : m)]; if (old.Name != to.Name) { Rewire("macro:" + old.Name, "macro:" + to.Name); macro = to.Name; } }
        void Make() { string n = Free("Macro"); Now.Macros = [.. Now.Macros, new(n, [])]; macro = n; Keep(); Again(); }
        if (all.Count == 0) { p.Row("\uE945", "No macros yet", "", B("New macro", Icons.Add, Make), 140); p.Note("Several actions in a row, started by a button or a tile on the deck."); return; } p.Split(418); p.Head("Macro");
        Pick("\uE945", "Macro", "", [.. all.Select(m => new Choice(m.Name, m.Name))], macro, v => { macro = v; Again(); }); var now = Macros.Find(macro)!;
        p.Buttons(B("New", Icons.Add, Make), B("Rename", "\uE70F", () => { if (Ask("Rename", "Name", macro, null, "") is { A.Length: > 0 } r && (r.A.Equals(macro, StringComparison.OrdinalIgnoreCase) || Macros.Find(r.A) is null)) { Set(Macros.Find(macro)!, Macros.Find(macro)! with { Name = r.A }); Keep(); Again(); } }),
            B("Delete", "\uE74D", () => { string gone = macro; Now.Macros = [.. Now.Macros.Where(m => m.Name != gone)]; Rewire("macro:" + gone, ""); macro = ""; Keep(); Again(); }));
        void AddStep(string? s) { if (s is null) return; var m = Macros.Find(macro)!; Set(m, m with { Steps = [.. m.Steps, s] }); Keep(); Again(); }
        void Steps() => Listed(now.Steps, Step, l => { var m = Macros.Find(macro)!; Set(m, m with { Steps = l }); }, "Add the first step below", 276,
            More("Add", Icons.Add, ("Press keys…", () => AddStep(Record() is { } k ? "keys:" + k : null)), ("Type text…", () => AddStep(Ask("Type text", "Text (no passwords)", "", null, "") is { A.Length: > 0 } r ? "text:" + r.A : null)),
                ("Wait…", () => AddStep(Ask("Wait", "Seconds", "1", null, "") is { } r && double.TryParse(r.A, out var s) && s > 0 ? "wait:" + (int)Math.Min(s * 1000, Macros.Longest) : null)), ("Something else…", () => AddStep(New(false, false)?.Do))));
        p.Head("When it runs"); Pick("\uE8EE", "Repeat", "", [new("Once", "0"), .. beats.Select(b => new Choice($"Every {Time(b)}, until pressed again", b.ToString()))], now.Every.ToString(), v => { var m = Macros.Find(macro)!; Set(m, m with { Every = int.Parse(v) }); }, 270);
        List<(string Name, Func<string> Get, Action<string> Put)> places = [("Top left, press", () => Now.PressMixerButton, v => Now.PressMixerButton = v), ("Top left, hold", () => Now.HoldMixerButton, v => Now.HoldMixerButton = v), ("Top right, press", () => Now.PressVideoButton, v => Now.PressVideoButton = v), ("Top right, hold", () => Now.HoldVideoButton, v => Now.HoldVideoButton = v),
            ("Bottom left, press", () => Now.PressHubButton, v => Now.PressHubButton = v), ("Bottom left, hold", () => Now.HoldHubButton, v => Now.HoldHubButton = v), ("Bottom right, press", () => Now.PressPlayButton, v => Now.PressPlayButton = v), ("Bottom right, hold", () => Now.HoldPlayButton, v => Now.HoldPlayButton = v)];
        string me = "macro:" + macro; var on = places.FirstOrDefault(x => x.Get() == me); Pick("\uE815", "Button", "", [new("None", ""), .. places.Select(x => new Choice(x.Name, x.Name))], on.Name ?? "", v => { foreach (var x in places) if (x.Get() == me) x.Put(""); if (v != "") places.First(x => x.Name == v).Put(me); }, 270);
        Toggle(Icons.Apps, "Tile on the Apps tab", "", (Now.Tiles ?? []).Any(t => t.Do == me), v => Now.Tiles = v ? [.. Now.Tiles ?? [], new(macro, me)] : [.. (Now.Tiles ?? []).Where(t => t.Do != me)]);
        p.Note("Repeating macros do not run while a game is in front. Many games forbid automation and may ban for it, so check a game's rules before using any macro in it."); p.Next(); p.Head("Steps"); Steps();
    }
    static string Free(string stem) { for (int i = 1; ; i++) if (Macros.Find($"{stem} {i}") is null) return $"{stem} {i}"; }
    /// Buttons and tiles follow a macro that is renamed or deleted.
    static void Rewire(string from, string to)
    {
        var g = Now; string F(string s) => s == from ? to : s; (g.PressMixerButton, g.PressVideoButton, g.PressHubButton, g.PressPlayButton) = (F(g.PressMixerButton), F(g.PressVideoButton), F(g.PressHubButton), F(g.PressPlayButton)); (g.HoldMixerButton, g.HoldVideoButton, g.HoldHubButton, g.HoldPlayButton) = (F(g.HoldMixerButton), F(g.HoldVideoButton), F(g.HoldHubButton), F(g.HoldPlayButton));
        if (g.Tiles is { } l) g.Tiles = [.. l.Where(t => to != "" || t.Do != from).Select(t => t.Do == from ? new Tile(to[(to.IndexOf(':') + 1)..], to) : t)];
        if (from.StartsWith("preset:")) g.Macros = [.. g.Macros.Select(m => m with { Steps = [.. m.Steps.Select(F).Where(x => x != "")] })];
    }

    void AppsPage()
    {
        p.Head("Tiles on the deck's Apps tab"); Rows box = null!;
        void Add(Tile? t) { if (t is null) return; Now.Tiles = [.. Now.Tiles ?? [], t]; Keep(); Again(); }
        box = Listed(Now.Tiles ?? [], t => new(Actions.Glyph(t.Do) is { Length: > 0 } g ? g : Icons.Apps, t.Name, Called(t.Do) is var c && c == t.Name ? "" : c), l => Now.Tiles = l, "No tiles", 250, B("Add", Icons.Add, () => Add(New(true))),
            B("Rename", "\uE70F", () => { int i = box.SelectedIndex; if (i >= 0 && Ask("Rename", "Name", Now.Tiles![i].Name, null, "") is { A.Length: > 0 } r) { var l = Now.Tiles.ToList(); l[i] = l[i] with { Name = r.A }; Now.Tiles = l; Keep(); Again(); } }));
    }

    void AudioPage()
    {
        // ---- the mixer: the same volumes as on the deck, live
        var g = Now; var audio = engine.Audio; var s = audio.State; var live = new Dictionary<string, (Slider Volume, Flat Mute, Drop? Out)>(); bool showing = false; var page = p; audio.Watching = true; p.Head("Mixer");
        IEnumerable<Channel> All(AudioState x) => new[] { x.Master, x.Mic }.OfType<Channel>().Concat(x.Apps.Where(a => a.Here && a.Key != "")); static string Which(Endpoint e) => e.Device == "" ? e.Name : $"{e.Name} ({e.Device})";
        foreach (var c in All(s))
        {
            string key = c.Key; bool own = key is "master" or "mic"; var vol = new Slider { Maximum = 100, SmallChange = 1, LargeChange = 5, Value = (int)MathF.Round(c.Volume * 100), Says = v => v + "%", AccessibleName = c.Name + ", volume" }; int last = vol.Value; vol.ValueChanged += (_, _) => { if (showing) { last = vol.Value; return; } audio.Set(key, vol.Value / 100f, vol.Value > last); last = vol.Value; };
            var mute = new Flat { Text = c.Muted ? "Muted" : "Mute", AccessibleName = c.Name + ", mute" }; mute.Click += (_, _) => audio.ToggleMute(key); Drop? to = null;
            if (key != KnobPlan.System)
            {
                to = new Drop { AccessibleName = c.Name + ", device", DropDownWidth = this.S(340) }; var l = key == "mic" ? s.Inputs : s.Outputs; if (!own) to.Items.Add(new Choice("Default output", "")); foreach (var e in l) to.Items.Add(new Choice(Which(e), e.Id));
                Point(to, own ? l.FirstOrDefault(e => e.IsDefault)?.Id ?? "" : c.Route); to.SelectionChangeCommitted += (_, _) => { string id = ((Choice)to.SelectedItem!).Do; if (own) audio.SetDefault(id, key == "mic"); else audio.Route(key, id == "" ? null : id); };
            }
            p.Line(key == "mic" ? Icons.Mic : own ? Icons.Volume : Icons.Apps, c.Name, to is null ? [(vol, 300), (mute, 72), (new Label { BackColor = Look.Card }, 210)] : [(vol, 300), (mute, 72), (to, 210)]); live[key] = (vol, mute, to);
        }
        if (live.Count == 0) p.Says(Icons.Volume, "No sound device", ""); static void Point(Drop d, string id) { int i = d.Items.Cast<Choice>().ToList().FindIndex(x => x.Do == id); if (d.SelectedIndex != i) d.SelectedIndex = i; }
        string made = string.Join("|", live.Keys), devices = string.Join("|", s.Outputs.Concat(s.Inputs).Select(e => e.Id)), chosen = audio.Chosen;
        void Refresh()
        {
            if (page.IsDisposed || page != p) return; var n = audio.State; bool busy = live.Values.Any(x => x.Volume.Capture || x.Out is { DroppedDown: true });
            if (!busy && (string.Join("|", All(n).Select(c => c.Key)) != made || string.Join("|", n.Outputs.Concat(n.Inputs).Select(e => e.Id)) != devices || audio.Chosen != chosen)) { Open(at); return; }
            showing = true; foreach (var c in All(n)) if (live.TryGetValue(c.Key, out var x))
            {
                int v = (int)MathF.Round(c.Volume * 100); if (!x.Volume.Capture && x.Volume.Value != v) x.Volume.Value = v; if (x.Mute.Text != (c.Muted ? "Muted" : "Mute")) x.Mute.Text = c.Muted ? "Muted" : "Mute";
                if (x.Out is { DroppedDown: false } o) Point(o, c.Key is "mic" or "master" ? (c.Key == "mic" ? n.Inputs : n.Outputs).FirstOrDefault(e => e.IsDefault)?.Id ?? "" : c.Route);
            }
            showing = false;
        }
        void Heard() { if (IsHandleCreated && !IsDisposed) try { BeginInvoke(Refresh); } catch (InvalidOperationException) { } }

        // ---- presets
        p.Split(418); p.Head("Presets"); var list = new Rows { Empty = "No presets", AccessibleName = "Presets" }; list.Items.AddRange([.. g.Presets.Select(x => new Rows.Row(x.Name == audio.Chosen ? Icons.Check : "\uE9E9", x.Name, Presets.Says(x, s)))]); int pick = g.Presets.FindIndex(x => x.Name == (preset == "" ? audio.Chosen : preset)); if (g.Presets.Count > 0) list.SelectedIndex = Math.Max(0, pick);
        list.SelectedIndexChanged += (_, _) => { if (list.SelectedIndex >= 0) preset = Now.Presets[list.SelectedIndex].Name; }; Preset? Picked() => list.SelectedIndex is var i and >= 0 && i < Now.Presets.Count ? Now.Presets[i] : null; void Use() { if (Picked() is { } x) { preset = x.Name; audio.Use(x); } } list.DoubleClick += (_, _) => Use();
        void Put(List<Preset> l, string name) { Now.Presets = l; preset = name; Keep(); Again(); }
        void Change(Action<List<Preset>, int> how) { if (list.SelectedIndex is var i and >= 0) { var l = Now.Presets.ToList(); how(l, i); Put(l, preset); } }
        void Shift(int by) => Change((l, i) => { int to = i + by; if (to >= 0 && to < l.Count) (l[i], l[to]) = (l[to], l[i]); preset = l[Math.Clamp(to, 0, l.Count - 1)].Name; });
        string Unused(string n) { string x = n; for (int i = 2; Presets.Find(x) is not null; i++) x = $"{n} {i}"; return x; }
        p.Block(list, 170); p.Buttons(B("Use", Icons.Check, Use), B("Save as new", Icons.Add, () => { if (Ask("New preset", "Name for the volumes as they are now", Unused("Preset"), null, "") is { A.Length: > 0 } r) { string n = Unused(r.A); Put([.. Now.Presets, Presets.Take(n, audio.State)], n); } }),
            More("Change", "\uE70F", ("Save the volumes as they are now", () => Change((l, i) => l[i] = Presets.Take(l[i].Name, audio.State))),
                ("Rename…", () => { if (Picked() is { } x && Ask("Rename", "Name", x.Name, null, "") is { A.Length: > 0 } r && r.A != x.Name) { string n = r.A.Equals(x.Name, StringComparison.OrdinalIgnoreCase) ? r.A : Unused(r.A); if (Now.GamePreset == x.Name) Now.GamePreset = n; if (audio.Chosen == x.Name) audio.Chosen = n; Rewire("preset:" + x.Name, "preset:" + n); Put([.. Now.Presets.Select(y => y.Name == x.Name ? y with { Name = n } : y)], n); } }),
                ("Move up", () => Shift(-1)), ("Move down", () => Shift(1)), ("Delete", () => { if (Picked() is { } x) { if (Now.GamePreset == x.Name) Now.GamePreset = ""; Rewire("preset:" + x.Name, ""); Put([.. Now.Presets.Where(y => y.Name != x.Name)], ""); } })));
        Pick("\uE7FC", "While a game runs", "Goes back afterwards.", [new("Change nothing", ""), .. g.Presets.Select(x => new Choice(x.Name, x.Name))], g.GamePreset, v => Now.GamePreset = v, 170);
        p.Note("On the deck: in the mixer, tap Master, then Presets. Also for a button, a tile or a macro.");

        // ---- the deck's own mixer
        p.Next(); p.Head("Deck sockets"); var deckAt = new List<(DeckLevel Level, Slider Bar)>();
        void Socket(string glyph, string name, DeckLevel l)
        {
            var bar = new Slider { Maximum = DeckSound.Max(l), SmallChange = 1, LargeChange = 2, Says = v => $"{v * 100 / DeckSound.Max(l)}%", Enabled = engine.Deck.Sound is not null, Value = engine.Deck.Sound?[l] ?? 0 }; bar.ValueChanged += (_, _) => { if (!showing) engine.Deck.SetSound(l, bar.Value); }; p.Row(glyph, name, "", bar, 220); deckAt.Add((l, bar));
        }
        Socket("\uE7F6", "Headphones", DeckLevel.Headphones); Socket(Icons.Volume, "Line out", DeckLevel.LineOut); Socket(Icons.Mic, "Mic gain", DeckLevel.MicGain);
        p.Head("Also in the headphones"); Socket(Icons.Mic, "Your mic", DeckLevel.HearMic); Socket(Icons.Link, "Line in", DeckLevel.HearLine); Socket("\uE7FC", "Console", DeckLevel.HearConsole); p.Note("The deck mixes these by itself, without the PC and without delay.");
        void Sockets(DeckEvent e) { if (e is DeckSoundRead && IsHandleCreated && !IsDisposed) try { BeginInvoke(() => { if (page.IsDisposed || engine.Deck.Sound is not { } d) return; showing = true; foreach (var (l, bar) in deckAt) { bar.Enabled = true; if (!bar.Capture) bar.Value = Math.Clamp(d[l], 0, bar.Maximum); } showing = false; }); } catch (InvalidOperationException) { } }
        audio.Changed += Heard; engine.Deck.Event += Sockets; page.Disposed += (_, _) => { audio.Changed -= Heard; engine.Deck.Event -= Sockets; if (IsDisposed || Disposing || PageName != "Audio") audio.Watching = false; }; engine.Deck.ReadSound();
    }
    string preset = "";

    static readonly string[] colours = ["", "#FF0000", "#FF5000", "#FFB000", "#00FF30", "#00FFC0", "#0080FF", "#2000FF", "#A000FF", "#FFFFFF"], colourNames = ["Theme colour", "Red", "Orange", "Yellow", "Green", "Turquoise", "Blue", "Deep blue", "Purple", "White"];
    void Colours(string name, (string Do, string Name, Color Colour)[] all, string now, Action<string> set)
    {
        var box = new FlowLayoutPanel { BackColor = Look.Card, WrapContents = false }; foreach (var (v, n, c) in all) { var s = new Swatch { Colour = c, Size = new(this.S(30), this.S(30)), Margin = new(this.S(1), 0, this.S(1), 0), AccessibleName = n, Checked = v.Equals(now, StringComparison.OrdinalIgnoreCase) }; s.CheckedChanged += (_, _) => { s.Invalidate(); if (s.Checked) { set(v); Keep(true); } }; box.Controls.Add(s); }
        p.Row("", name, "", box, all.Length * 32);
    }
    void LightPage()
    {
        var g = Now; Color Of(SkiaSharp.SKColor c) => Color.FromArgb(c.Red, c.Green, c.Blue); var theme = Of(Themes.Current.Colour); (string, string, Color)[] all = [.. colours.Select((c, i) => (c, colourNames[i], c == "" ? theme : ColorTranslator.FromHtml(c)))];
        void Zone(string glyph, string name, string[] effects, string now, Action<string> set, string colour, Action<string> setColour)
        {
            now = LightShow.Known(now, effects); Pick(glyph, name, "", [.. effects.Select(e => new Choice(e == "Page" ? "Show the page" : e, e))], now, v => { bool had = LightShow.HasColour(now); set(v); if (LightShow.HasColour(v) != had) Again(); now = v; }, 200, true); if (LightShow.HasColour(now)) Colours("Colour", all, colour, setColour);
        }
        p.Split(418); p.Head("Effects"); Zone("\uE895", "Knob rings", LightShow.RingEffects, g.RingLights, v => Now.RingLights = v, g.RingColour, v => Now.RingColour = v); Zone("\uE815", "Buttons", LightShow.ButtonEffects, g.ButtonLights, v => Now.ButtonLights = v, g.ButtonColour, v => Now.ButtonColour = v); Zone("\uE781", "Light strip", LightShow.StripEffects, g.LightStrip, v => Now.LightStrip = v, g.StripColour, v => Now.StripColour = v);
        p.Head("When Knobwave is not running"); Pick(Icons.Bulb, "Lights", "", [.. Standby.Lamps.Select(x => new Choice(x.Name, x.Value))], g.LightsWhenOff, v => Now.LightsWhenOff = v, 230);
        Pick(Icons.Tv, "Screen", "", [.. Standby.Screens.Select(x => new Choice(x.Name, x.Value))], g.WhenOff, v =>
        {
            if (v == "own") { using var f = new OpenFileDialog { Title = "Choose a picture", Filter = "Pictures|*.jpg;*.jpeg;*.png" }; if (f.ShowDialog(this) != DialogResult.OK || !Standby.Own(f.FileName)) { Again(); return; } } Now.WhenOff = v;
        }, 230);
        Flat test = null!; test = B("Try it", "", async () => { test.Enabled = false; await Standby.Try(engine.Deck); if (!test.IsDisposed) test.Enabled = true; }); p.Row(Icons.Play, "Show it for 8 seconds", "", test, 90);
        p.Note("For when Knobwave is closed or you sign out. Once the PC itself is off or asleep, the deck shows its maker's logo and goes dark after a few seconds. That is built into it.");
        p.Next(); p.Head("All lights"); Slide(Icons.Speed, "Speed", "", 1, 10, 1, g.LightSpeed, v => v.ToString(), v => Now.LightSpeed = v, null, true); Slide("\uE706", "Brightness", "", 10, 100, 5, g.LightBrightness, v => v + "%", v => Now.LightBrightness = v, null, true);
        Colours("Theme", [.. Themes.All.Select(t => (t.Name, t.Name, Of(t.Colour)))], Themes.Current.Name, v => { Now.Theme = v; Again(); });
        Toggle(Icons.Mic, "Red strip while the microphone is muted", "", g.RedWhenMuted, v => Now.RedWhenMuted = v, true); Toggle(Icons.PowerGlyph, "Light up when the deck powers on", "Before Knobwave runs. Stored on the deck.", g.StartLights, v => { Now.StartLights = v; var s = Themes.Start; Task.Run(() => engine.Deck.StartLights(s.Red, s.Green, s.Blue)); });
    }

    void DisplayPage()
    {
        var g = Now; static List<Choice> Minutes(string never, params double[] m) => [new(never, "0"), .. m.Select(x => new Choice(x < 1 ? $"{x * 60:0} seconds" : x == 1 ? "1 minute" : $"{x:0} minutes", N(x)))];
        p.Split(418); p.Head("Brightness"); Slide("\uE706", "Brightness", "", 25, 100, 5, g.ScreenBrightness, v => v + "%", v => { Now.ScreenBrightness = v; engine.Post(engine.Brightness); });
        Pick("\uE916", "Dim when not used for", "", Minutes("Never", .5, 1, 2, 5, 10, 30), N(g.DimAfterMinutes), v => Now.DimAfterMinutes = D(v), 140); Slide(Icons.Moon, "Dimmed to", "", 10, 100, 5, g.DimToPercent, v => v + "%", v => Now.DimToPercent = v, () => engine.Post(engine.Brightness));
        Toggle(Icons.Pc, "Dim while I use the PC too", "Only touching the deck counts then.", g.DimWhileInUse, v => Now.DimWhileInUse = v); Toggle(Icons.PowerGlyph, "Off with the PC's screens", "", g.RestWhenAway, v => Now.RestWhenAway = v);
        void Clean() { p.Head("Cleaning"); p.Row(Icons.Clean, "Clean the screen", "No touch, buttons or knobs for 20 seconds.", B("Start", "", () => engine.Post(engine.Clean)), 90); }
        Clean(); p.Next(); p.Head("Screen saver"); Pick("\uE823", "Start after", "Never over a video on the deck.", Minutes("Never", 1, 2, 5, 10, 30), N(g.IdleClockMinutes), v => Now.IdleClockMinutes = (int)D(v), 140);
        Toggle("\uEB9F", "Photos and animations", "Instead of the time, weather and markets.", g.SaverPhotos, v => Now.SaverPhotos = v); Pick("\uE916", "Show each for", "", [.. new[] { 10, 30, 60, 300, Knobwave.Ui.Photos.Night }.Select(x => new Choice(x == Knobwave.Ui.Photos.Night ? "One a night" : x < 60 ? $"{x} seconds" : x == 60 ? "1 minute" : $"{x / 60} minutes", x.ToString()))], g.PhotoSeconds.ToString(), v => Now.PhotoSeconds = int.Parse(v), 140);
        p.Buttons(B("Open the photo folder", "\uE8B7", () => { try { Directory.CreateDirectory(Photos.Folder); Go(Photos.Folder); } catch (Exception x) when (x is IOException or UnauthorizedAccessException) { Log.Write("photos: " + x.Message); } }));
        p.Head("Tabs"); var names = engine.TabNames; var order = Tabs.Sorted(names); if (order.All(n => n != tab)) tab = order[0]; var box = new Rows { AccessibleName = "Tabs" }; p.Block(box, 34 * 5);
        void Fill() { order = Tabs.Sorted(names); box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange([.. order.Select(n => new Rows.Row(Tabs.Glyph(n), n, Tabs.Hidden(n) ? "Hidden" : ""))]); box.SelectedIndex = order.IndexOf(tab); box.EndUpdate(); }
        void Do(Action what) { what(); Keep(); engine.Post(engine.Arrange); Fill(); } Fill(); box.SelectedIndexChanged += (_, _) => { if (box.SelectedIndex >= 0) tab = order[box.SelectedIndex]; };
        p.Buttons(B("Up", "\uE70E", () => Do(() => Tabs.Move(tab, -1, names))), B("Down", "\uE70D", () => Do(() => Tabs.Move(tab, 1, names))), B("Show or hide", Icons.View, () => Do(() => Tabs.Hide(tab, !Tabs.Hidden(tab), names)))); p.Note("On the deck: hold a tab.");
    }

    void HubPage()
    {
        var g = Now; p.Split(418); p.Head("Inbox"); Toggle(Icons.Bell, "Show Windows notifications", "Mail, messages and alerts. They stay on this PC.", g.Notices, v => { if (v) Now.NoticesSeen = DateTimeOffset.Now; Now.Notices = v; Again(); });
        if (g.Notices)
        {
            Pick(Icons.MailBox, "When one arrives", "", [new("Show it for a moment", "text"), new("Only say which program", "app"), new("Only count it on the tab", "count")], g.NoticeCards, v => Now.NoticeCards = v);
            foreach (var app in g.NoticesHidden.Concat(engine.Notices.Items.Select(n => n.App)).Distinct(StringComparer.OrdinalIgnoreCase).Order().Take(12).ToList()) Toggle(Icons.Apps, app, "", !g.NoticesHidden.Contains(app, StringComparer.OrdinalIgnoreCase), v => Now.NoticesHidden = v ? [.. Now.NoticesHidden.Where(h => !h.Equals(app, StringComparison.OrdinalIgnoreCase))] : [.. Now.NoticesHidden, app]);
        }
        p.Head("Alerts"); Pick("\uE9D9", "Tell me when a stock moves", "In a day, and again at each multiple.", [new("Never", "0"), .. new[] { 1, 2, 3, 5, 10 }.Select(x => new Choice(x + "%", x.ToString()))], N(g.PriceAlertPercent), v => Now.PriceAlertPercent = D(v), 100); Toggle("\uEA8F", "Show the camera when somebody rings", "For a doorbell in Home Assistant.", g.DoorbellPopup, v => Now.DoorbellPopup = v);
        p.Head("Weather"); var city = new TextBox { Text = g.City, BackColor = Look.Field, ForeColor = Look.Text, BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "Where this PC is" }; city.Leave += (_, _) => { if (city.Text.Trim() != Now.City) { Now.City = city.Text.Trim(); Keep(); } }; p.Row("\uE707", "City", "", city, 220);
        Pick("\uE9CA", "Units", "", [new("As in Windows", "auto"), new("Metric", "metric"), new("Imperial", "imperial")], g.Units, v => Now.Units = v);
        p.Head("Stocks"); Listed(g.Watchlist, x => new("\uE9D9", x.Name, x.Symbol), l => Now.Watchlist = l, "No stocks", 180, B("Add", Icons.Add, () => { if (Ask("Stock", "Symbol on Yahoo Finance, such as AMD or SHOP.TO", "", "Name", "") is { A.Length: > 0 } r) { Now.Watchlist = [.. Now.Watchlist, new(r.A.ToUpperInvariant(), r.B == "" ? r.A.ToUpperInvariant() : r.B)]; Keep(); Again(); } }));
        p.Next(); p.Head("Deals: feeds (RSS or Atom)"); Listed(g.DealFeeds, x => new("\uEC05", Host(x), x), l => Now.DealFeeds = l, "No feeds", 110, B("Add", Icons.Add, () => { if (Ask("Feed", "Address", "https://", null, "") is { } r && Web(r.A) is { } u) { Now.DealFeeds = [.. Now.DealFeeds, u]; Keep(); Again(); } }));
        p.Head("Deals: websites on the deck, four at most"); Listed(g.DealSites, x => new(Icons.Globe, x.Name, x.Url), l => Now.DealSites = l, "No websites", 146, B("Add", Icons.Add, () => { if (Now.DealSites.Count < 4 && Ask("Website", "Name", "", "Address", "https://") is { } r && Web(r.B) is { } u) { Now.DealSites = [.. Now.DealSites, new(r.A == "" ? Host(u) : r.A, u)]; Keep(); Again(); } }));
    }
    static string Host(string s) => Uri.TryCreate(s, UriKind.Absolute, out var u) ? u.Host.Replace("www.", "") : s; static string? Web(string s) => Uri.TryCreate(s.Contains("://") ? s : "https://" + s, UriKind.Absolute, out var u) && u.Scheme is "https" or "http" && u.Host.Contains('.') ? u.AbsoluteUri : null;

    void General()
    {
        var g = Now; p.Split(418); p.Head("Start"); p.Row("\uE7E8", "Start with Windows", "", Own(Setup.Autostart, v => Setup.Autostart = v), 46); p.Row("\uE823", "Clock on the sign-in screen", "Windows asks for permission.", Own(Setup.HasSignInClock, v => Setup.SignInClock(v)), 46);
        Pick(Icons.Home, "Opens with", "", [.. Tabs.Sorted(engine.TabNames).Select(t => new Choice(t, t.ToLowerInvariant()))], g.StartPage, v => Now.StartPage = v);
        p.Head("Files"); p.Row("\uE713", "All settings", "The rest is in config.json.", B("Open", "", () => Go(Config.FilePath)), 100); p.Row("\uE8A5", "Log", "", B("Open", "", () => Go(Log.FilePath)), 100);
        p.Next(); p.Head("Accounts"); p.Row(Icons.Link, "Home Assistant, Discord and more", "", B("Connect", "", connect), 100);
        p.Head("About"); bool newer = Updates.Newer is not null; p.Row("\uE946", $"Knobwave {Updates.Mine}", Updates.Says == "" ? "Not checked yet" : Updates.Says, newer ? B("Get it", "", () => Go(Updates.Page)) : B("Check", "", async () => { await Updates.Look(); if (!IsDisposed && PageName == "General") Again(); }), 100);
        Toggle(Icons.Refresh, "Look for updates once a day", "Asks GitHub. Nothing is installed by itself.", g.LookForUpdates, v => Now.LookForUpdates = v); p.Row(Icons.Globe, "GitHub", "Code, downloads and problems.", B("Open", "", () => Go(Updates.Home)), 100);
        p.Note("Not made or supported by AVerMedia.");
    }
    static Switch Own(bool on, Action<bool> set) { var s = new Switch { Checked = on }; s.CheckedChanged += (_, _) => set(s.Checked); return s; }
    static void Go(string what) { if (Launcher.Kept is { } k) { lock (k) k.Add(what); return; } try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose(); } catch (Exception x) { Log.Write("open: " + x.Message); } }

    // ---- questions
    /// Something new for a tile, a button or a macro.
    Tile? New(bool named, bool macros = true)
    {
        List<Choice> kinds = [new("Program or file", "file"), new("Installed app", "app"), new("Website", "web"), new("Shortcut keys", "keys"), new("Text to type", "text"), new("Sound", "sound"), new("Timer", "timer"), .. named ? new[] { new Choice("Clock of another city", "time") } : [], .. macros && Now.Macros.Count > 0 ? new[] { new Choice("Macro", "macro") } : [], .. Now.Presets.Count > 0 ? new[] { new Choice("Sound preset", "preset") } : [], new("Other action", "own")];
        switch (Choose("What should it do?", kinds, false)?.Do)
        {
            case "file": { using var d = new OpenFileDialog { Title = "Choose a program or file", DereferenceLinks = false }; return d.ShowDialog(this) == DialogResult.OK ? new(Path.GetFileNameWithoutExtension(d.FileName), d.FileName) : null; }
            case "app": { List<Choice> l; UseWaitCursor = true; try { var t = Shell.Apps; l = [.. Task.Run(async () => await t).Result.Select(a => new Choice(a.Name, a.Do))]; } catch (Exception e) { Log.Write("apps: " + e.Message); return null; } finally { UseWaitCursor = false; } return Choose("Installed app", l) is { } a ? new(a.Name, a.Do) : null; }
            case "web": return Ask("Website", "Address", "https://", named ? "Name" : null, "") is { } w && Web(w.A) is { } u ? new(w.B == "" ? Host(u) : w.B, u) : null;
            case "keys": return Record() is { } k ? new(named && Ask("Shortcut keys", "Name", k, null, "") is { A.Length: > 0 } r ? r.A : k, "keys:" + k) : null;
            case "text": return Ask("Text to type", "Text (no passwords)", "", named ? "Name" : null, "") is { A.Length: > 0 } x ? new(x.B == "" ? x.A : x.B, "text:" + x.A) : null;
            case "sound": { using var d = new OpenFileDialog { Title = "Choose a sound", Filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.flac|All files|*.*" }; return d.ShowDialog(this) == DialogResult.OK ? new(Path.GetFileNameWithoutExtension(d.FileName), "sound:" + d.FileName) : null; }
            case "timer": return Ask("Timer", "Minutes", "10", null, "") is { } m && double.TryParse(m.A, out var min) && min > 0 ? new($"{m.A} minute timer", "timer:" + N(min)) : null;
            case "time": return Choose("Time zone", [.. TimeZoneInfo.GetSystemTimeZones().Select(z => new Choice(z.DisplayName, z.Id))]) is { } zone && Ask("Clock", "Name", zone.Name[(zone.Name.IndexOf(')') + 1)..].Split(',')[0].Trim(), null, "") is { } c ? new(c.A, "time:" + zone.Do) : null;
            case "macro": return Choose("Macro", [.. Now.Macros.Select(m2 => new Choice(m2.Name, "macro:" + m2.Name))], false) is { } mm ? new(mm.Name, mm.Do) : null;
            case "preset": return Choose("Sound preset", [.. Now.Presets.Select(x => new Choice(x.Name, "preset:" + x.Name))], false) is { } sp ? new(sp.Name, sp.Do) : null;
            case "own": return Choose("Action", [.. Actions.All.Select(a => new Choice(a.Name, a.Do))]) is { } o ? new(o.Name, o.Do) : null;
            default: return null;
        }
    }
    Form Dialog(string title, int w, int h, out Flat ok)
    {
        var f = new Form { Text = title, AutoScaleMode = AutoScaleMode.None, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, ClientSize = new(this.S(w), this.S(h)), BackColor = Look.Back, ForeColor = Look.Text, Font = Look.Body(this) }; Look.Dress(f);
        ok = new Flat { Text = "OK", DialogResult = DialogResult.OK, Parent = f, Bounds = new(this.S(w - 208), this.S(h - 42), this.S(92), this.S(30)) }; var no = new Flat { Text = "Cancel", DialogResult = DialogResult.Cancel, Parent = f, Bounds = new(this.S(w - 108), this.S(h - 42), this.S(92), this.S(30)) }; f.AcceptButton = ok; f.CancelButton = no; return f;
    }
    TextBox Input(Form f, string name, string value, int y) { _ = new Label { Text = name, Parent = f, AutoSize = true, Location = new(this.S(16), this.S(y)) }; return new() { Text = value, Parent = f, AccessibleName = name, BackColor = Look.Field, ForeColor = Look.Text, BorderStyle = BorderStyle.FixedSingle, Bounds = new(this.S(16), this.S(y + 22), f.ClientSize.Width - this.S(32), this.S(28)) }; }
    Choice? Choose(string title, List<Choice> l, bool search = true)
    {
        using var f = Dialog(title, 420, search ? 500 : Math.Min(500, 70 + l.Count * 34), out _); int top = search ? 52 : 12; var find = search ? Input(f, "Search", "", -10) : null; if (find is not null) { find.PlaceholderText = "Search"; find.Top = this.S(12); foreach (var x in f.Controls.OfType<Label>()) x.Visible = false; }
        var box = new Rows { Parent = f, BackColor = Look.Back, ItemHeight = this.S(32), AccessibleName = title, Bounds = new(this.S(10), this.S(top), f.ClientSize.Width - this.S(20), f.ClientSize.Height - this.S(top + 52)) }; List<Choice> seen = [];
        void Show() { seen = [.. l.Where(x => x.Name.Contains(find?.Text.Trim() ?? "", StringComparison.CurrentCultureIgnoreCase))]; box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange([.. seen.Select(x => new Rows.Row(Actions.Glyph(x.Do) is { Length: > 0 } g ? g : "\uE76C", x.Name, ""))]); if (seen.Count > 0) box.SelectedIndex = 0; box.EndUpdate(); }
        if (find is not null) { find.TextChanged += (_, _) => Show(); find.BringToFront(); f.ActiveControl = find; } box.DoubleClick += (_, _) => { if (box.SelectedIndex >= 0) f.DialogResult = DialogResult.OK; }; Show(); return f.ShowDialog(this) == DialogResult.OK && box.SelectedIndex >= 0 ? seen[box.SelectedIndex] : null;
    }
    (string A, string B)? Ask(string title, string a, string av, string? b, string bv)
    {
        using var f = Dialog(title, 440, b is null ? 126 : 186, out _); var x = Input(f, a, av, 10); var y = b is null ? null : Input(f, b, bv, 70); f.ActiveControl = x; x.SelectAll(); return f.ShowDialog(this) == DialogResult.OK ? (x.Text.Trim(), y?.Text.Trim() ?? "") : null;
    }
    /// Press the keys instead of spelling them.
    string? Record()
    {
        using var f = Dialog("Press the keys", 440, 150, out var ok); var box = Input(f, "Press them now, or type a name such as F13 or Win+Shift+S", "", 10); var hint = new Label { Parent = f, AutoSize = true, ForeColor = Look.Sub, Font = Look.Small(this), Location = new(this.S(16), this.S(68)) }; f.ActiveControl = box; f.KeyPreview = true;
        f.KeyDown += (_, e) =>
        {   // single letters are ambiguous, so they are typed; anything held with Ctrl or Alt, and the function keys, are taken as pressed
            if (Spell(e.KeyCode) is not { } k || !(e.Control || e.Alt || e.KeyCode is >= System.Windows.Forms.Keys.F1 and <= System.Windows.Forms.Keys.F24)) return; box.Text = (e.Control ? "Ctrl+" : "") + (e.Alt ? "Alt+" : "") + (e.Shift ? "Shift+" : "") + k; box.SelectionStart = box.TextLength; e.SuppressKeyPress = e.Handled = true;
        };
        box.TextChanged += (_, _) => { bool good = Keys.Parse(box.Text) is not null; ok.Enabled = good; hint.Text = good || box.Text == "" ? "" : "Not a key combination yet"; }; ok.Enabled = false; return f.ShowDialog(this) == DialogResult.OK && Keys.Parse(box.Text) is not null ? box.Text.Trim() : null;
    }
    public static string? Spell(System.Windows.Forms.Keys k) => k switch
    {
        >= System.Windows.Forms.Keys.A and <= System.Windows.Forms.Keys.Z or >= System.Windows.Forms.Keys.F1 and <= System.Windows.Forms.Keys.F24 => k.ToString(), >= System.Windows.Forms.Keys.D0 and <= System.Windows.Forms.Keys.D9 => ((int)k - 48).ToString(),
        System.Windows.Forms.Keys.Space => "Space", System.Windows.Forms.Keys.Tab => "Tab", System.Windows.Forms.Keys.Delete => "Delete", System.Windows.Forms.Keys.Insert => "Insert", System.Windows.Forms.Keys.Home => "Home", System.Windows.Forms.Keys.End => "End", System.Windows.Forms.Keys.PageUp => "PageUp", System.Windows.Forms.Keys.PageDown => "PageDown",
        System.Windows.Forms.Keys.Left => "Left", System.Windows.Forms.Keys.Right => "Right", System.Windows.Forms.Keys.Up => "Up", System.Windows.Forms.Keys.Down => "Down", _ => null
    };
}
