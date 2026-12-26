using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;
namespace Knobwave.Ui;

/// How Knobwave's windows on the PC look: Windows 11's Settings, in the same colours and sizes as LumaGuard Desktop.
/// Everything is drawn on ordinary Windows controls, so the keyboard and screen readers work as usual.
static class Look
{
    public static bool Dark; public static Color Back, Card, Edge, Text, Sub, Field, Hot, Accent, OnAccent, Rail;
    static Color Grey(int v) => Color.FromArgb(v, v, v); static int Light(Color c) => c.R * 3 + c.G * 6 + c.B;

    public static void Load(bool? dark = null)
    {
        if (SystemInformation.HighContrast)
        {
            Back = Card = Field = Hot = SystemColors.Window; Edge = Text = Sub = Rail = SystemColors.WindowText; Accent = SystemColors.Highlight; OnAccent = SystemColors.HighlightText; Dark = Back.R + Back.G + Back.B < 384; return;
        }
        Dark = dark ?? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is 0;
        (Back, Card, Edge, Text, Sub) = Dark ? (Grey(32), Grey(43), Grey(58), Color.White, Grey(170)) : (Grey(243), Color.White, Grey(226), Grey(27), Grey(96));
        (Field, Hot, Rail, Accent) = Dark ? (Grey(55), Grey(64), Grey(150), Color.FromArgb(96, 205, 255)) : (Grey(251), Grey(240), Grey(138), Color.FromArgb(0, 95, 184));
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", "AccentPalette", null) is byte[] { Length: 32 } p)
        {   // the shade Windows uses for each theme, unless it would hardly show
            int at = Dark ? 4 : 16; var c = Color.FromArgb(p[at], p[at + 1], p[at + 2]); if (Dark ? Light(c) > 1300 : Light(c) < 1500) Accent = c;
        }
        OnAccent = Light(Accent) > 1400 ? Color.Black : Color.White;
    }

    static readonly Dictionary<(string, float, bool), Font> fonts = [];
    static Font Get(Control c, string face, float px, bool bold = false) { var k = (face, px * c.DeviceDpi / 96f, bold); if (!fonts.TryGetValue(k, out var f)) fonts[k] = f = new Font(face, k.Item2, FontStyle.Regular, GraphicsUnit.Pixel); return f; }
    public static Font Body(Control c) => Get(c, "Segoe UI", 14); public static Font Bold(Control c) => Get(c, "Segoe UI Semibold", 14); public static Font Title(Control c) => Get(c, "Segoe UI Semibold", 22); public static Font Small(Control c) => Get(c, "Segoe UI", 12); public static Font Glyphs(Control c, float px = 16) => Get(c, "Segoe MDL2 Assets", px);
    public static int S(this Control c, int v) => (int)Math.Round(v * c.DeviceDpi / 96.0);

