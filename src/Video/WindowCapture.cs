using System.Runtime.InteropServices;
using SkiaSharp;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;
namespace Knobwave.Video;

/// Captures one window with Windows.Graphics.Capture, shrinking on the GPU before reading back.
/// Works while the window is covered, not while it is minimised.
public sealed class WindowCapture : IDisposable
{
    [ComImport, Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDxgiAccess { nint GetInterface([In] ref Guid iid); }
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);

    readonly ID3D11Device device; readonly ID3D11DeviceContext context; readonly IDirect3DDevice winrt;
    readonly Direct3D11CaptureFramePool pool; readonly GraphicsCaptureSession session; readonly GraphicsCaptureItem item;
    readonly object gate = new();
    Windows.Graphics.SizeInt32 size; ID3D11Texture2D? mip, staging; ID3D11ShaderResourceView? view; int level, outW, outH;
    SKBitmap? latest; bool disposed;
    public volatile int FrameId; public volatile bool Closed;
    public nint Window { get; }

    readonly Action onFrame;
    /// Loads what the first capture needs, so opening the first camera or video does not hold up the page.
    public static void Warm()
    {
        try { D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null!, out ID3D11Device? d, out ID3D11DeviceContext? c); c?.Dispose(); d?.Dispose(); _ = GraphicsCaptureSession.IsSupported(); foreach (var m in typeof(WindowCapture).GetMethods(System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)) System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle); }
        catch (Exception e) { Log.Write("capture: " + e.Message); }
    }

    public WindowCapture(nint hwnd, Action onFrame)
    {
        Window = hwnd; this.onFrame = onFrame;
        D3D11.D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, null!, out device!, out context!).CheckError();
        using (var dxgi = device.QueryInterface<IDXGIDevice>())
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out var abi));
            winrt = MarshalInterface<IDirect3DDevice>.FromAbi(abi); Marshal.Release(abi);
        }
        item = GraphicsCaptureItem.TryCreateFromWindowId(new Windows.UI.WindowId((ulong)hwnd)) ?? throw new InvalidOperationException("this window cannot be captured");
        item.Closed += (_, _) => { Closed = true; onFrame(); };
        size = item.Size;
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrt, DirectXPixelFormat.R16G16B16A16Float, 2, size);
        pool.FrameArrived += OnFrame;
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = false;
        try { session.IsBorderRequired = false; } catch { }
        // The deck shows about 30 fps, so do not make the GPU copy 240.
        if (Windows.Foundation.Metadata.ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "MinUpdateInterval"))
            session.MinUpdateInterval = TimeSpan.FromMilliseconds(28);
        session.StartCapture();
    }

    void OnFrame(Direct3D11CaptureFramePool p, object _)
    {
        lock (gate)
        {
            if (disposed) return;
            try
            {
                using var frame = p.TryGetNextFrame(); if (frame is null) return;
                var c = frame.ContentSize;
                if (c.Width != size.Width || c.Height != size.Height)
                {
                    if (c.Width < 1 || c.Height < 1) return;
                    size = c; FreeTextures(); p.Recreate(winrt, DirectXPixelFormat.R16G16B16A16Float, 2, size); return;
                }
                var iid = typeof(ID3D11Texture2D).GUID;
                using var source = new ID3D11Texture2D(frame.Surface.As<IDxgiAccess>().GetInterface(ref iid));
                if (mip is null) CreateTextures();
                context.CopySubresourceRegion(mip!, 0, 0, 0, 0, source, 0, new Vortice.Mathematics.Box(0, 0, 0, size.Width, size.Height, 1));
                if (level > 0) context.GenerateMips(view!);
                context.CopySubresourceRegion(staging!, 0, 0, 0, 0, mip!, (uint)level);
                var map = context.Map(staging!, 0, MapMode.Read);
                try
                {
                    if (latest is null || latest.Width != outW || latest.Height != outH) { latest?.Dispose(); latest = new SKBitmap(outW, outH, SKColorType.Bgra8888, SKAlphaType.Opaque); }
                    ToneMap(map.DataPointer, (int)map.RowPitch, latest);
                    latest.NotifyPixelsChanged();
                }
                finally { context.Unmap(staging!, 0); }
                FrameId++; onFrame();
            }
            catch (Exception e) { Log.Write("capture: " + e.Message); Closed = true; }
        }
    }

    /// Frames arrive as linear scRGB so HDR video is not clipped. A per-channel table turns every possible half
    /// float into an sRGB byte: exact for ordinary content, with a soft shoulder when the frame has HDR highlights.
    unsafe void ToneMap(nint data, int pitch, SKBitmap target)
    {
        if (Environment.TickCount64 - whiteAt > 3000) { whiteAt = Environment.TickCount64; float w = SdrWhite.For(Window); if (w != white) { white = w; lutPeak = 0; } }
        ushort top = 0; int w0 = outW, h0 = outH;
        for (int y = 0; y < h0; y += 4) { var p = (ushort*)(data + y * pitch); for (int x = 0; x < w0; x += 4) for (int k = 0; k < 3; k++) { ushort v = p[x * 4 + k]; if (v < 0x7C00 && v > top) top = v; } }
        float now = Math.Max(1, (float)BitConverter.UInt16BitsToHalf(top) / white); if (now < 1.05f) now = 1;
        peak = peak == 0 ? now : peak + (now - peak) * .15f; if (peak < 1.03f) peak = 1; // smoothed, so scenes do not flicker
        if (lutPeak == 0 || Math.Abs(peak - lutPeak) > lutPeak * .04f || (peak == 1 && lutPeak != 1)) BuildLut(peak);
        byte* dst = (byte*)target.GetPixels(); int stride = target.RowBytes;
        fixed (byte* t = lut)
            for (int y = 0; y < h0; y++)
            {
                var p = (ushort*)(data + y * pitch); byte* d = dst + y * stride;
                for (int x = 0; x < w0; x++, p += 4, d += 4) { d[0] = t[p[2]]; d[1] = t[p[1]]; d[2] = t[p[0]]; d[3] = 255; }
            }
    }
    readonly byte[] lut = new byte[65536]; float peak, lutPeak, white = 1; long whiteAt = -10000;
    void BuildLut(float max)
    {
        lutPeak = max; const float knee = .6f; float range = 1 - knee, norm = 1 - MathF.Exp(-(max - knee) / range);
        for (int i = 0; i < 0x7C00; i++)
        {
            float v = (float)BitConverter.UInt16BitsToHalf((ushort)i) / white;
            if (max > 1 && v > knee) v = knee + range * (1 - MathF.Exp(-(v - knee) / range)) / norm;
            v = Math.Min(v, 1); v = v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f;
            lut[i] = (byte)(v * 255 + .5f);
        }
        Array.Fill(lut, (byte)255, 0x7C00, 0x400); Array.Clear(lut, 0x8000, 0x8000); // inf/NaN, negatives
    }

    void CreateTextures()
    {
        level = 0; outW = size.Width; outH = size.Height;
        while (outW / 2 >= 800 || outH / 2 >= 480) { outW = Math.Max(1, outW / 2); outH = Math.Max(1, outH / 2); level++; }
        mip = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)size.Width, (uint)size.Height, 1, (uint)level + 1, BindFlags.ShaderResource | BindFlags.RenderTarget, miscFlags: ResourceOptionFlags.GenerateMips));
        view = device.CreateShaderResourceView(mip);
        staging = device.CreateTexture2D(new Texture2DDescription(Format.R16G16B16A16_Float, (uint)outW, (uint)outH, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
    }
    void FreeTextures() { view?.Dispose(); mip?.Dispose(); staging?.Dispose(); view = null; mip = staging = null; }

    public void Draw(SKCanvas canvas, bool fill)
    {
        lock (gate)
        {
            if (latest is null) return;
            float sx = 800f / latest.Width, sy = 480f / latest.Height, k = fill ? Math.Max(sx, sy) : Math.Min(sx, sy);
            float w = latest.Width * k, h = latest.Height * k;
            using var img = SKImage.FromPixels(latest.Info, latest.GetPixels(), latest.RowBytes);
            canvas.DrawImage(img, SKRect.Create((800 - w) / 2, (480 - h) / 2, w, h), new SKSamplingOptions(SKFilterMode.Linear));
        }
    }

    public void Dispose()
    {
        lock (gate) { if (disposed) return; disposed = true; }
        pool.FrameArrived -= OnFrame; session.Dispose(); pool.Dispose();
        lock (gate) { FreeTextures(); latest?.Dispose(); latest = null; context.Dispose(); device.Dispose(); }
    }
}

