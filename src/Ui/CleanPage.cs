using SkiaSharp;
namespace Knobwave.Ui;

/// Wipe the deck without setting anything off: touch, buttons and knobs do nothing for 20 seconds. The engine drops them.
sealed class CleanPage(Engine e) : Page(e)
{
    public const int Seconds = 20;
    public override string Name => "Clean"; public override bool FullScreen => true; public override int WaitMs => 200; int shown = -1;
    public override void Touch(Deck.TouchEvent t) { }
    int Left => (int)Math.Ceiling(E.CleanLeft);
    public override void Enter() => shown = -1;
    public override bool Tick() { if (Left == shown) return false; shown = Left; return true; }
    public override void Paint(SKCanvas c)
    {
        c.Clear(SKColors.Black); // dust and fingerprints show best on black
        c.Label($"{Left}", 400, 260, 120, Draw.Text, true, SKTextAlign.Center); c.Label("Touch, buttons and knobs are off", 400, 320, 20, Draw.Dim, false, SKTextAlign.Center);
    }
}
