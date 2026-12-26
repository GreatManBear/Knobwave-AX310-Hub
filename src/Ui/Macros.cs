using System.Runtime.InteropServices;
using Knobwave.Audio;
namespace Knobwave.Ui;

/// Several actions in a row. A step is any action of a tile, or "wait:500" (milliseconds). Every: 0 = once, else again after
/// this many milliseconds until it is started a second time.
public sealed record Macro(string Name, List<string> Steps, int Every = 0);

/// Runs macros. Keys go through Windows' usual SendInput, which marks them as sent by a program, and that is left as it is:
/// games may forbid automation, so a repeating macro does not run while a game is in front.
static class Macros
{
    public const int Shortest = 100, Longest = 3_600_000; const int Between = 40;
    [DllImport("user32")] static extern nint GetForegroundWindow(); [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    static readonly object gate = new(); static readonly Dictionary<string, CancellationTokenSource> running = new(StringComparer.OrdinalIgnoreCase);
    /// Replaced in tests.
    public static Func<bool> GameInFront = () => { _ = GetWindowThreadProcessId(GetForegroundWindow(), out int pid); return pid > 0 && Games.Is(Native.ProcessPath(pid)); };

    public static Macro? Find(string name) => Config.Current.Macros.FirstOrDefault(m => m.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
    public static bool Running(string name) { lock (gate) return running.ContainsKey(name.Trim()); }
    public static void StopAll() { lock (gate) foreach (var c in running.Values) c.Cancel(); }

    /// Starts it, or stops it when it is running.
    public static void Toggle(Engine e, string name)
    {
        name = name.Trim(); CancellationTokenSource stop;
        lock (gate)
        {
            if (running.TryGetValue(name, out var on)) { on.Cancel(); return; }
            if (Find(name) is null) { e.Toast("That macro is gone"); return; } running[name] = stop = new();
        }
        var m = Find(name)!; e.Redraw();
        _ = Task.Run(async () =>
        {
            string? said = null;
            try
            {
                int every = m.Every <= 0 ? 0 : Math.Clamp(m.Every, Shortest, Longest);
                do
                {
                    if (every > 0 && GameInFront()) { said = m.Name + ": repeating is off in games"; break; }
                    foreach (var step in m.Steps)
                    {
                        if (step.StartsWith("wait:", StringComparison.OrdinalIgnoreCase)) { await Task.Delay(Math.Clamp(int.TryParse(step[5..], out int ms) ? ms : 0, 0, Longest), stop.Token); continue; }
                        if (Actions.Kind(step) == "macro") continue; // none inside another: they could go round forever
                        e.Post(() => { if (!stop.IsCancellationRequested) Actions.Run(e, step); }); await Task.Delay(Between, stop.Token);
                    }
                    if (every > 0) await Task.Delay(every, stop.Token);
                } while (every > 0);
            }
            catch (OperationCanceledException) { said = m.Name + " stopped"; }
            finally { lock (gate) running.Remove(name); }
            if (said is not null) e.Toast(said); e.Redraw();
        });
    }
}