    public static void Round(Graphics g, RectangleF r, float radius, Color fill, Color? line = null, float width = 1)
    {
        var was = g.SmoothingMode; g.SmoothingMode = SmoothingMode.AntiAlias; if (line is not null) r = RectangleF.Inflate(r, -width / 2, -width / 2);
        using var p = new GraphicsPath(); float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height)); if (d < 1) d = 1;
        p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90); p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90); p.CloseFigure();
        if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, p); if (line is { } l) using (var n = new Pen(l, width)) g.DrawPath(n, p); g.SmoothingMode = was;
    }
    public static void Dot(Graphics g, float x, float y, float r, Color c) => Round(g, new(x - r, y - r, 2 * r, 2 * r), r, c);
    const TextFormatFlags Line = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
    public static void Write(Graphics g, string s, Font f, Rectangle r, Color c, bool middle = false) => TextRenderer.DrawText(g, s, f, r, c, Line | (middle ? TextFormatFlags.HorizontalCenter : TextFormatFlags.Left));

    [DllImport("dwmapi")] static extern int DwmSetWindowAttribute(nint w, int what, ref int v, int size); [DllImport("uxtheme", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(nint w, string? app, string? ids);
    /// The colours for a window made of plain controls.
    public static void Paint(Control c)
    {
        if (c is Form f) { Load(); Dress(f); } else if (c is ScrollableControl or TextBox) Dress(c); (c.BackColor, c.ForeColor) = c is TextBox or Button ? (Field, Text) : (Back, Text); if (c is TextBox t) t.BorderStyle = BorderStyle.FixedSingle; if (c is LinkLabel l) l.LinkColor = l.ActiveLinkColor = l.VisitedLinkColor = Accent;
        if (c is Button b) { b.FlatStyle = FlatStyle.Flat; b.FlatAppearance.BorderColor = Edge; b.FlatAppearance.MouseOverBackColor = Hot; b.FlatAppearance.MouseDownBackColor = Card; } foreach (Control x in c.Controls) Paint(x);
    }
    /// Title bar and scroll bars.
    public static void Dress(Control c)
    {
        void Now() { if (c is Form) { int d = Dark ? 1 : 0, b = ColorTranslator.ToWin32(Back); _ = DwmSetWindowAttribute(c.Handle, 20, ref d, 4); _ = DwmSetWindowAttribute(c.Handle, 35, ref b, 4); } else _ = SetWindowTheme(c.Handle, Dark ? "DarkMode_Explorer" : "Explorer", null); }
        if (c.IsHandleCreated) Now(); c.HandleCreated += (_, _) => Now();
    }
}

/// A rounded panel. Rows are separated by a line.
sealed class Card : Panel
{
    public readonly List<int> Lines = []; public readonly List<(string Glyph, Rectangle At)> Icons = [];
    public Card() { DoubleBuffered = true; ResizeRedraw = true; BackColor = Look.Card; }
    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Back); Look.Round(g, new(0, 0, Width, Height), this.S(8), Look.Card, Look.Edge); using var p = new Pen(Look.Edge); foreach (int y in Lines) g.DrawLine(p, 1, y, Width - 2, y);
        foreach (var (s, r) in Icons) Look.Write(g, s, Look.Glyphs(this), r, Look.Text, true);
    }
}

sealed class Switch : CheckBox
{
    bool hot, down;
    public Switch() { AutoSize = false; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Card); int i = this.S(3); var a = new RectangleF(i, i, Width - 2 * i, Height - 2 * i); if (Focused && ShowFocusCues) Look.Round(g, new(0, 0, Width, Height), Height / 2f, Color.Transparent, Look.Text);
        Look.Round(g, a, a.Height / 2, Checked ? Look.Accent : hot ? Look.Hot : Look.Field, Checked ? Look.Accent : Look.Rail);
        float k = this.S(down ? 5 : hot ? 7 : 6); Look.Dot(g, Checked ? a.Right - a.Height / 2 : a.Left + a.Height / 2, Height / 2f, k, Checked ? Look.OnAccent : Look.Sub);
    }
}

