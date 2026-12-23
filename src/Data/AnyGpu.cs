using System.Runtime.InteropServices;
using Vortice.DXGI;
namespace AX310Hub.Data;

/// Readings for graphics cards of any make (AMD, Intel, NVIDIA) from Windows itself, the way Task Manager gets them.
/// Used when NVIDIA's own library is not there. Drivers that do not report a value leave it at zero.
sealed class AnyGpu : IDisposable
{
    [DllImport("gdi32")] static extern int D3DKMTOpenAdapterFromLuid(ref OpenLuid a);
    [DllImport("gdi32")] static extern int D3DKMTQueryAdapterInfo(ref Query q);
    [DllImport("gdi32")] static extern int D3DKMTCloseAdapter(ref uint adapter);
    [StructLayout(LayoutKind.Sequential)] struct OpenLuid { public uint Low; public int High; public uint Adapter; }
    [StructLayout(LayoutKind.Sequential)] struct Query { public uint Adapter; public int Type; public nint Data; public int Size; }
    [StructLayout(LayoutKind.Sequential)] struct NodePerf { public uint Node, Physical; public ulong Hz, MaxHz, MaxHzOc; public uint Volt, VoltMax, VoltMaxOc; public ulong Latency; }
    [StructLayout(LayoutKind.Sequential)] struct CardPerf { public uint Physical; public ulong MemHz, MaxMemHz, MaxMemHzOc, MemBandwidth, PcieBandwidth; public uint Fan, Power, Temperature; public byte Override; }
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhAddEnglishCounter(nint q, string path, nint user, out nint c);
    [DllImport("pdh")] static extern int PdhRemoveCounter(nint c);
    [DllImport("pdh", CharSet = CharSet.Unicode)] static extern int PdhGetFormattedCounterArray(nint c, int fmt, ref int size, out int count, nint items);

    public readonly string Name; public readonly double MemoryTotal; uint adapter; readonly nint load, memory; nint buffer; int room;

    AnyGpu(string name, double total, uint adapter, nint load, nint memory) { Name = name; MemoryTotal = total; this.adapter = adapter; this.load = load; this.memory = memory; }

    /// The card with the most memory of its own, or null.
    public static AnyGpu? Find(nint query)
    {
        try
        {
            using var f = DXGI.CreateDXGIFactory1<IDXGIFactory1>(); (string Name, ulong Memory, uint Low, int High)? best = null;
            for (uint i = 0; f.EnumAdapters1(i, out var a).Success; i++) using (a)
                { var d = a.Description1; if (!d.Flags.HasFlag(AdapterFlags.Software) && (best is null || (ulong)d.DedicatedVideoMemory > best.Value.Memory)) best = (d.Description, (ulong)d.DedicatedVideoMemory, d.Luid.LowPart, d.Luid.HighPart); }
            if (best is not { } b) return null;
            var o = new OpenLuid { Low = b.Low, High = b.High }; if (D3DKMTOpenAdapterFromLuid(ref o) != 0) return null;
            string id = $"luid_0x{b.High:X8}_0x{b.Low:X8}"; nint Add(string p) => PdhAddEnglishCounter(query, p, 0, out nint c) == 0 ? c : 0;
            return new(b.Name.Replace("(TM)", "").Replace("(R)", "").Replace("NVIDIA ", "").Replace("AMD ", "").Trim(), b.Memory / (double)(1 << 30), o.Adapter, Add($@"\GPU Engine(*{id}*engtype_3D)\Utilization Percentage"), Add($@"\GPU Adapter Memory({id}*)\Dedicated Usage"));
        }
        catch (Exception e) when (e is SharpGen.Runtime.SharpGenException or DllNotFoundException or EntryPointNotFoundException) { Log.Write("graphics card: " + e.Message); return null; }
    }
    unsafe T Ask<T>(int type, T ask) where T : unmanaged { var q = new Query { Adapter = adapter, Type = type, Data = (nint)(&ask), Size = sizeof(T) }; return D3DKMTQueryAdapterInfo(ref q) == 0 ? ask : default; }
    /// One value per process and engine; together they are what Task Manager shows.
    unsafe double Sum(nint counter)
    {
        if (counter == 0) return 0; int size = room; int e = PdhGetFormattedCounterArray(counter, 0x200 | 0x8000, ref size, out int n, buffer);
        if (e == unchecked((int)0x800007D2)) { buffer = Marshal.ReAllocHGlobal(buffer, room = size + 4096); size = room; e = PdhGetFormattedCounterArray(counter, 0x200 | 0x8000, ref size, out n, buffer); }
        if (e != 0) return 0; double sum = 0; byte* p = (byte*)buffer; for (int i = 0; i < n; i++, p += 24) if (*(int*)(p + 8) is 0 or 1) sum += *(double*)(p + 16); return sum;
    }
    /// Power is a share of the card's limit: Windows is not told the watts.
    public (double Load, double Mhz, double Temp, double PowerShare, double MemoryUsed) Read()
    {
        var node = Ask(61, new NodePerf()); var card = Ask(62, new CardPerf());
        return (Math.Clamp(Sum(load), 0, 100), node.Hz / 1e6, card.Temperature / 10.0, card.Power / 10.0, Sum(memory) / (1 << 30));
    }
    public void Dispose() { if (adapter != 0) D3DKMTCloseAdapter(ref adapter); adapter = 0; if (load != 0) PdhRemoveCounter(load); if (memory != 0) PdhRemoveCounter(memory); Marshal.FreeHGlobal(buffer); buffer = 0; room = 0; }
}
