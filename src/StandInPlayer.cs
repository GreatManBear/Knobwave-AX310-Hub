namespace Knobwave;

/// A player on the PC for the tests, which must never touch a real one.
sealed class StandInPlayer : Video.IPcPlayer
{
    double from, since; public string Asked = "";
    public string Title { get; set; } = "a video"; public double Length { get; set; } public double Rate => 1; public bool Playing { get; private set; } = true; public bool Gone { get; set; }
    public double At => Playing ? from + Ui.Engine.Now - since : from;
    public event Action? Changed;
    public void Set(double at, bool playing) { from = at; since = Ui.Engine.Now; Playing = playing; Changed?.Invoke(); }
    Task<bool> Done(string what, double at, bool playing) { Asked = (Asked + " " + what).Trim(); Set(at, playing); return Task.FromResult(true); }
    public Task<bool> Play() => Done("play", At, true); public Task<bool> Pause() => Done("pause", At, false); public Task<bool> Seek(double t) => Done("seek", t, Playing);
    public void Dispose() { }
}