/// A button, or with Tab set the name of a page.
class Flat : Button
{
    public string Glyph = ""; public bool Tab, Chosen; bool hot, down;
    public Flat() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hot = down = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; base.OnMouseDown(e); Invalidate(); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; base.OnMouseUp(e); Invalidate(); }
    public int Wanted => TextRenderer.MeasureText(Text, Look.Body(this)).Width + this.S(Glyph == "" ? 24 : 48);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; bool ring = Focused && ShowFocusCues; g.Clear(Parent is Card ? Look.Card : Look.Back); var ink = Enabled && !down ? Look.Text : Look.Sub;
        if (Tab)
        {
            var font = Chosen ? Look.Bold(this) : Look.Body(this); int words = TextRenderer.MeasureText(g, Text, font, Size.Empty, TextFormatFlags.NoPadding).Width, x = (Width - words - this.S(26)) / 2, line = this.S(28);
            Look.Round(g, new(0, 0, Width, Height), this.S(4), hot ? Look.Dark ? Look.Card : Look.Hot : Color.Transparent, ring ? Look.Text : null); if (Chosen) Look.Round(g, new((Width - line) / 2f, Height - this.S(4), line, this.S(3)), this.S(2), Look.Accent);
            Look.Write(g, Glyph, Look.Glyphs(this), new(x, 0, this.S(20), Height), Chosen ? Look.Accent : Look.Sub, true); Look.Write(g, Text, font, new(x + this.S(26), 0, words + this.S(4), Height), Chosen ? ink : Look.Sub); return;
        }
        Look.Round(g, new(0, 0, Width, Height), this.S(4), down ? Look.Card : hot && Enabled ? Look.Hot : Look.Field, ring ? Look.Text : Look.Edge);
        if (Glyph == "") Look.Write(g, Text, Look.Body(this), new(0, 0, Width, Height), ink, true);
        else { Look.Write(g, Glyph, Look.Glyphs(this, 14), new(this.S(8), 0, this.S(22), Height), ink, true); Look.Write(g, Text, Look.Body(this), new(this.S(36), 0, Width - this.S(40), Height), ink); }
    }
}

/// A small round colour to choose. The empty colour is the theme's.
sealed class Swatch : RadioButton
{
    public Color Colour; public Swatch() { AutoSize = false; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Card); float m = Width / 2f; if (Checked || Focused && ShowFocusCues) Look.Round(g, new(0, 0, Width, Height), m, Color.Transparent, Checked ? Look.Accent : Look.Text, this.S(2)); Look.Dot(g, m, m, m - this.S(4), Colour);
    }
}

