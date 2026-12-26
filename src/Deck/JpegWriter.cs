using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
namespace Knobwave.Deck;

/// Writes the deck's pages as ordinary baseline JPEGs (4:2:0, or 4:4:4 with colours as sharp as the brightness; the standard Huffman tables), and is quick when little changes: every 8x8 block keeps
/// its compressed form, only squares of 16x16 whose pixels changed are compressed again, and the file is put together from all of them.
/// Only the difference between neighbouring blocks' brightness (DC) depends on what is next to them, so that part is written while putting together.
sealed unsafe class JpegWriter
{
    const int W = 800, H = 480, Across = W / 16, Down = H / 16, Squares = Across * Down, Words = 27; // 63 values of at most 26 bits
    readonly byte[] last = new byte[W * H * 4]; ulong[] bits = []; ushort[] length = []; short[] dc = []; bool full; int per; // blocks in a square: 6, or 12 with full colour
    byte[] file = new byte[256 * 1024], head = [], current = []; int at, used, quality; ulong acc; readonly float[] yScale = new float[64], cScale = new float[64];
    /// How many of the 1500 squares were compressed for the last picture.
    public int Changed { get; private set; }

    static readonly byte[] Zigzag = [0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28, 35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63];
    static readonly byte[] Place = new byte[64]; // where a value goes in that order
    // The example tables of the JPEG standard (annex K), which every encoder and decoder knows.
    static readonly byte[] YQuant = [16, 11, 10, 16, 24, 40, 51, 61, 12, 12, 14, 19, 26, 58, 60, 55, 14, 13, 16, 24, 40, 57, 69, 56, 14, 17, 22, 29, 51, 87, 80, 62, 18, 22, 37, 56, 68, 109, 103, 77, 24, 35, 55, 64, 81, 104, 113, 92, 49, 64, 78, 87, 103, 121, 120, 101, 72, 92, 95, 98, 112, 100, 103, 99];
    static readonly byte[] CQuant = [17, 18, 24, 47, 99, 99, 99, 99, 18, 21, 26, 66, 99, 99, 99, 99, 24, 26, 56, 99, 99, 99, 99, 99, 47, 66, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99, 99];
    sealed class Table
    {
        public readonly byte[] Counts, Values; public readonly uint[] Code = new uint[256]; public readonly byte[] Size = new byte[256];
        public Table(string counts, string values) { Counts = Convert.FromHexString(counts); Values = Convert.FromHexString(values); uint code = 0; int k = 0; for (int n = 1; n <= 16; n++, code <<= 1) for (int i = 0; i < Counts[n - 1]; i++) { Code[Values[k]] = code++; Size[Values[k++]] = (byte)n; } }
    }
    static readonly Table YDc = new("00010501010101010100000000000000", "000102030405060708090A0B"), CDc = new("00030101010101010101010000000000", "000102030405060708090A0B"),
        YAc = new("0002010303020403050504040000017D", "01020300041105122131410613516107227114328191A1082342B1C11552D1F02433627282090A161718191A25262728292A3435363738393A434445464748494A535455565758595A636465666768696A737475767778797A838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE1E2E3E4E5E6E7E8E9EAF1F2F3F4F5F6F7F8F9FA"),
        CAc = new("00020102040403040705040400010277", "000102031104052131061241510761711322328108144291A1B1C109233352F0156272D10A162434E125F11718191A262728292A35363738393A434445464748494A535455565758595A636465666768696A737475767778797A82838485868788898A92939495969798999AA2A3A4A5A6A7A8A9AAB2B3B4B5B6B7B8B9BAC2C3C4C5C6C7C8C9CAD2D3D4D5D6D7D8D9DAE2E3E4E5E6E7E8E9EAF2F3F4F5F6F7F8F9FA");
    static readonly Vector256<float>[] Side = new Vector256<float>[8]; static readonly float[] Wave = new float[64]; // the cosine transform, by columns and by rows
    static JpegWriter()
    {
        for (int i = 0; i < 64; i++) Place[Zigzag[i]] = (byte)i;
        for (int u = 0; u < 8; u++) for (int x = 0; x < 8; x++) Wave[u * 8 + x] = (float)((u == 0 ? Math.Sqrt(.125) : .5) * Math.Cos((2 * x + 1) * u * Math.PI / 16));
        for (int x = 0; x < 8; x++) { int n = x; Side[x] = Vector256.Create([.. Enumerable.Range(0, 8).Select(u => Wave[u * 8 + n])]); }
    }