/// How bright Windows shows ordinary white on the window's monitor, in scRGB units (1 on an SDR monitor).
static class SdrWhite
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MonitorInfo { public int Size; public Rect A, B; public int Flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct Header { public int Type, Size; public long Adapter; public uint Id; }
    [StructLayout(LayoutKind.Sequential, Pack = 4, CharSet = CharSet.Unicode)] struct SourceName { public Header H; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct White { public Header H; public uint Level; }
    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PathInfo { public long SrcAdapter; public uint SrcId, SrcMode, SrcStatus; public long DstAdapter; public uint DstId; public unsafe fixed uint Rest[10]; }
    [DllImport("user32")] static extern nint MonitorFromWindow(nint h, int f);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(nint m, ref MonitorInfo i);
    [DllImport("user32")] static extern int GetDisplayConfigBufferSizes(int f, out int paths, out int modes);
    [DllImport("user32")] static extern int QueryDisplayConfig(int f, ref int paths, [Out] PathInfo[] p, ref int modes, [Out] byte[] m, nint x);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(ref SourceName s);
    [DllImport("user32")] static extern int DisplayConfigGetDeviceInfo(ref White s);

    public static float For(nint window)
    {
        try
        {
            var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() }; if (!GetMonitorInfo(MonitorFromWindow(window, 2), ref mi)) return 1;
            if (GetDisplayConfigBufferSizes(2, out int np, out int nm) != 0) return 1;
            var paths = new PathInfo[np]; var modes = new byte[nm * 64]; if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, 0) != 0) return 1;
            foreach (var p in paths.AsSpan(0, np))
            {
                var n = new SourceName { H = new Header { Type = 1, Size = Marshal.SizeOf<SourceName>(), Adapter = p.SrcAdapter, Id = p.SrcId } };
                if (DisplayConfigGetDeviceInfo(ref n) != 0 || n.Device != mi.Device) continue;
                var w = new White { H = new Header { Type = 11, Size = Marshal.SizeOf<White>(), Adapter = p.DstAdapter, Id = p.DstId } };
                return DisplayConfigGetDeviceInfo(ref w) == 0 && w.Level >= 1000 ? w.Level / 1000f : 1;
            }
        }
        catch (Exception e) { Log.Write("sdr white: " + e.Message); }
        return 1;
    }
}
