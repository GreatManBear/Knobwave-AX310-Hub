using System.Runtime.InteropServices;
using System.Text;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
namespace Knobwave.Video;

/// Frames arrive as linear scRGB so HDR video is not clipped. This is the curve to ordinary sRGB: exact for ordinary content,
/// with a soft shoulder when the frame has HDR highlights. Used by the graphics card, or by the processor where that cannot.
sealed class ToneCurve
{
    public const float Knee = .6f, Range = 1 - Knee;
    /// How bright ordinary white is, and the brightest the curve makes room for (1: nothing above white).
    public float White { get; private set; } = 1; public float Most { get; private set; } float peak;
    public float Norm => 1 - MathF.Exp(-(Most - Knee) / Range);
    public void SetWhite(float w) { if (w != White) { Reset(); White = w; } }
    public void Reset() => Most = peak = 0;
    /// Takes in the brightest value of a frame, smoothed so scenes do not flicker. True when the curve changed.
    public bool Follow(float brightest)
    {
        float now = Math.Max(1, brightest / White); if (now < 1.05f) now = 1;
        peak = peak == 0 ? now : peak + (now - peak) * .15f; if (peak < 1.03f) peak = 1;
        if (Most != 0 && Math.Abs(peak - Most) <= Most * .04f && (peak != 1 || Most == 1)) return false;
        Most = peak; return true;
    }
}

/// On the processor: a table turns every possible half float into a byte.
sealed unsafe class ToneTable
{
    readonly byte[] lut = new byte[65536]; float white;
    public void Map(ToneCurve curve, nint data, int pitch, byte* dst, int stride, int w0, int h0)
    {
        ushort top = 0;
        for (int y = 0; y < h0; y += 4) { var p = (ushort*)(data + y * pitch); for (int x = 0; x < w0; x += 4) for (int k = 0; k < 3; k++) { ushort v = p[x * 4 + k]; if (v < 0x7C00 && v > top) top = v; } }
        if (curve.Follow((float)BitConverter.UInt16BitsToHalf(top)) || white != curve.White) Build(curve);
        fixed (byte* t = lut)
            for (int y = 0; y < h0; y++)
            {
                var p = (ushort*)(data + y * pitch); byte* d = dst + y * stride;
                for (int x = 0; x < w0; x++, p += 4, d += 4) { d[0] = t[p[2]]; d[1] = t[p[1]]; d[2] = t[p[0]]; d[3] = 255; }
            }
    }
    void Build(ToneCurve c)
    {
        white = c.White; float norm = c.Norm;
        for (int i = 0; i < 0x7C00; i++)
        {
            float v = (float)BitConverter.UInt16BitsToHalf((ushort)i) / white;
            if (c.Most > 1 && v > ToneCurve.Knee) v = ToneCurve.Knee + ToneCurve.Range * (1 - MathF.Exp(-(v - ToneCurve.Knee) / ToneCurve.Range)) / norm;
            v = Math.Min(v, 1); v = v <= .0031308f ? v * 12.92f : 1.055f * MathF.Pow(v, 1 / 2.4f) - .055f;
            lut[i] = (byte)(v * 255 + .5f);
        }
        Array.Fill(lut, (byte)255, 0x7C00, 0x400); Array.Clear(lut, 0x8000, 0x8000); // inf/NaN, negatives
    }
}

/// On the graphics card: only the finished picture comes back, half the size of the original. The brightest value comes with it and sets the next frame's curve.
sealed unsafe class ToneShader : IDisposable
{
    const string Source = """
        Texture2D<float4> from : register(t0); RWTexture2D<unorm float4> to : register(u0); RWTexture2D<uint> top : register(u1);
        cbuffer C : register(b0) { float white, most, norm; int level; uint2 size; }
        [numthreads(8, 8, 1)] void main(uint3 id : SV_DispatchThreadID)
        {
            if (any(id.xy >= size)) return;
            float3 v = max(from.Load(int3(id.xy, level)).rgb, 0);
            if (all(id.xy % 4 == 0)) { float m = max(v.r, max(v.g, v.b)); if (m > white && m < 65505) InterlockedMax(top[uint2(0, 0)], asuint(m)); }
            v /= white; if (most > 1) v = v > .6 ? .6 + .4 * (1 - exp(-(v - .6) / .4)) / norm : v;
            v = min(v, 1); v = v <= .0031308 ? v * 12.92 : 1.055 * pow(v, 1 / 2.4) - .055;
            to[id.xy] = float4(v.bgr, 1);
        }
        """;
    [DllImport("d3dcompiler_47")] static extern int D3DCompile(byte[] source, nint length, string? name, nint defines, nint include, string entry, string target, uint flags1, uint flags2, out nint code, out nint errors);
    static readonly Lazy<byte[]> code = new(() =>
    {
        var s = Encoding.ASCII.GetBytes(Source); int hr = D3DCompile(s, s.Length, null, 0, 0, "main", "cs_5_0", 1 << 15, 0, out nint blob, out nint bad); // the highest optimisation
        if (bad != 0) { using var b = new Blob(bad); if (hr < 0) throw new InvalidOperationException(Encoding.ASCII.GetString(b.AsBytes())); }
        Marshal.ThrowExceptionForHR(hr); using var c = new Blob(blob); return c.AsBytes();
    });
    [StructLayout(LayoutKind.Sequential)] struct Settings { public float White, Most, Norm; public int Level, Width, Height, A, B; }

