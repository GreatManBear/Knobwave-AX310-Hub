using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
namespace AX310Hub.Data;

public sealed record PcStats(double CpuLoad, double CpuGhz, double CpuWatts, float[] Cores, double RamUsed, double RamTotal, bool HasGpu, string GpuName, double GpuLoad, double GpuMhz, double GpuWatts, double GpuLimit, double GpuDefaultLimit, double GpuTemp, double VramUsed, double VramTotal, double Down, double Up, double GpuShare = 0);

/// Reads Windows performance counters and NVML (other makes: AnyGpu.cs) once a second, and only between Start and Stop: polling the graphics
/// driver in the background is a known cause of game stutter. Needs no admin rights and no driver.
public sealed class Sensors : IDisposable
{
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhOpenQuery(string? src, nint user, out nint q);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(nint q, string path, nint user, out nint c);
    [DllImport("pdh")] static extern int PdhCollectQueryData(nint q);
    [DllImport("pdh")] static extern int PdhGetFormattedCounterValue(nint c, int fmt, nint type, out Value v);
    [DllImport("pdh")] static extern int PdhCloseQuery(nint q);
    [StructLayout(LayoutKind.Explicit)] struct Value { [FieldOffset(0)] public int Status; [FieldOffset(8)] public double D; }
    [DllImport("kernel32")] static extern bool GlobalMemoryStatusEx(ref Mem m);
    [StructLayout(LayoutKind.Sequential)] struct Mem { public int Size; public uint Load; public ulong Total, Free, A, B, C, D, E; }
    [StructLayout(LayoutKind.Sequential)] struct Util { public uint Gpu, Memory; }
    [StructLayout(LayoutKind.Sequential)] struct GpuMem { public ulong Total, Free, Used; }
    [DllImport("nvml")] static extern int nvmlInit_v2(); [DllImport("nvml")] static extern int nvmlShutdown();
    [DllImport("nvml")] static extern int nvmlDeviceGetHandleByIndex_v2(uint i, out nint d);
    [DllImport("nvml")] static extern int nvmlDeviceGetName(nint d, byte[] name, uint n);
    [DllImport("nvml")] static extern int nvmlDeviceGetUtilizationRates(nint d, out Util u);
    [DllImport("nvml")] static extern int nvmlDeviceGetClockInfo(nint d, int type, out uint mhz);
    [DllImport("nvml")] static extern int nvmlDeviceGetPowerUsage(nint d, out uint mw);
    [DllImport("nvml")] static extern int nvmlDeviceGetPowerManagementLimit(nint d, out uint mw);
    [DllImport("nvml")] static extern int nvmlDeviceGetPowerManagementDefaultLimit(nint d, out uint mw);
    [DllImport("nvml")] static extern int nvmlDeviceGetTemperature(nint d, int sensor, out uint c);
    [DllImport("nvml")] static extern int nvmlDeviceGetMemoryInfo(nint d, out GpuMem m);

    public volatile PcStats? Now; public readonly List<float> CpuHistory = [], GpuHistory = []; public event Action? Changed;
    readonly ManualResetEventSlim on = new(false); readonly AutoResetEvent nudge = new(false); volatile bool stop; Thread? thread;

    public void Start() { on.Set(); if (thread is null) { thread = new Thread(Run) { IsBackground = true, Name = "sensors", Priority = ThreadPriority.BelowNormal }; thread.Start(); } }
    public void Stop() { on.Reset(); nudge.Set(); }
    public void Dispose() { stop = true; on.Set(); nudge.Set(); }

