using Knobwave.Data; using Knobwave.Ui; using Keys = Knobwave.Ui.Keys;
namespace Knobwave;

/// The four buttons and the Apps tab, set up with mouse and keyboard. Changes count at once.
sealed class SetupForm : Form
{
    sealed record Choice(string Name, string Do) { public override string ToString() => Name; }
    readonly ListView tiles = new() { View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill, AccessibleName = "Tiles on the Apps tab" };
    static List<Tile> Tiles { get => Config.Current.Tiles ?? []; set { Config.Current.Tiles = value; Config.Save(); } }

    public SetupForm()
    {
        Text = "Buttons and apps"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi; ClientSize = new Size(860, 560); MinimumSize = new Size(760, 480); StartPosition = FormStartPosition.CenterScreen;
        var all = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(16) }; foreach (var s in new[] { SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize }) all.RowStyles.Add(new(s)); all.RowStyles.Add(new(SizeType.Percent, 100)); Controls.Add(all);
        Label Head(string s) => new() { Text = s, AutoSize = true, Font = new Font("Segoe UI Semibold", 12), Margin = new Padding(3, 4, 3, 6) };

        all.Controls.Add(Head("Buttons")); var grid = new TableLayoutPanel { AutoSize = true, Dock = DockStyle.Top, ColumnCount = 3, Margin = new Padding(0, 0, 0, 12) }; grid.ColumnStyles.Add(new(SizeType.Absolute, 130)); grid.ColumnStyles.Add(new(SizeType.Percent, 50)); grid.ColumnStyles.Add(new(SizeType.Percent, 50)); all.Controls.Add(grid);
        grid.Controls.Add(new Label()); grid.Controls.Add(new Label { Text = "Press", AutoSize = true }); grid.Controls.Add(new Label { Text = "Hold", AutoSize = true }); var c = Config.Current;
        void Row(string name, string usual, Func<string> press, Action<string> setPress, Func<string> hold, Action<string> setHold)
        {
            grid.Controls.Add(new Label { Text = name, AutoSize = true, Margin = new Padding(3, 8, 3, 3) });
            grid.Controls.Add(Pick(name + " press", new Choice($"Usual ({usual})", ""), press(), setPress)); grid.Controls.Add(Pick(name + " hold", new Choice("Nothing", ""), hold(), setHold));
        }
        Row("Top left", "Mixer", () => Config.Current.PressMixerButton, v => Config.Current.PressMixerButton = v, () => Config.Current.HoldMixerButton, v => Config.Current.HoldMixerButton = v);
        Row("Top right", "Video", () => Config.Current.PressVideoButton, v => Config.Current.PressVideoButton = v, () => Config.Current.HoldVideoButton, v => Config.Current.HoldVideoButton = v);
        Row("Bottom left", "Hub and next tab", () => Config.Current.PressHubButton, v => Config.Current.PressHubButton = v, () => Config.Current.HoldHubButton, v => Config.Current.HoldHubButton = v);
        Row("Bottom right", "Play / pause", () => Config.Current.PressPlayButton, v => Config.Current.PressPlayButton = v, () => Config.Current.HoldPlayButton, v => Config.Current.HoldPlayButton = v);