    readonly ID3D11Device device; readonly ID3D11DeviceContext context; readonly ID3D11ComputeShader shader; readonly ID3D11Buffer settings; readonly ID3D11Texture2D top, topBack; readonly ID3D11UnorderedAccessView topAt;
    ID3D11Texture2D? to, back; ID3D11UnorderedAccessView? toAt; int w, h;
    public ToneShader(ID3D11Device d, ID3D11DeviceContext c)
    {
        device = d; context = c; shader = d.CreateComputeShader(code.Value); settings = d.CreateBuffer(new BufferDescription(32, BindFlags.ConstantBuffer));
        top = Texture(Format.R32_UInt, 1, 1, false); topBack = Texture(Format.R32_UInt, 1, 1, true); topAt = d.CreateUnorderedAccessView(top);
    }
    ID3D11Texture2D Texture(Format f, int width, int height, bool read) => device.CreateTexture2D(new Texture2DDescription(f, (uint)width, (uint)height, 1, 1, read ? BindFlags.None : BindFlags.UnorderedAccess, read ? ResourceUsage.Staging : ResourceUsage.Default, read ? CpuAccessFlags.Read : CpuAccessFlags.None));

    /// Turns one size (mip level) of a picture into BGRA bytes at dst.
    public void Map(ToneCurve curve, ID3D11ShaderResourceView from, int level, int width, int height, byte* dst, int stride)
    {
        if (width != w || height != h) { Free(); to = Texture(Format.R8G8B8A8_UNorm, w = width, h = height, false); back = Texture(Format.R8G8B8A8_UNorm, w, h, true); toAt = device.CreateUnorderedAccessView(to); }
        bool first = curve.Most == 0; Draw(curve, from, level); float brightest = Brightest();
        if (curve.Follow(brightest) && first && curve.Most > 1) { Draw(curve, from, level); } // a window that stands still gets no second frame
        var map = context.Map(back!, 0, MapMode.Read);
        try { for (int y = 0; y < h; y++) Buffer.MemoryCopy((byte*)map.DataPointer + y * (long)map.RowPitch, dst + y * (long)stride, stride, w * 4); } finally { context.Unmap(back!, 0); }
    }
    void Draw(ToneCurve c, ID3D11ShaderResourceView from, int level)
    {
        float most = Math.Max(1, c.Most); context.UpdateSubresource(new Settings { White = c.White, Most = most, Norm = c.Most > 1 ? c.Norm : 1, Level = level, Width = w, Height = h }, settings);
        context.ClearUnorderedAccessView(topAt, new Vortice.Mathematics.Int4(0, 0, 0, 0)); context.CSSetShader(shader); context.CSSetConstantBuffer(0, settings); context.CSSetShaderResource(0, from);
        context.CSSetUnorderedAccessView(0, toAt!); context.CSSetUnorderedAccessView(1, topAt); context.Dispatch((uint)(w + 7) / 8, (uint)(h + 7) / 8, 1);
        context.CSSetUnorderedAccessView(0, null!); context.CSSetShaderResource(0, null!); context.CopyResource(back!, to!); context.CopyResource(topBack, top);
    }
    float Brightest() { var m = context.Map(topBack, 0, MapMode.Read); try { return *(float*)m.DataPointer; } finally { context.Unmap(topBack, 0); } }
    void Free() { toAt?.Dispose(); to?.Dispose(); back?.Dispose(); toAt = null; to = back = null; }
    public void Dispose() { Free(); topAt.Dispose(); top.Dispose(); topBack.Dispose(); settings.Dispose(); shader.Dispose(); }

    /// Loads what the first picture needs, and tells whether the card can do this at all.
    public static ToneShader? Try(ID3D11Device d, ID3D11DeviceContext c)
    {
        if (Off) return null; try { return new(d, c); } catch (Exception e) { Off = true; Log.Write("colours are worked out on the processor: " + e.Message); return null; }
    }
    public static bool Off = Environment.GetEnvironmentVariable("AX310_TONES") == "processor"; // developer aid, to compare the two
}
