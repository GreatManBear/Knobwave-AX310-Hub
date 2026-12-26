// Reads the flash of an AX310 into a file and writes nothing to the deck. Close Knobwave first.
// Usage: dotnet run -- <new file> [an image to try it on instead of a deck]
using System.Diagnostics; using HidSharp;
const int Page = 256, Part = 60; string file = args[0]; string? fake = args.Length > 1 ? args[1] : null;
if (File.Exists(file)) { Console.WriteLine("file exists, nothing done"); return 5; }
HidStream? s = null; byte[] image = fake is null ? [] : File.ReadAllBytes(fake), held = new byte[Page]; int asked = 0;
if (fake is null)
{
    var d = DeviceList.Local.GetHidDevices(0x07CA, 0x1310).FirstOrDefault(); if (d is null || !d.TryOpen(out s)) { Console.WriteLine("no deck"); return 2; }
    s.ReadTimeout = s.WriteTimeout = 1000;
}
// The only two orders this program can form: 82 25 (a flash page into the deck's memory) and 82 21 (that memory to the PC).
byte[] Ask(bool load, byte a, byte b)
{
    if (!load && (b == 0 || b > Part || a + b > Page)) throw new ArgumentException("outside the page");
    var o = new byte[65]; o[1] = 0x82; o[2] = load ? (byte)0x25 : (byte)0x21; o[3] = a; o[4] = b;
    for (int go = 0; go < 5; go++)
    {
        var r = new byte[65];
        if (s is null)
        {   // the made-up deck: every 997th answer is wrong
            if (++asked % 997 == 0) r[1] = 0xFF;
            else
            {
                o.AsSpan(1, 4).CopyTo(r.AsSpan(1));
                if (load) { Array.Fill(held, (byte)0xFF); int at = (a << 8 | b) * Page % 0x400000; if (at < image.Length) image.AsSpan(at, Math.Min(Page, image.Length - at)).CopyTo(held); }
                else held.AsSpan(a, b).CopyTo(r.AsSpan(5));
            }
        }
        else { s.SetFeature(o); s.GetFeature(r); }
        if (r.AsSpan(1, 4).SequenceEqual(o.AsSpan(1, 4))) return r; Thread.Sleep(20);
    }
    throw new IOException($"no matching answer for {o[2]:x2} {a:x2} {b:x2}");
}
byte[] Read(int page)
{
    Ask(true, (byte)(page >> 8), (byte)page); var p = new byte[Page];
    for (int at = 0; at < Page; at += Part) { int n = Math.Min(Part, Page - at); Ask(false, (byte)at, (byte)n).AsSpan(5, n).CopyTo(p.AsSpan(at)); }
    return p;
}
uint U(byte[] p, int i) => BitConverter.ToUInt32(p, i * 4);
try
{
    var table = Read(0xFC); Console.WriteLine("table: " + string.Join(' ', Enumerable.Range(0, 28).Select(i => U(table, i).ToString("x8"))));
    if (U(table, 0) != 0xAA554257 || U(table, 3) != 0x63594257) { Console.WriteLine("this is not the image table that was expected; stopped"); return 3; }
    int size = Read(0x40FC).AsSpan().SequenceEqual(table) && Read(0x4000).AsSpan().SequenceEqual(Read(0)) ? 0x400000 : 0x800000; Console.WriteLine($"flash {size >> 20} MB");
    var all = new byte[size]; var t = Stopwatch.StartNew(); int pages = size / Page;
    for (int p = 0; p < pages; p++)
    {
        Read(p).CopyTo(all, p * Page); if (p == 200) Console.WriteLine($"{t.Elapsed.TotalMilliseconds / 200:0.0} ms a page, about {t.Elapsed.TotalSeconds / 200 * pages / 60:0.0} minutes");
        if (t.Elapsed.TotalMinutes > 9) { Console.WriteLine($"too slow, stopped at page {p:x}"); File.WriteAllBytes(file + ".part", all[..(p * Page)]); return 4; }
    }
    File.WriteAllBytes(file, all); Console.WriteLine($"done in {t.Elapsed.TotalSeconds:0} s, sha256 {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(all))[..16]}"); return 0;
}
catch (Exception e) { Console.WriteLine("stopped: " + e.Message); return 1; }
finally { s?.Dispose(); }