    void Start(int q, bool sharp)
    {
        quality = q; full = sharp; int n6 = sharp ? 12 : 6; if (n6 != per) { per = n6; bits = new ulong[Squares * per * Words]; length = new ushort[Squares * per]; dc = new short[Squares * per]; }
        var o = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, 0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 0, 0, 1, 0, 1, 0, 0 }; int s = q < 50 ? 5000 / q : 200 - 2 * q;
        void Quant(byte id, byte[] table, float[] scale) { o.AddRange([0xFF, 0xDB, 0, 67, id]); foreach (var n in Zigzag) { int v = Math.Clamp((table[n] * s + 50) / 100, 1, 255); scale[n] = 1f / v; o.Add((byte)v); } }
        void Codes(byte id, Table t) { int n = 19 + t.Values.Length; o.AddRange([0xFF, 0xC4, (byte)(n >> 8), (byte)n, id]); o.AddRange(t.Counts); o.AddRange(t.Values); }
        Quant(0, YQuant, yScale); Quant(1, CQuant, cScale); o.AddRange([0xFF, 0xC0, 0, 17, 8, H >> 8, H & 255, W >> 8, W & 255, 3, 1, (byte)(sharp ? 0x11 : 0x22), 0, 2, 0x11, 1, 3, 0x11, 1]);
        Codes(0x00, YDc); Codes(0x10, YAc); Codes(0x01, CDc); Codes(0x11, CAc); o.AddRange([0xFF, 0xDA, 0, 12, 3, 1, 0, 2, 0x11, 3, 0x11, 0, 63, 0]); head = [.. o]; head.CopyTo(file, 0);
    }

    /// The JPEG of an 800x480 BGRA picture. The same array comes back while nothing changed.
    public byte[] Write(byte* pixels, int stride, int q, bool sharp = false)
    {
        bool all = q != quality || sharp != full; if (all) Start(q, sharp); Changed = 0;
        fixed (byte* old = last) for (int y = 0, n = 0; y < Down; y++) for (int x = 0; x < Across; x++, n++)
        {
            byte* from = pixels + y * 16 * stride + x * 64, to = old + y * 16 * W * 4 + x * 64; if (!all && Same(from, stride, to)) continue;
            for (int r = 0; r < 16; r++) Vector512.Load(from + r * stride).Store(to + r * W * 4); Square(to, n * per); Changed++;
        }
        if (Changed > 0) Join(); return current;
    }
    static bool Same(byte* a, int stride, byte* b)
    {
        for (int r = 0; r < 16; r += 4) { var d = Vector512<byte>.Zero; for (int k = 0; k < 4; k++, a += stride, b += W * 4) d |= Vector512.Load(a) ^ Vector512.Load(b); if (d != Vector512<byte>.Zero) return false; }
        return true;
    }

    /// Compresses one square: four blocks of brightness, and the two colours at half size.
    void Square(byte* p, int block)
    {
        float* y = stackalloc float[256], u = stackalloc float[256], v = stackalloc float[256], half = stackalloc float[64]; var low = Vector256.Create(255);
        for (int r = 0; r < 16; r++, p += W * 4) for (int x = 0; x < 16; x += 8)
        {
            var c = Vector256.Load((int*)(p + x * 4)); var blue = Vector256.ConvertToSingle(c & low); var green = Vector256.ConvertToSingle((c >>> 8) & low); var red = Vector256.ConvertToSingle((c >>> 16) & low); int i = r * 16 + x;
            (red * .299f + green * .587f + blue * .114f - Vector256.Create(128f)).Store(y + i); (blue * .5f - red * .168736f - green * .331264f).Store(u + i); (red * .5f - green * .418688f - blue * .081312f).Store(v + i);
        }
        if (full)
        {
            for (int i = 0; i < 4; i++, block += 3) { int from = i / 2 * 128 + i % 2 * 8; Block(y + from, 16, block, yScale, YAc); Block(u + from, 16, block + 1, cScale, CAc); Block(v + from, 16, block + 2, cScale, CAc); }
            return;
        }
        Block(y, 16, block, yScale, YAc); Block(y + 8, 16, block + 1, yScale, YAc); Block(y + 128, 16, block + 2, yScale, YAc); Block(y + 136, 16, block + 3, yScale, YAc);
        Half(u, half); Block(half, 8, block + 4, cScale, CAc); Half(v, half); Block(half, 8, block + 5, cScale, CAc);
    }
    static void Half(float* s, float* to) { for (int r = 0; r < 8; r++, s += 32) for (int x = 0; x < 8; x++) *to++ = (s[x * 2] + s[x * 2 + 1] + s[x * 2 + 16] + s[x * 2 + 17]) * .25f; }

    void Block(float* s, int step, int block, float[] scale, Table table)
    {
        float* half = stackalloc float[64]; int* q = stackalloc int[64]; ulong some = 0;
        fixed (float* wave = Wave, by = scale)
        {
            Vector256<float> r0 = Vector256.Load(s), r1 = Vector256.Load(s + step), r2 = Vector256.Load(s + step * 2), r3 = Vector256.Load(s + step * 3), r4 = Vector256.Load(s + step * 4), r5 = Vector256.Load(s + step * 5), r6 = Vector256.Load(s + step * 6), r7 = Vector256.Load(s + step * 7);
            for (int u = 0; u < 8; u++) { float* w = wave + u * 8; (r0 * w[0] + r1 * w[1] + r2 * w[2] + r3 * w[3] + r4 * w[4] + r5 * w[5] + r6 * w[6] + r7 * w[7]).Store(half + u * 8); }
            ref var c = ref MemoryMarshal.GetArrayDataReference(Side); var most = Vector256.Create(1023f); var middle = Vector256.Create(.5f); var sign = Vector256.Create(-0f);
            for (int u = 0; u < 8; u++)
            {
                float* h = half + u * 8; var sum = c * h[0]; for (int x = 1; x < 8; x++) sum += System.Runtime.CompilerServices.Unsafe.Add(ref c, x) * h[x];
                sum *= Vector256.Load(by + u * 8); sum = Vector256.Max(-most, Vector256.Min(most, sum)); var n = Vector256.ConvertToInt32(sum + (middle | sum & sign)); // cut off after adding a half: rounded
                n.Store(q + u * 8); some |= (ulong)(~Vector256.Equals(n, Vector256<int>.Zero).ExtractMostSignificantBits() & 255) << (u * 8);
            }
        }
        dc[block] = (short)q[0]; some &= ~1ul; ulong order = 0; for (; some != 0; some &= some - 1) order |= 1ul << Place[BitOperations.TrailingZeroCount(some)];
        fixed (ulong* start = &bits[block * Words])
        {
            ulong* to = start; ulong now = 0; int full = 0, word = 0, before = 0;
            void Put(ulong code, int n) { int room = 64 - full; if (n < room) { now |= code << (room - n); full += n; } else { to[word++] = now | code >> (n - room); full = n - room; now = full == 0 ? 0 : code << (64 - full); } }
            for (; order != 0; order &= order - 1)
            {
                int k = BitOperations.TrailingZeroCount(order), zeros = k - before - 1, value = q[Zigzag[k]]; before = k; for (; zeros > 15; zeros -= 16) Put(table.Code[0xF0], table.Size[0xF0]);
                int size = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(value)), symbol = zeros << 4 | size; Put((ulong)table.Code[symbol] << size | (uint)(value < 0 ? value - 1 : value) & (1u << size) - 1, table.Size[symbol] + size);
            }
            if (before < 63) Put(table.Code[0], table.Size[0]); to[word] = now; length[block] = (ushort)(word * 64 + full);
        }
    }

    // ---- putting the file together
    void Join()
    {
        at = head.Length; used = 0; acc = 0; int y = 0, u = 0, v = 0;
        fixed (ulong* all = bits) if (full) // the file goes by rows of 8 lines, a square has two of them
        {
            for (int row = 0; row < Down * 2; row++) for (int x = 0; x < Across * 2; x++)
            {
                if (file.Length - at < 6 * Words * 16 + 64) Array.Resize(ref file, file.Length * 2);
                int b = (row / 2 * Across + x / 2) * 12 + (row % 2 * 2 + x % 2) * 3; Add(all, b, ref y, YDc); Add(all, b + 1, ref u, CDc); Add(all, b + 2, ref v, CDc);
            }
        }
        else for (int b = 0; b < Squares * 6; b += 6)
        {
            if (file.Length - at < 6 * Words * 16 + 64) Array.Resize(ref file, file.Length * 2);
            for (int i = 0; i < 4; i++) Add(all, b + i, ref y, YDc); Add(all, b + 4, ref u, CDc); Add(all, b + 5, ref v, CDc);
        }
        if (used > 0) { acc |= ulong.MaxValue >> used; int n = (used + 7) / 8; for (int i = 0; i < n; i++) One((byte)(acc >> 56 - i * 8)); }
        file[at++] = 0xFF; file[at++] = 0xD9; current = file.AsSpan(0, at).ToArray();
    }
    void Add(ulong* all, int block, ref int before, Table table)
    {
        int value = dc[block] - before; before = dc[block]; int size = 32 - BitOperations.LeadingZeroCount((uint)Math.Abs(value)), n = table.Size[size] + size;
        Out(((ulong)table.Code[size] << size | (uint)(value < 0 ? value - 1 : value) & (1u << size) - 1) << 64 - n, n); ulong* w = all + block * Words; for (n = length[block]; n > 0; n -= 64) Out(*w++, Math.Min(n, 64));
    }
    /// n bits, from the top of v.
    void Out(ulong v, int n)
    {
        acc |= v >> used; if (used + n < 64) { used += n; return; }
        ulong inv = ~acc; if (((inv - 0x0101010101010101) & ~inv & 0x8080808080808080) == 0) { BinaryPrimitives.WriteUInt64BigEndian(file.AsSpan(at), acc); at += 8; } else for (int i = 56; i >= 0; i -= 8) One((byte)(acc >> i));
        acc = used == 0 ? 0 : v << 64 - used; used += n - 64;
    }
    void One(byte b) { file[at++] = b; if (b == 0xFF) file[at++] = 0; } // FF means something else in a JPEG, so it is followed by 0
}