sealed class Slider : TrackBar
{
    /// What the number is called, such as "80%".
    public Func<int, string> Says = v => v.ToString(); public event Action? Done; bool hot, drag; int Pad => this.S(12); int Room => this.S(52); int Run => Math.Max(1, Width - 2 * Pad - Room);
    public Slider() { AutoSize = false; TickStyle = TickStyle.None; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    void To(int x) { int v = Minimum + (int)Math.Round((double)(x - Pad) / Run * (Maximum - Minimum) / SmallChange) * SmallChange; v = Math.Clamp(v, Minimum, Maximum); if (v != Value) Value = v; Invalidate(); }
    protected override void OnValueChanged(EventArgs e) { base.OnValueChanged(e); Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); } protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnKeyUp(KeyEventArgs e) { base.OnKeyUp(e); Done?.Invoke(); }
    protected override void WndProc(ref Message m)
    {
        int x = (short)(m.LParam.ToInt64() & 0xFFFF);
        switch (m.Msg)
        {
            case 0x201: Focus(); Capture = drag = true; To(x); return; // a click goes straight to that spot
            case 0x200 when drag: To(x); return;
            case 0x202: if (drag) { Capture = drag = false; Invalidate(); Done?.Invoke(); } return;
            case 0x215: if (drag) { drag = false; Invalidate(); Done?.Invoke(); } break;
            case 0x20A: Sheet.Wheel(this, m); return;
        }
        base.WndProc(ref m);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Card); float t = this.S(2), y = Height / 2f, x = Pad + (float)Run * (Value - Minimum) / Math.Max(1, Maximum - Minimum), a = this.S(10);
        Look.Round(g, new(Pad, y - t, Run, 2 * t), t, Look.Rail); if (x > Pad + 1) Look.Round(g, new(Pad, y - t, x - Pad, 2 * t), t, Look.Accent);
        if (Focused && ShowFocusCues) Look.Dot(g, x, y, a + this.S(2), Look.Text); Look.Round(g, new(x - a, y - a, 2 * a, 2 * a), a, Look.Dark ? Color.FromArgb(69, 69, 69) : Color.White, Look.Edge); Look.Dot(g, x, y, this.S(drag ? 5 : hot ? 7 : 6), Look.Accent);
        TextRenderer.DrawText(g, Says(Value), Look.Body(this), new Rectangle(Width - Room, 0, Room, Height), Look.Text, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

sealed class Drop : ComboBox
{
    bool hot;
    public Drop() { DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed; FlatStyle = FlatStyle.Flat; MaxDropDownItems = 16; BackColor = Look.Field; ForeColor = Look.Text; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    protected override void OnMouseEnter(EventArgs e) { hot = true; base.OnMouseEnter(e); Invalidate(); } protected override void OnMouseLeave(EventArgs e) { hot = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); } protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void WndProc(ref Message m) { if (m.Msg == 0x20A && !DroppedDown) { Sheet.Wheel(this, m); return; } base.WndProc(ref m); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Look.Card); Look.Round(g, new(0, 0, Width, Height), this.S(4), hot ? Look.Hot : Look.Field, Focused && ShowFocusCues ? Look.Text : Look.Edge);
        Look.Write(g, SelectedItem?.ToString() ?? "", Look.Body(this), new(this.S(11), 0, Width - this.S(42), Height), Look.Text); Look.Write(g, "\uE70D", Look.Glyphs(this, 12), new(Width - this.S(30), 0, this.S(24), Height), Look.Sub, true);
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return; bool on = (e.State & DrawItemState.Selected) != 0; using var b = new SolidBrush(on ? Look.Accent : Look.Field); e.Graphics.FillRectangle(b, e.Bounds);
        var r = e.Bounds; r.X += this.S(11); r.Width -= this.S(14); Look.Write(e.Graphics, Items[e.Index]?.ToString() ?? "", Look.Body(this), r, on ? Look.OnAccent : Look.Text);
    }
}

/// A list with an icon, a name and what it is.
sealed class Rows : ListBox
{
    public sealed record Row(string Glyph, string Name, string Note) { public override string ToString() => Note == "" ? Name : Name + ", " + Note; }
    public string Empty = "";
    public Rows() { DrawMode = DrawMode.OwnerDrawFixed; BorderStyle = BorderStyle.None; BackColor = Look.Card; ForeColor = Look.Text; IntegralHeight = false; Look.Dress(this); }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || Items[e.Index] is not Row w) return; bool on = (e.State & DrawItemState.Selected) != 0; var g = e.Graphics; var r = e.Bounds; using (var b = new SolidBrush(Look.Card)) g.FillRectangle(b, r);
        if (on) { Look.Round(g, new(r.X + this.S(4), r.Y + 1, r.Width - this.S(8), r.Height - 2), this.S(4), Look.Hot, (e.State & (DrawItemState.Focus | DrawItemState.NoFocusRect)) == DrawItemState.Focus ? Look.Text : null); Look.Round(g, new(r.X + this.S(4), r.Y + r.Height * .28f, this.S(3), r.Height * .44f), this.S(2), Look.Accent); }
        Look.Write(g, w.Glyph, Look.Glyphs(this), new(r.X + this.S(12), r.Y, this.S(28), r.Height), on ? Look.Accent : Look.Sub, true); int half = w.Note == "" ? r.Width - this.S(60) : (int)(r.Width * .42);
        Look.Write(g, w.Name, Look.Body(this), new(r.X + this.S(50), r.Y, half - this.S(8), r.Height), Look.Text); Look.Write(g, w.Note, Look.Small(this), new(r.X + this.S(50) + half, r.Y, r.Width - half - this.S(62), r.Height), Look.Sub);
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x20A && Items.Count * ItemHeight <= Height) { Sheet.Wheel(this, m); return; } base.WndProc(ref m);
        if (m.Msg == 0xF && Items.Count == 0 && Empty != "") { using var g = CreateGraphics(); Look.Write(g, Empty, Look.Body(this), ClientRectangle, Look.Sub, true); }
    }
}