        all.Controls.Add(Head("Apps tab")); var lower = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Margin = new Padding(0) }; lower.ColumnStyles.Add(new(SizeType.Percent, 100)); lower.ColumnStyles.Add(new(SizeType.AutoSize)); all.Controls.Add(lower);
        tiles.Columns.Add("Name", 230); tiles.Columns.Add("What it does", 330); lower.Controls.Add(tiles); var side = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false }; lower.Controls.Add(side);
        Button B(string s, Action a) { var b = new Button { Text = s, Width = 170, Height = 32, Margin = new Padding(3, 0, 3, 5) }; b.Click += (_, _) => a(); side.Controls.Add(b); return b; }
        var add = new ContextMenuStrip(); Button? addButton = null; addButton = B("Add…", () => add.Show(addButton!, new Point(0, addButton!.Height)));
        void Item(string s, Action a) => add.Items.Add(s, null, (_, _) => a());
        Item("Program or file…", () => { using var d = new OpenFileDialog { Title = "Choose a program or file", DereferenceLinks = false }; if (d.ShowDialog(this) == DialogResult.OK) Add(new(Path.GetFileNameWithoutExtension(d.FileName), d.FileName)); });
        Item("Installed app…", async () => { try { var apps = await Shell.Apps; if (Choose("Installed app", [.. apps.Select(a => new Choice(a.Name, a.Do))]) is { } a) Add(new(a.Name, a.Do)); } catch (Exception e) { MessageBox.Show(this, "The list of apps could not be read: " + e.Message, Text); } });
        Item("Website…", () => { if (Ask("Website", "Name", "", "Address", "https://") is { } r && r.B.Length > 0) Add(new(r.A == "" ? r.B : r.A, r.B.Contains("://") ? r.B : "https://" + r.B)); });
        Item("Shortcut keys…", () => { if (Ask("Shortcut keys", "Name", "", "Keys, such as Ctrl+Shift+M", "") is not { } r || r.B == "") return; if (Keys.Parse(r.B) is null) MessageBox.Show(this, "That is not a key combination. Examples: Ctrl+C, Win+Shift+S, F13.", Text); else Add(new(r.A == "" ? r.B : r.A, "keys:" + r.B)); });
        Item("Text to type…", () => { if (Ask("Text to type", "Name", "", "Text (do not store passwords here)", "") is { } r && r.B != "") Add(new(r.A == "" ? r.B : r.A, "text:" + r.B)); });
        Item("Sound…", () => { using var d = new OpenFileDialog { Title = "Choose a sound", Filter = "Sounds|*.mp3;*.wav;*.m4a;*.wma;*.flac|All files|*.*" }; if (d.ShowDialog(this) == DialogResult.OK) Add(new(Path.GetFileNameWithoutExtension(d.FileName), "sound:" + d.FileName)); });
        Item("Timer…", () => { if (Ask("Timer", "Name", "", "Minutes", "10") is { } r && double.TryParse(r.B, out var m) && m > 0) { string n = m.ToString(System.Globalization.CultureInfo.InvariantCulture); Add(new(r.A == "" ? $"{r.B} minute timer" : r.A, "timer:" + n)); } });
        Item("Clock of another city…", () => { if (Choose("Time zone", [.. TimeZoneInfo.GetSystemTimeZones().Select(z => new Choice(z.DisplayName, z.Id))]) is { } z && Ask("Clock", "Name", z.Name[(z.Name.IndexOf(')') + 1)..].Split(',')[0].Trim(), null, "") is { } r) Add(new(r.A, "time:" + z.Do)); });
        Item("Other action…", () => { if (Choose("Action", [.. Actions.All.Select(a => new Choice(a.Name, a.Do))]) is { } a) Add(new(a.Name, a.Do)); });
        B("Rename…", () => { if (Selected is int i and >= 0 && Ask("Rename", "Name", Tiles[i].Name, null, "") is { A.Length: > 0 } r) { var l = Tiles.ToList(); l[i] = l[i] with { Name = r.A }; Keep(l, i); } });
        B("Move up", () => Shift(-1)); B("Move down", () => Shift(1)); B("Remove", () => { if (Selected is int i and >= 0) { var l = Tiles.ToList(); l.RemoveAt(i); Keep(l, Math.Min(i, l.Count - 1)); } });
        void FromDeck() { if (IsHandleCreated && !IsDisposed) BeginInvoke(() => Fill(Selected)); } Config.Changed += FromDeck; FormClosed += (_, _) => Config.Changed -= FromDeck; Fill(0);
    }
    int Selected => tiles.SelectedIndices.Count > 0 ? tiles.SelectedIndices[0] : -1;
    void Fill(int select) { tiles.BeginUpdate(); tiles.Items.Clear(); foreach (var t in Tiles) tiles.Items.Add(new ListViewItem([t.Name, Actions.All.FirstOrDefault(a => a.Do == t.Do)?.Name ?? t.Do.Replace(Shell.Folder, "App: ")])); if (select >= 0 && select < tiles.Items.Count) { tiles.Items[select].Selected = true; tiles.EnsureVisible(select); } tiles.EndUpdate(); }
    void Keep(List<Tile> l, int select) { Tiles = l; Fill(select); }
    void Add(Tile t) { var l = Tiles.ToList(); l.Add(t); Keep(l, l.Count - 1); }
    void Shift(int by) { int i = Selected, to = i + by; var l = Tiles.ToList(); if (i < 0 || to < 0 || to >= l.Count) return; (l[i], l[to]) = (l[to], l[i]); Keep(l, to); }

    /// A list of actions, the usual first, with everything on the Apps tab and "something else" at the end.
    ComboBox Pick(string name, Choice first, string now, Action<string> set)
    {
        var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, MaxDropDownItems = 16, AccessibleName = name }; var other = new Choice("Something else…", "?");
        List<Choice> l = [first, .. Actions.All.Select(a => new Choice(a.Name, a.Do)), .. Tiles.Where(t => Actions.All.All(a => a.Do != t.Do)).Select(t => new Choice(t.Name, t.Do))]; if (l.All(x => !x.Do.Equals(now, StringComparison.OrdinalIgnoreCase))) l.Add(new(now, now)); l.Add(other);
        box.Items.AddRange([.. l]); int at = l.FindIndex(x => x.Do.Equals(now, StringComparison.OrdinalIgnoreCase)); box.SelectedIndex = at;
        box.SelectionChangeCommitted += (_, _) =>
        {
            var c = (Choice)box.SelectedItem!; if (c == other) { if (Ask("Something else", "Program, website or keys:Ctrl+M", "", null, "") is { A.Length: > 0 } r) { c = new(r.A, r.A); box.Items.Insert(box.Items.Count - 1, c); box.SelectedItem = c; } else { box.SelectedIndex = at; return; } }
            at = box.SelectedIndex; set(c.Do); Config.Save();
        };
        return box;
    }
    Form Dialog(string title, Control body, int w, int h, out Button ok)
    {
        var f = new Form { Text = title, Font = Font, AutoScaleMode = AutoScaleMode.Dpi, ClientSize = new Size(w, h), StartPosition = FormStartPosition.CenterParent, MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false };
        var foot = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, Height = 46, Padding = new Padding(8, 4, 8, 8) }; var no = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 100, Height = 30 }; ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Width = 100, Height = 30 };
        foot.Controls.AddRange([no, ok]); body.Dock = DockStyle.Fill; f.Controls.Add(body); f.Controls.Add(foot); f.AcceptButton = ok; f.CancelButton = no; return f;
    }
    Choice? Choose(string title, List<Choice> l)
    {
        var p = new TableLayoutPanel { Padding = new Padding(12), RowCount = 2 }; p.RowStyles.Add(new(SizeType.AutoSize)); p.RowStyles.Add(new(SizeType.Percent, 100)); var find = new TextBox { Dock = DockStyle.Top, PlaceholderText = "Search", AccessibleName = "Search" }; var box = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, AccessibleName = title }; p.Controls.Add(find); p.Controls.Add(box);
        void Show() { box.BeginUpdate(); box.Items.Clear(); box.Items.AddRange([.. l.Where(x => x.Name.Contains(find.Text.Trim(), StringComparison.CurrentCultureIgnoreCase))]); if (box.Items.Count > 0) box.SelectedIndex = 0; box.EndUpdate(); }
        using var f = Dialog(title, p, 460, 480, out _); find.TextChanged += (_, _) => Show(); box.DoubleClick += (_, _) => f.DialogResult = DialogResult.OK; Show(); return f.ShowDialog(this) == DialogResult.OK ? box.SelectedItem as Choice : null;
    }
    (string A, string B)? Ask(string title, string a, string av, string? b, string bv)
    {
        var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(12) }; TextBox Box(string n, string v) { p.Controls.Add(new Label { Text = n, AutoSize = true, Margin = new Padding(3, 6, 3, 2) }); var t = new TextBox { Text = v, Width = 410, AccessibleName = n }; p.Controls.Add(t); return t; }
        var x = Box(a, av); var y = b is null ? null : Box(b, bv); using var f = Dialog(title, p, 450, b is null ? 130 : 190, out _); return f.ShowDialog(this) == DialogResult.OK ? (x.Text.Trim(), y?.Text.Trim() ?? "") : null;
    }
}
