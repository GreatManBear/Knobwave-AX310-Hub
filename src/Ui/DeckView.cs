using System.Drawing.Drawing2D;
using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// The deck as a picture, at the top of the settings: what its screen shows now, the lights as Knobwave set them, the buttons with what they do.
/// The screen works like the real one. A button or knob leads to its settings. It looks ten times a second, and only while it can be seen.
sealed class DeckView : Control
{
    /// What it is drawn in: 520 x 300, made larger or smaller to fit.
    public const int High = 300; const int Across = 520;
    static readonly RectangleF screen = new(16, 14, 326, 195.6f); static readonly string[] where = ["Top left button", "Top right button", "Bottom left button", "Bottom right button"];
    static RectangleF Button(int i) => new(356 + i % 2 * 76, 14 + i / 2 * 100.8f, 72, 94.8f); static PointF Knob(int i) => new(56 + i * 81.6f, 247);
    readonly Engine engine; readonly System.Windows.Forms.Timer timer = new() { Interval = 100 }; readonly ToolTip tip = new(); byte[]? seen; Bitmap? picture; SKColor[] lights = []; string state = ""; int over = -1; bool touching;
    /// A button (0 to 3) or a knob (4 to 9) was clicked.
    public event Action<int>? Picked;
    /// The one that is being set gets a frame.
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)] public int Chosen { get => chosen; set { if (value != chosen) { chosen = value; Invalidate(); } } } int chosen = -1;
    public Bitmap? Picture => picture; public string State => state;

    public DeckView(Engine engine)
    {
        this.engine = engine; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); SetStyle(ControlStyles.Selectable, false); TabStop = false;
        AccessibleRole = AccessibleRole.Graphic; AccessibleName = "The deck: its screen, buttons and knobs"; timer.Tick += (_, _) => Look(); timer.Start();
    }
    protected override void Dispose(bool all) { if (all) { timer.Dispose(); tip.Dispose(); picture?.Dispose(); picture = null; } base.Dispose(all); }

    float K => Math.Min(Width / (float)Across, Height / (float)High); PointF Corner => new((Width - Across * K) / 2, (Height - High * K) / 2);
    RectangleF On(RectangleF r) { float k = K; var o = Corner; return new(o.X + r.X * k, o.Y + r.Y * k, r.Width * k, r.Height * k); }
    /// The middle of a button, a knob or a spot on the screen (0 to 800, 0 to 480), for the tests.
    public Point At(int part) { var r = On(part < 4 ? Button(part) : new(Knob(part - 4), SizeF.Empty)); return new((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2)); }
    public Point Spot(int x, int y) { var r = On(screen); return new((int)Math.Round(r.X + r.Width * x / 800), (int)Math.Round(r.Y + r.Height * y / 480)); }
    int Part(Point p)
    {
        for (int i = 0; i < 4; i++) if (On(Button(i)).Contains(p)) return i; float k = K; var o = Corner;
        for (int i = 0; i < 6; i++) { var c = Knob(i); float x = o.X + c.X * k - p.X, y = o.Y + c.Y * k - p.Y; if (x * x + y * y < 900 * k * k) return 4 + i; } return On(screen).Contains(p) ? 10 : -1;
    }

    /// Draws only what changed since the last look.
    public void Look()
    {
        bool hidden = !Visible || FindForm() is not { WindowState: not FormWindowState.Minimized }; timer.Interval = hidden ? 1000 : 100; if (hidden) return;
        string now = !engine.Deck.Connected ? "Deck not connected" : engine.Shade == Shade.Dark ? "Screen off" : engine.Shown is null ? "Waiting for the first picture" : ""; if (now != state) { state = now; Invalidate(); }
        if (engine.Shown is { } jpeg && jpeg != seen && now == "") { seen = jpeg; Take(jpeg); Invalidate(Rectangle.Ceiling(On(screen))); }
        var l = engine.LightsNow; if (!l.AsSpan().SequenceEqual(lights)) { lights = l; var s = Rectangle.Ceiling(On(screen)); using var rest = new Region(ClientRectangle); rest.Exclude(Rectangle.Inflate(s, -2, -2)); Invalidate(rest); }
    }
    /// JPEG can be read at half size for a fraction of the work, which is enough for most windows.
    internal void Take(byte[] jpeg)
    {
        try
        {
            var r = Rectangle.Round(On(screen)); if (r.Width < 8 || r.Height < 8) return; using var data = SKData.CreateCopy(jpeg); using var codec = SKCodec.Create(data); if (codec is null) return;
            var size = codec.GetScaledDimensions(r.Width <= 400 ? .5f : 1); using var full = new SKBitmap(new SKImageInfo(size.Width, size.Height, SKColorType.Bgra8888, SKAlphaType.Opaque)); if (codec.GetPixels(full.Info, full.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput)) return;
            if (picture?.Size != r.Size) { picture?.Dispose(); picture = new(r.Width, r.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb); }
            var bits = picture.LockBits(new(Point.Empty, r.Size), System.Drawing.Imaging.ImageLockMode.WriteOnly, picture.PixelFormat);
            try { using var to = SKSurface.Create(new SKImageInfo(r.Width, r.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), bits.Scan0, bits.Stride); using var from = SKImage.FromBitmap(full); to.Canvas.DrawImage(from, new SKRect(0, 0, r.Width, r.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); }
            finally { picture.UnlockBits(bits); }
        }
        catch (Exception e) { Log.Write("deck picture: " + e.Message); }
    }

    /// A light at half its power looks about three quarters as bright, which a colour on a screen does not.
    static Color Shine(SKColor c) { static int V(byte v) => (int)Math.Round(255 * Math.Sqrt(v / 255.0)); return Color.FromArgb(V(c.Red), V(c.Green), V(c.Blue)); }
    static Color Mix(Color a, Color b, double k) => Color.FromArgb((int)(a.R + (b.R - a.R) * k), (int)(a.G + (b.G - a.G) * k), (int)(a.B + (b.B - a.B) * k));
    static readonly Color body = Color.FromArgb(24, 24, 27), key = Color.FromArgb(40, 40, 44), edge = Color.FromArgb(66, 66, 72), dark = Color.FromArgb(52, 52, 57);
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(Ui.Look.Back); float k = K; if (k <= 0) return; var o = Corner; Ui.Look.Round(g, new(o.X, o.Y, Across * k, High * k), 16 * k, body, edge);
        Color Lit(int n, Color off) { if (n >= lights.Length || lights[n] is { Red: 0, Green: 0, Blue: 0 }) return off; return Mix(off, Shine(lights[n]), .95); }
        var s = On(screen); if (picture is not null && state == "") g.DrawImageUnscaled(picture, Rectangle.Round(s).Location); else { using var black = new SolidBrush(Color.Black); g.FillRectangle(black, s); Ui.Look.Write(g, state, Ui.Look.Small(this), Rectangle.Round(s), Color.FromArgb(170, 170, 176), true); }
        for (int i = 0; i < 4; i++)
        {
            var r = On(Button(i)); if (chosen == i) Ui.Look.Round(g, RectangleF.Inflate(r, 3 * k, 3 * k), 10 * k, body, Color.White, 2 * k); var c = Lit(60 + i, edge); Ui.Look.Round(g, r, 8 * k, Mix(over == i ? Mix(key, Color.White, .08) : key, c, .12), c, 2 * k); var (glyph, name) = Does(i); bool words = k > .7f; int half = (int)(r.Height * (words ? .56f : 1));
            Ui.Look.Write(g, glyph, Ui.Look.Glyphs(this, 20), new((int)r.X, (int)(r.Y + (words ? 8 * k : 0)), (int)r.Width, half), Color.White, true); if (words) Ui.Look.Write(g, name, Ui.Look.Small(this), new((int)(r.X + 4 * k), (int)(r.Y + r.Height * .6f), (int)(r.Width - 8 * k), (int)(r.Height * .3f)), Color.FromArgb(200, 200, 205), true);
        }
        for (int i = 0; i < 6; i++)
        {
            float x = o.X + Knob(i).X * k, y = o.Y + Knob(i).Y * k; Ui.Look.Dot(g, x, y, 20 * k, chosen == 4 + i ? Color.White : over == 4 + i ? edge : key); if (chosen == 4 + i) Ui.Look.Dot(g, x, y, 18 * k, key); Ui.Look.Write(g, (i + 1).ToString(), Ui.Look.Small(this), new((int)(x - 20 * k), (int)(y - 20 * k), (int)(40 * k), (int)(40 * k)), Color.FromArgb(170, 170, 176), true);
            for (int n = 0; n < 10; n++) { double a = (n + .5) * Math.PI / 5 + Math.PI / 2; Ui.Look.Dot(g, x + (float)Math.Cos(a) * 26 * k, y + (float)Math.Sin(a) * 26 * k, 3.2f * k, Lit(i * 10 + n, dark)); }
        }
        for (int i = 0; i < 32; i++) Ui.Look.Round(g, new(o.X + (40 + i * 13.8f) * k, o.Y + 287 * k, 12.6f * k, 4 * k), 2 * k, Lit(64 + i, dark));
    }
    static (string, string) Does(int i)
    {
        var g = Config.Current; string what = i switch { 0 => g.PressMixerButton, 1 => g.PressVideoButton, 2 => g.PressHubButton, _ => g.PressPlayButton };
        if (what != "") return (Actions.Glyph(what) is { Length: > 0 } s ? s : Icons.Apps, SettingsForm.Called(what)); return i switch { 0 => (Icons.Volume, "Mixer"), 1 => (Icons.Tv, "Video"), 2 => (Icons.Globe, "Hub"), _ => (Icons.Play, "Play") };
    }

    void Touch(TouchPhase phase, Point p) { var r = On(screen); engine.Feed(new TouchEvent(phase, Math.Clamp((int)((p.X - r.X) * 800 / r.Width), 0, 799), Math.Clamp((int)((p.Y - r.Y) * 480 / r.Height), 0, 479))); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e); if (e.Button != MouseButtons.Left) return; int part = Part(e.Location); if (part == 10) { touching = true; Touch(TouchPhase.Down, e.Location); } else if (part >= 0) Picked?.Invoke(part);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e); if (touching) { Touch(TouchPhase.Move, e.Location); return; } int part = Part(e.Location); if (part == over) return; over = part; Cursor = part >= 0 ? Cursors.Hand : Cursors.Default; tip.SetToolTip(this, part is < 0 or 10 ? "" : (part < 4 ? where[part] : $"Knob {part - 3}") + ": settings"); Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (touching && e.Button == MouseButtons.Left) { touching = false; Touch(TouchPhase.Up, e.Location); } }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (over >= 0) { over = -1; Invalidate(); } }
}