/// One page of settings: headings and cards below each other. It scrolls when it is taller than the window.
sealed class Sheet : Panel
{
    public int Wide, Y; Card? card; int row, left, top, low, across; bool beside;
    public Sheet(Control host, int wide) { Parent = host; DoubleBuffered = true; AutoScroll = true; BackColor = Look.Back; ForeColor = Look.Text; Font = Look.Body(this); Wide = across = wide; left = this.S(24); Y = this.S(12); Look.Dress(this); }
    [DllImport("user32")] static extern nint SendMessage(nint h, int msg, nint w, nint l);
    /// The wheel moves the page, never a setting that happens to be below the pointer.
    public static void Wheel(Control c, Message m) { for (var p = c.Parent; p is not null; p = p.Parent) if (p is Sheet) { SendMessage(p.Handle, m.Msg, m.WParam, m.LParam); return; } }
    protected override Point ScrollToControl(Control c) => c is Rows ? DisplayRectangle.Location : base.ScrollToControl(c);

    Label Words(Control on, string s, Font f, Color c, int x, int y, int w) { var l = new Label { Text = s, Font = f, ForeColor = c, BackColor = on == this ? Look.Back : Look.Card, AutoSize = true, MaximumSize = new(w, 0), Location = new(x, y), UseMnemonic = false }; on.Controls.Add(l); return l; }
    /// Two columns: what follows goes into the left one, this wide, after Next into the right one, and after Join below both.
    public void Split(int first) { Join(); top = Y; Wide = this.S(first); beside = true; }
    public void Next() { End(); low = Y; Y = top; left += Wide + this.S(16); Wide = this.S(24) + across - left; }
    public void Join() { End(); if (!beside) return; Y = Math.Max(Y, low); left = this.S(24); Wide = across; low = 0; beside = false; }
    public void Head(string s) { End(); Y += this.S(6); Words(this, s, Look.Bold(this), Look.Text, left + this.S(2), Y, Wide); Y += this.S(28); }
    public void Note(string s) { End(); var l = Words(this, s, Look.Small(this), Look.Sub, left + this.S(2), Y, Wide - this.S(4)); Y += l.PreferredHeight + this.S(12); }
    public Card Card(int x = 0, int w = 0) { End(); card = new Card { Location = new(left + x, Y), Width = w > 0 ? w : Wide, AccessibleRole = AccessibleRole.Grouping }; row = 0; return card; }
    /// The next card starts below this one, or with beside at the same height.
    public void End(bool beside = false) { if (card is null) return; card.Height = row; Controls.Add(card); if (!beside) Y += row + this.S(12); card = null; }
    public T Row<T>(string glyph, string name, string note, T control, int width) where T : Control
    {
        var c = card ??= Card(); if (row > 0) c.Lines.Add(row); int x = this.S(glyph == "" ? 16 : 54), end = c.Width - this.S(16), w = this.S(width), h = this.S(control is Switch ? 26 : control is Slider ? 28 : 30);
        c.Controls.Add(control); control.Font = Look.Body(this); if (control.AccessibleName is null) control.AccessibleName = name; if (note != "") control.AccessibleDescription = note; if (control is Drop d) { d.ItemHeight = this.S(24); }
        if (control is not FlowLayoutPanel) w = Math.Min(w, Math.Max(c.Width * 2 / 5, end - x - this.S(14) - TextRenderer.MeasureText(name, Look.Body(this)).Width)); int room = end - w - x - this.S(12); var a = Words(c, name, Look.Body(this), Look.Text, x, 0, room); int tall = a.PreferredHeight; Label? b = note == "" ? null : Words(c, note, Look.Small(this), Look.Sub, x, 0, room); if (b is not null) tall += b.PreferredHeight + this.S(1);
        int high = Math.Max(this.S(46), tall + this.S(20)); a.Top = row + (high - tall) / 2; if (b is not null) b.Top = a.Top + a.PreferredHeight + this.S(1);
        control.SetBounds(end - w, row + (high - h) / 2, w, h); if (control is TextBox) control.Top = row + (high - control.Height) / 2; if (control is Drop d2 && d2.Height != h) d2.Top = row + (high - d2.Height) / 2; if (glyph != "") c.Icons.Add((glyph, new(this.S(14), row, this.S(28), high))); row += high; return control;
    }
    public T Block<T>(T control, int height) where T : Control { var c = card ??= Card(); if (row > 0) c.Lines.Add(row); int p = this.S(6); c.Controls.Add(control); control.Font = Look.Body(this); control.SetBounds(p, row + p, c.Width - 2 * p, this.S(height)); if (control is Rows r) r.ItemHeight = this.S(34); row += this.S(height) + 2 * p; return control; }
    /// A row with two controls, below the names given to the first row.
    public void Pair(string name, Control a, Control b, params string[] heads)
    {
        var c = card ??= Card(); int half = this.S(176), h = this.S(30), end = c.Width - this.S(16), first = end - 2 * half - this.S(8); if (heads.Length == 2) { for (int i = 0; i < 2; i++) Words(c, heads[i], Look.Small(this), Look.Sub, first + i * (half + this.S(8)) + this.S(2), row + this.S(10), half); row += this.S(26); } else c.Lines.Add(row);
        var l = Words(c, name, Look.Body(this), Look.Text, this.S(16), 0, first - this.S(24)); l.Top = row + (this.S(46) - l.PreferredHeight) / 2; int x = first; foreach (var k in new[] { a, b }) { c.Controls.Add(k); k.Font = Look.Body(this); if (k is Drop d) d.ItemHeight = this.S(24); k.SetBounds(x, row + this.S(8), half, h); k.Top = row + (this.S(46) - k.Height) / 2; x += half + this.S(8); } row += this.S(46);
    }
    /// A row with several controls, each this wide, against the right side.
    public void Line(string glyph, string name, params (Control Control, int Wide)[] all)
    {
        var c = card ??= Card(); if (row > 0) c.Lines.Add(row); int high = this.S(46), x = c.Width - this.S(16) + this.S(8); foreach (var (_, w) in all) x -= this.S(w) + this.S(8); c.Icons.Add((glyph, new(this.S(14), row, this.S(28), high)));
        var l = new Label { Text = name, Font = Look.Body(this), ForeColor = Look.Text, BackColor = Look.Card, AutoSize = false, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Bounds = new(this.S(54), row + this.S(8), x - this.S(62), this.S(30)) }; c.Controls.Add(l);
        foreach (var (k, w) in all) { c.Controls.Add(k); k.Font = Look.Body(this); if (k is Drop d) d.ItemHeight = this.S(24); k.SetBounds(x, 0, this.S(w), this.S(k is Slider ? 28 : 30)); k.Top = row + (high - k.Height) / 2; x += this.S(w) + this.S(8); } row += high;
    }
    /// A row that only says something.
    public void Says(string glyph, string name, string what) { var c = card ??= Card(); if (row > 0) c.Lines.Add(row); int x = this.S(54), h = this.S(46); var a = Words(c, name, Look.Body(this), Look.Text, x, 0, c.Width / 2); a.Top = row + (h - a.PreferredHeight) / 2; var b = Words(c, what, Look.Body(this), Look.Sub, 0, 0, c.Width / 2); b.Location = new(c.Width - this.S(16) - b.PreferredWidth, a.Top); c.Icons.Add((glyph, new(this.S(14), row, this.S(28), h))); row += h; }
    /// Buttons next to each other, in the card.
    public void Buttons(params Flat[] all) { var c = card ??= Card(); if (row > 0) c.Lines.Add(row); int x = this.S(12); foreach (var b in all) { c.Controls.Add(b); b.Font = Look.Body(this); b.SetBounds(x, row + this.S(8), b.Wanted, this.S(30)); x += b.Width + this.S(8); } row += this.S(46); }
}
