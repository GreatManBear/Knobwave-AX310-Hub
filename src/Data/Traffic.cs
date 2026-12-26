using System.Collections.Concurrent;
using System.Net.Sockets;
namespace Knobwave.Data;

/// How much the app sends and receives, as one line in the log: after two minutes, then every hour. So it stays easy to see
/// that nothing asks too often. Videos and websites on the deck are the browser's, not counted here.
static class Traffic
{
    static readonly ConcurrentDictionary<string, long[]> all = new(); static long since = Environment.TickCount64;
    public static void Add(string what, long bytes, int times = 1) { var c = all.GetOrAdd(what, _ => new long[2]); Interlocked.Add(ref c[0], bytes); Interlocked.Add(ref c[1], times); }
    /// Bytes and times so far.
    public static (long Bytes, long Times) Of(string what) => all.TryGetValue(what, out var c) ? (Interlocked.Read(ref c[0]), Interlocked.Read(ref c[1])) : default;
    public static string Take()
    {
        long now = Environment.TickCount64; double min = Math.Max(1, now - since) / 60000.0; since = now; var parts = new List<string>();
        foreach (var (k, c) in all.OrderBy(x => x.Key)) if ((Interlocked.Exchange(ref c[0], 0), Interlocked.Exchange(ref c[1], 0)) is var (b, n) && (b > 0 || n > 0)) parts.Add($"{k} {b / 1000.0:0.#} KB in {n}"); return $"traffic in {min:0} min: {(parts.Count == 0 ? "none" : string.Join(", ", parts))}";
    }
    public static async Task Tell(CancellationToken ct) { try { await Task.Delay(120_000, ct); while (true) { Log.Write(Take()); await Task.Delay(3_600_000, ct); } } catch (OperationCanceledException) { } }

    /// Counts what really goes over the line, compressed and with everything around it.
    public static async ValueTask<Stream> Connect(SocketsHttpConnectionContext c, CancellationToken ct)
    {
        var s = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true }; try { await s.ConnectAsync(c.DnsEndPoint, ct); return new Counted(new NetworkStream(s, true)); } catch { s.Dispose(); throw; }
    }
    sealed class Counted(Stream on) : Stream
    {
        static int Told(int n) { Add("internet", n, 0); return n; }
        public override async ValueTask<int> ReadAsync(Memory<byte> b, CancellationToken ct = default) => Told(await on.ReadAsync(b, ct)); public override async Task<int> ReadAsync(byte[] b, int o, int n, CancellationToken ct) => Told(await on.ReadAsync(b.AsMemory(o, n), ct)); public override int Read(byte[] b, int o, int n) => Told(on.Read(b, o, n));
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> b, CancellationToken ct = default) { Told(b.Length); return on.WriteAsync(b, ct); } public override Task WriteAsync(byte[] b, int o, int n, CancellationToken ct) { Told(n); return on.WriteAsync(b, o, n, ct); } public override void Write(byte[] b, int o, int n) { Told(n); on.Write(b, o, n); }
        public override void Flush() => on.Flush(); public override Task FlushAsync(CancellationToken ct) => on.FlushAsync(ct); public override bool CanRead => true; public override bool CanWrite => true; public override bool CanSeek => false; public override long Length => throw new NotSupportedException(); public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override long Seek(long o, SeekOrigin w) => throw new NotSupportedException(); public override void SetLength(long v) => throw new NotSupportedException(); protected override void Dispose(bool d) { if (d) on.Dispose(); base.Dispose(d); }
    }
}
