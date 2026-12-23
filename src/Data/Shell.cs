using System.Runtime.InteropServices;
using SkiaSharp;
namespace Knobwave.Data;

/// The programs in the Start menu, store apps included, and the icon of any program, shortcut or file.
public static class Shell
{
    public sealed record App(string Name, string Do);
    public const string Folder = @"shell:AppsFolder\";
    static Task<List<App>>? apps;
    /// Read once, when something first needs it.
    public static Task<List<App>> Apps => apps ??= Sta(() =>
    {
        dynamic items = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!).NameSpace("shell:AppsFolder").Items(); var l = new List<App>();
        foreach (dynamic i in items) { string name = i.Name, path = i.Path; if (!path.Contains("://") && !name.StartsWith("Uninstall", StringComparison.OrdinalIgnoreCase)) l.Add(new(name, Folder + path)); }
        return l.DistinctBy(a => a.Name).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });
    /// What is pinned to the taskbar, as a first set of tiles.
    public static async Task<List<App>> Pinned()
    {
        string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"); if (!Directory.Exists(dir)) return [];
        var all = await Apps; return [.. Directory.GetFiles(dir, "*.lnk").OrderBy(File.GetCreationTime).Select(f => all.FirstOrDefault(a => a.Name.Equals(Path.GetFileNameWithoutExtension(f), StringComparison.OrdinalIgnoreCase))).OfType<App>()];
    }
    static Task<T> Sta<T>(Func<T> f)
    {
        var t = new TaskCompletionSource<T>(); var th = new Thread(() => { try { t.SetResult(f()); } catch (Exception e) { Log.Write("apps: " + e.Message); t.SetException(e); } }) { IsBackground = true, Name = "apps" }; th.SetApartmentState(ApartmentState.STA); th.Start(); return t.Task;
    }

    static readonly Dictionary<string, SKImage?> icons = []; static readonly System.Collections.Concurrent.BlockingCollection<(string, Action)> wanted = []; static Thread? painter;
    /// Null until it has been read; `ready` is called then.
    public static SKImage? Icon(string path, Action ready)
    {
        lock (icons)
        {
            if (icons.TryGetValue(path, out var i)) return i; icons[path] = null;
            if (painter is null) { painter = new Thread(Paint) { IsBackground = true, Name = "icons", Priority = ThreadPriority.BelowNormal }; painter.SetApartmentState(ApartmentState.STA); painter.Start(); }
        }
        wanted.Add((path, ready)); return null;
    }
    static void Paint() { foreach (var (path, ready) in wanted.GetConsumingEnumerable()) try { if (Read(path) is { } i) { lock (icons) icons[path] = i; ready(); } } catch (Exception e) when (e is COMException or ArgumentException or FileNotFoundException or UnauthorizedAccessException) { } }

    static SKImage? Read(string path)
    {
        var id = typeof(IImageFactory).GUID; SHCreateItemFromParsingName(path, 0, ref id, out var f); nint h = 0;
        try
        {
            if (f.GetImage(new Size96 { W = 96, H = 96 }, 4 /* icon only */, out h) != 0 || h == 0) return null; GetObject(h, Marshal.SizeOf<Bitmap>(), out var b); if (b.Bits == 0 || b.Depth != 32) return null;
            // bottom-up rows with premultiplied alpha
            using var s = new SKBitmap(new SKImageInfo(b.W, b.H, SKColorType.Bgra8888, SKAlphaType.Premul)); unsafe { for (int y = 0; y < b.H; y++) Buffer.MemoryCopy((byte*)b.Bits + (long)(b.H - 1 - y) * b.Stride, (byte*)s.GetPixels() + (long)y * s.RowBytes, s.RowBytes, b.W * 4); }
            return SKImage.FromBitmap(s);
        }
        finally { if (h != 0) DeleteObject(h); Marshal.ReleaseComObject(f); }
    }
    [DllImport("shell32", CharSet = CharSet.Unicode, PreserveSig = false)] static extern void SHCreateItemFromParsingName(string path, nint ctx, ref Guid id, out IImageFactory item);
    [DllImport("gdi32", EntryPoint = "GetObjectW")] static extern int GetObject(nint h, int size, out Bitmap b); [DllImport("gdi32")] static extern bool DeleteObject(nint h);
    [StructLayout(LayoutKind.Sequential)] struct Size96 { public int W, H; }
    [StructLayout(LayoutKind.Sequential)] struct Bitmap { public int Type, W, H, Stride; public short Planes, Depth; public nint Bits; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] interface IImageFactory { [PreserveSig] int GetImage(Size96 size, int flags, out nint bitmap); }
}