    void Run()
    {
        nint gpu = 0; string gpuName = ""; AnyGpu? any = null; bool nvidia = Environment.GetEnvironmentVariable("AX310_GPU") != "any"; // tests compare the two
        PdhOpenQuery(null, 0, out nint q); nint Counter(string p) => PdhAddEnglishCounter(q, p, 0, out nint c) == 0 ? c : 0;
        static double Read(nint c) => c != 0 && PdhGetFormattedCounterValue(c, 0x200 | 0x8000, 0, out var v) == 0 && v.Status is 0 or 1 ? 0 + v.D : 0;
        nint load = Counter(@"\Processor Information(_Total)\% Processor Utility"), watts = Counter(@"\Energy Meter(RAPL_Package0_PKG)\Power");
        int n = Environment.ProcessorCount; var util = new nint[n]; var perf = new nint[n]; for (int i = 0; i < n; i++) { util[i] = Counter($@"\Processor Information(0,{i})\% Processor Utility"); perf[i] = Counter($@"\Processor Information(0,{i})\% Processor Performance"); }
        double baseGhz = Convert.ToDouble(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0)) / 1000;
        while (!stop)
        {
            on.Wait(); if (stop) break;
            try { if (nvidia && gpu == 0 && nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out gpu) == 0) { var b = new byte[96]; nvmlDeviceGetName(gpu, b, 96); gpuName = System.Text.Encoding.ASCII.GetString(b).TrimEnd('\0').Replace("NVIDIA ", ""); } } catch (DllNotFoundException) { nvidia = false; }
            if (gpu == 0 && (any = AnyGpu.Find(q)) is not null) gpuName = any.Name;
            PdhCollectQueryData(q); nudge.WaitOne(300); // rates need two samples
            var net = Traffic(); long t = Stopwatch.GetTimestamp();
            while (on.IsSet && !stop)
            {
                PdhCollectQueryData(q); var mem = new Mem { Size = Marshal.SizeOf<Mem>() }; GlobalMemoryStatusEx(ref mem);
                var cores = util.Select(c => (float)Math.Clamp(Read(c) / 100, 0, 1)).ToArray(); double ghz = perf.Max(Read) / 100 * baseGhz;
                Util u = default; uint mhz = 0, mw = 0, lim = 0, def = 0, temp = 0; GpuMem vram = default;
                if (gpu != 0) { nvmlDeviceGetUtilizationRates(gpu, out u); nvmlDeviceGetClockInfo(gpu, 0, out mhz); nvmlDeviceGetPowerUsage(gpu, out mw); nvmlDeviceGetPowerManagementLimit(gpu, out lim); nvmlDeviceGetPowerManagementDefaultLimit(gpu, out def); nvmlDeviceGetTemperature(gpu, 0, out temp); nvmlDeviceGetMemoryInfo(gpu, out vram); }
                var x = any?.Read() ?? default;
                var net2 = Traffic(); double dt = Math.Max(.05, Stopwatch.GetElapsedTime(t).TotalSeconds); t = Stopwatch.GetTimestamp(); const double GB = 1 << 30;
                var s = new PcStats(Math.Clamp(Read(load), 0, 100), ghz, Read(watts) / 1000, cores, (mem.Total - mem.Free) / GB, mem.Total / GB, gpu != 0 || any is not null, gpuName, any is null ? u.Gpu : x.Load, any is null ? mhz : x.Mhz, mw / 1000.0, lim / 1000.0, def / 1000.0, any is null ? temp : x.Temp, any is null ? vram.Used / GB : x.MemoryUsed, any?.MemoryTotal ?? vram.Total / GB, Math.Max(0, net2.Item1 - net.Item1) / dt, Math.Max(0, net2.Item2 - net.Item2) / dt, x.PowerShare);
                net = net2; lock (CpuHistory) { Push(CpuHistory, (float)s.CpuLoad); Push(GpuHistory, (float)s.GpuLoad); }
                Now = s; Changed?.Invoke(); nudge.WaitOne(1000);
            }
            // Let go of the graphics driver while nobody is looking.
            if (gpu != 0) { nvmlShutdown(); gpu = 0; } any?.Dispose(); any = null;
        }
        PdhCloseQuery(q);
    }
    static void Push(List<float> h, float v) { h.Add(v); if (h.Count > 60) h.RemoveAt(0); }
    static (long, long) Traffic()
    {
        long d = 0, u = 0;
        foreach (var i in NetworkInterface.GetAllNetworkInterfaces())
            if (i.OperationalStatus == OperationalStatus.Up && i.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211 && i.GetIPProperties().GatewayAddresses.Count > 0) { var s = i.GetIPStatistics(); d += s.BytesReceived; u += s.BytesSent; }
        return (d, u);
    }
}

public static class Power
{
    [DllImport("powrprof")] static extern int PowerGetActiveScheme(nint root, out nint guid);
    [DllImport("powrprof")] static extern int PowerSetActiveScheme(nint root, ref Guid g);
    [DllImport("powrprof")] static extern int PowerEnumerate(nint root, nint scheme, nint sub, int access, int index, out Guid g, ref int size);
    [DllImport("kernel32")] static extern nint LocalFree(nint p);
    [DllImport("user32")] public static extern bool LockWorkStation();
    [DllImport("user32")] static extern nint PostMessage(nint h, int m, nint w, nint l);
    static readonly (string Name, Guid Id)[] known = [("Power saver", new("a1841308-3541-4fab-bc81-f71556f20b4a")), ("Balanced", new("381b4222-f694-41f0-9685-ff5bb260df2e")), ("High performance", new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c"))];

    public static Guid Active { get { if (PowerGetActiveScheme(0, out var p) != 0) return default; var g = Marshal.PtrToStructure<Guid>(p); LocalFree(p); return g; } }
    public static bool SetPlan(Guid g) { int e = PowerSetActiveScheme(0, ref g); if (e != 0) Log.Write($"power plan: error {e}"); return e == 0; }
    /// The standard plans that exist on this PC.
    public static List<(string Name, Guid Id)> Plans()
    {
        var have = new HashSet<Guid>(); for (int i = 0; ; i++) { int n = 16; if (PowerEnumerate(0, 0, 0, 16, i, out var g, ref n) != 0) break; have.Add(g); }
        return known.Where(k => have.Contains(k.Id)).ToList();
    }
    public static void ScreensOff() => PostMessage(0xFFFF, 0x112, 0xF170, 2);
    /// Changing the limit needs admin, so Windows may ask. Never above the card's own default; resets on reboot.
    public static void GpuLimit(int watts, double max)
    {
        if (watts < 100 || watts > max + 1) return;
        try { Process.Start(new ProcessStartInfo("nvidia-smi.exe", $"-pl {watts}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }); } catch (System.ComponentModel.Win32Exception e) { Log.Write("gpu limit: " + e.Message); }
    }
}
