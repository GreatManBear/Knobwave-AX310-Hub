using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace AX310Hub.Ui;

/// A timer good to about half a millisecond. Ordinary Windows waits come in steps of up to 15.6 ms, which makes
/// 30 pictures a second arrive in an uneven 31/47 ms rhythm.
sealed class PreciseTimer : IDisposable
{
    [DllImport("kernel32", CharSet = CharSet.Unicode, SetLastError = true)] static extern nint CreateWaitableTimerExW(nint attributes, string? name, uint flags, uint access);
    [DllImport("kernel32", SetLastError = true)] static extern bool SetWaitableTimer(nint timer, in long due, int period, nint routine, nint arg, bool resume);
    sealed class Handle : WaitHandle { public Handle(nint h) => SafeWaitHandle = new SafeWaitHandle(h, true); }
    readonly nint raw; readonly Handle handle; readonly WaitHandle[] both = new WaitHandle[2];
    public PreciseTimer() { raw = CreateWaitableTimerExW(0, null, 2 /* high resolution */, 0x1F0003); if (raw == 0) throw new System.ComponentModel.Win32Exception(); handle = new Handle(raw); }
    void Set(double seconds) { long due = -Math.Max(1, (long)(seconds * 1e7)); SetWaitableTimer(raw, due, 0, 0, 0, false); }
    public void Wait(double seconds) { if (seconds <= 0) return; Set(seconds); handle.WaitOne(); }
    /// Until `signal` is set or the time is up.
    public void Wait(WaitHandle signal, double seconds) { Set(seconds); both[0] = signal; both[1] = handle; WaitHandle.WaitAny(both); }
    public void Dispose() => handle.Dispose();
}

/// How evenly pictures reach the deck. Read by the timing test.
sealed class PaceStats
{
    readonly List<double> gaps = [], transfers = []; double last;
    public void Sent(double start, double end) { lock (gaps) { if (start - last < .2) gaps.Add((start - last) * 1000); last = start; transfers.Add((end - start) * 1000); if (gaps.Count > 4000) { gaps.Clear(); transfers.Clear(); } } }
    public string Take()
    {
        lock (gaps)
        {
            if (gaps.Count < 5) return "no moving pictures"; var g = gaps.Order().ToList(); var t = transfers.Order().ToList(); double mean = g.Average();
            string s = $"{1000 / mean:0.0} a second, gap {mean:0.0} ms, spread {Math.Sqrt(g.Average(x => (x - mean) * (x - mean))):0.0} ms, 5%-95% {g[g.Count / 20]:0.0}-{g[g.Count * 19 / 20]:0.0} ms, transfer {t[t.Count / 2]:0.0} ms (95% {t[t.Count * 19 / 20]:0.0})"; gaps.Clear(); transfers.Clear(); return s;
        }
    }
}
