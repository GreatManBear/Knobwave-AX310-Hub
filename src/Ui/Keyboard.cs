using SkiaSharp;
namespace AX310Hub.Ui;

/// On-screen keyboard over the lower half of the deck. Hit returns a character, or one of the names below.
sealed class Keyboard
{
    public const string Back = "back", Enter = "enter", Shift = "shift", Symbols = "sym", Hide = "hide", Space = " ";
    public const int Top = 226; const float KeyH = 60, Gap = 3;
    static readonly string[] Letters = ["qwertyuiop", "asdfghjkl", "zxcvbnm"], Marks = ["1234567890", "@#$%&-+()", "*\"':;!?"];
    bool shift, marks; string? down;

    IEnumerable<(SKRect R, string Key)> Keys()
    {
        var rows = marks ? Marks : Letters; const float w = 80;
        for (int r = 0; r < 3; r++)
        {
            float x = (800 - rows[r].Length * w) / 2;
            for (int i = 0; i < rows[r].Length; i++) yield return (SKRect.Create(x + i * w, Top + 8 + r * KeyH, w, KeyH), shift && !marks ? rows[r][i].ToString().ToUpperInvariant() : rows[r][i].ToString());
        }
        float y3 = Top + 8 + 2 * KeyH, y4 = y3 + KeyH;
        yield return (SKRect.Create(0, y3, 118, KeyH), Shift); yield return (SKRect.Create(682, y3, 118, KeyH), Back);
        yield return (SKRect.Create(0, y4, 100, KeyH), Symbols); yield return (SKRect.Create(100, y4, 80, KeyH), Hide); yield return (SKRect.Create(180, y4, 80, KeyH), ",");
        yield return (SKRect.Create(260, y4, 320, KeyH), Space); yield return (SKRect.Create(580, y4, 80, KeyH), "."); yield return (SKRect.Create(660, y4, 140, KeyH), Enter);
    }
    public void Reset() { shift = marks = false; down = null; }

    public void Paint(SKCanvas c, string enter)
    {
        c.DrawRect(0, Top, 800, 480 - Top, Draw.Fill(Draw.Bg));
        foreach (var (r, k) in Keys())
        {
            var b = SKRect.Create(r.Left + Gap, r.Top + Gap, r.Width - Gap * 2, r.Height - Gap * 2); bool special = k.Length > 1;
            c.Box(b, k == down ? Draw.Line : k == Enter ? Draw.Accent : k == Shift && shift ? Draw.Dim : special ? Draw.Panel : Draw.Raised, 8);
            if (k == Back) c.Glyph(Icons.Delete, b.MidX, b.MidY, 22, Draw.Text); else if (k == Hide) c.Glyph(Icons.Close, b.MidX, b.MidY, 18, Draw.Text);
            else c.Label(k switch { Enter => enter, Shift => "Shift", Symbols => marks ? "abc" : "123", Space => "space", _ => k }, b.MidX, b.MidY + 8, special || k == Space ? 17 : 24, k == Enter ? Draw.OnAccent : k == Space ? Draw.Dim : Draw.Text, special, SKTextAlign.Center);
        }
    }
    public void Down(int x, int y) => down = Keys().FirstOrDefault(k => k.R.Contains(x, y)).Key;
    /// The key pressed, or null if it only changed the layout. Keys act where the finger landed.
    public string? Up()
    {
        var k = down; down = null;
        if (k == Shift) { shift = !shift; return null; }
        if (k == Symbols) { marks = !marks; return null; }
        if (k is { Length: 1 }) shift = false;
        return k;
    }
}
