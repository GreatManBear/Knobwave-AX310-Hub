using System.Runtime.InteropServices;
namespace Knobwave.Audio;

/// Which output a program plays through: the same setting as Windows' own "Volume mixer" page, and Windows keeps it.
/// The interface is not documented. Its layout is known from EarTrumpet, see NOTICE.md.
static unsafe class Routing
{
    const string Name = "Windows.Media.Internal.AudioPolicyConfig", Head = @"\\?\SWD#MMDEVAPI#", Tail = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}"; const int SetAt = 25, GetAt = 26;
    [DllImport("combase")] static extern int RoGetActivationFactory(nint name, in Guid id, out nint factory);
    [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out nint h);
    [DllImport("combase")] static extern int WindowsDeleteString(nint h); [DllImport("combase")] static extern nint WindowsGetStringRawBuffer(nint h, out int length);
    static nint factory; static bool looked;
    static nint Factory
    {
        get
        {
            if (looked) return factory; looked = true; if (WindowsCreateString(Name, Name.Length, out nint n) != 0) return 0;
            if (RoGetActivationFactory(n, new Guid("ab3d4648-e242-459f-b02f-541c70306324"), out factory) != 0) { factory = 0; Log.Write("audio: this Windows has no output per app"); } _ = WindowsDeleteString(n); return factory;
        }
    }
    /// Null is Windows' default output.
    public static bool Set(uint process, string? device)
    {
        nint f = Factory, h = 0; if (f == 0) return false; string s = Head + device + Tail; if (device is not null && WindowsCreateString(s, s.Length, out h) != 0) return false;
        try { bool ok = true; foreach (int role in new[] { 1, 0 }) ok &= ((delegate* unmanaged[Stdcall]<nint, uint, int, int, nint, int>)(*(nint**)f)[SetAt])(f, process, 0, role, h) >= 0; return ok; } finally { if (h != 0) _ = WindowsDeleteString(h); }
    }
    /// Empty when it follows the default.
    public static string Get(uint process)
    {
        nint f = Factory, h = 0; if (f == 0 || ((delegate* unmanaged[Stdcall]<nint, uint, int, int, nint*, int>)(*(nint**)f)[GetAt])(f, process, 0, 1, &h) < 0 || h == 0) return "";
        try { string s = Marshal.PtrToStringUni(WindowsGetStringRawBuffer(h, out int n), n); return s.StartsWith(Head) && s.EndsWith(Tail) ? s[Head.Length..^Tail.Length] : ""; } finally { _ = WindowsDeleteString(h); }
    }
}
