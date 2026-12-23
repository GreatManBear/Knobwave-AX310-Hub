using System.Diagnostics;
using Knobwave.Data; using Knobwave.Deck;
using SkiaSharp;
namespace Knobwave.Ui;

/// Load, clocks, power and temperature, with power plan, GPU limit and quick actions underneath.
sealed class PcPage : Page
{
    public override string Name => "PC";
    readonly Sensors sensors = new(); PcStats? seen; List<(string Name, Guid Id)> plans = []; Guid active;
    static readonly SKRect Cpu = new(12, 64, 394, 290), Gpu = new(406, 64, 788, 290);
    public PcPage(Engine e) : base(e) => sensors.Changed += e.Wake;
    public override void Enter() { plans = Power.Plans(); active = Power.Active; sensors.Start(); }
    public override void Leave() => sensors.Stop();
    public override bool Tick() { if (seen == sensors.Now) return false; seen = sensors.Now; return true; }

    public override void Paint(SKCanvas c)
    {
        c.Box(Cpu, Draw.Panel); c.Box(Gpu, Draw.Panel);
        if (seen is not { } s) { c.Label("Reading sensors…", 28, 100, 19, Draw.Dim); return; }
        float[] cpu, gpu; lock (sensors.CpuHistory) { cpu = [.. sensors.CpuHistory]; gpu = [.. sensors.GpuHistory]; }
        Head(c, Cpu, "CPU", s.CpuLoad, $"{s.CpuGhz:0.00} GHz", s.CpuWatts > 0 ? $"{s.CpuWatts:0} W" : "", "");
        c.Spark(cpu, new SKRect(28, 150, 378, 196), Draw.Accent, 0, 100);
        float w = 350f / s.Cores.Length; for (int i = 0; i < s.Cores.Length; i++) { float x = 28 + i * w; c.Box(new SKRect(x, 208, x + w - 3, 240), Draw.Raised, 2); float h = 32 * s.Cores[i]; if (h > 1) c.Box(new SKRect(x, 240 - h, x + w - 3, 240), Draw.Accent, 2); }
        Meter(c, Cpu, "Memory", s.RamUsed, s.RamTotal);
        if (s.HasGpu)
        {
            Head(c, Gpu, s.GpuName, s.GpuLoad, $"{s.GpuMhz:0} MHz", s.GpuDefaultLimit > 0 ? $"{s.GpuWatts:0} W" : s.GpuShare > 0 ? $"{s.GpuShare:0}% power" : "", s.GpuTemp > 0 ? $"{s.GpuTemp:0}°C" : ""); c.Spark(gpu, new SKRect(422, 150, 772, 196), Draw.Up, 0, 100);
            if (s.GpuLimit > 0) c.Label($"Power limit {s.GpuLimit:0} W", 422, 230, 17, Draw.Dim); c.Label($"↓ {Rate(s.Down)}   ↑ {Rate(s.Up)}", 772, 230, 17, Draw.Dim, false, SKTextAlign.Right); Meter(c, Gpu, "Video memory", s.VramUsed, s.VramTotal);
        }
        for (int i = 0; i < Buttons.Count; i++) { var b = Buttons[i]; c.Box(b.R, b.On ? Draw.Accent : Draw.Raised); c.Label(b.Text, b.R.MidX, b.R.MidY + 6, 17, b.On ? Draw.OnAccent : Draw.Text, true, SKTextAlign.Center, b.R.Width - 10); }
        c.Label("Power plan", 14, 318, 15, Draw.Dim); if (s.GpuDefaultLimit > 0) c.Label("GPU power limit", 490, 318, 15, Draw.Dim);
    }
    static string Rate(double b) => b >= 1e6 ? $"{b / 1e6:0.0} MB/s" : $"{b / 1e3:0} KB/s";
    static void Head(SKCanvas c, SKRect r, string name, double load, string a, string b, string t)
    {
        c.Label(name, r.Left + 16, 90, 17, Draw.Dim, true, max: 200); c.Label($"{load:0}%", r.Left + 16, 136, 38, Draw.Text, true);
        c.Label(a, r.Right - 16, 136, 22, Draw.Text, true, SKTextAlign.Right); c.Label(t != "" ? $"{t}   {b}" : b, r.Right - 16, 92, 19, Draw.Text, true, SKTextAlign.Right);
    }
    static void Meter(SKCanvas c, SKRect r, string name, double used, double total)
    {
        c.Label(name, r.Left + 16, 264, 15, Draw.Dim); c.Label($"{used:0.0} of {total:0} GB", r.Right - 16, 264, 15, Draw.Text, false, SKTextAlign.Right);
        c.Box(new SKRect(r.Left + 16, 272, r.Right - 16, 278), Draw.Raised, 3); if (total > 0) c.Box(new SKRect(r.Left + 16, 272, r.Left + 16 + (r.Width - 32) * (float)(used / total), 278), Draw.Text, 3);
    }

    List<(SKRect R, string Text, bool On, Action Do)> Buttons
    {
        get
        {
            var l = new List<(SKRect, string, bool, Action)>(); float w = 466f / Math.Max(1, plans.Count);
            for (int i = 0; i < plans.Count; i++) { var p = plans[i]; l.Add((SKRect.Create(12 + i * w, 326, w - 8, 60), p.Name, p.Id == active, () => { Power.SetPlan(p.Id); active = Power.Active; })); }
            if (seen is { GpuDefaultLimit: > 0 } s)
            {
                int cool = (int)Math.Round(s.GpuDefaultLimit * 2 / 30) * 10, full = (int)s.GpuDefaultLimit;
                l.Add((SKRect.Create(490, 326, 145, 60), $"Cool {cool} W", Math.Abs(s.GpuLimit - cool) < 1, () => Power.GpuLimit(cool, s.GpuDefaultLimit))); l.Add((SKRect.Create(643, 326, 145, 60), $"Stock {full} W", Math.Abs(s.GpuLimit - full) < 1, () => Power.GpuLimit(full, s.GpuDefaultLimit)));
            }
            (string, Action)[] quick = [("Lock PC", () => Power.LockWorkStation()), ("Screens off", Power.ScreensOff), ("Screenshot", () => Open("ms-screenclip:")), ("Task Manager", () => Open("taskmgr.exe"))];
            for (int i = 0; i < quick.Length; i++) l.Add((SKRect.Create(12 + i * 195.5f, 404, 187.5f, 64), quick[i].Item1, false, quick[i].Item2));
            return l;
        }
    }
    static void Open(string what) { try { Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }); } catch (Exception e) { Log.Write("open: " + e.Message); } }
    public override void Touch(TouchEvent t)
    {
        if (t.Phase == TouchPhase.Down) foreach (var b in Buttons) if (b.R.Contains(t.X, t.Y)) { b.Do(); E.Redraw(); return; }
    }
}
