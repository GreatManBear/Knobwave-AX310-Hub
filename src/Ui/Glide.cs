namespace Knobwave.Ui;

/// A list that follows the finger smoothly and glides on when let go. The deck reports a finger only about ten times a
/// second, so the steps in between are filled in.
sealed class Glide
{
    double pos, target, speed, last, movedAt; bool held; int from;
    public int Pos => (int)Math.Round(pos); public bool Moving => held && Math.Abs(target - pos) > .5 || !held && (Math.Abs(speed) > 20 || Math.Abs(target - pos) > .5);
    public void Down() { held = true; from = Pos; target = pos; speed = 0; movedAt = last = Engine.Now; }
    /// by: how far the finger has pushed the list since it came down.
    public void Move(int by, int max)
    {
        double to = Math.Clamp(from + by, 0, max), now = Engine.Now, dt = Math.Max(.008, now - movedAt); speed = speed * .3 + (to - target) / dt * .7; target = to; movedAt = now;
    }
    public void Up() { held = false; if (Engine.Now - movedAt > .16) speed = 0; speed = Math.Clamp(speed, -2600, 2600); }
    public void Reset() { pos = target = speed = 0; held = false; }
    /// Returns true while the list is on its way.
    public bool Tick(int max)
    {
        double now = Engine.Now, dt = Math.Min(.05, now - last), was = pos; last = now;
        if (!held) { target += speed * dt; speed *= Math.Exp(-dt / .28); if (target < 0 || target > max) { target = Math.Clamp(target, 0, max); speed = 0; } }
        pos += (target - pos) * (1 - Math.Exp(-dt / .025)); if (Math.Abs(target - pos) < .5) pos = target; return Math.Round(pos) != Math.Round(was);
    }
}
