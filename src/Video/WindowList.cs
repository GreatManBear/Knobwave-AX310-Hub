using System.Runtime.InteropServices;
using System.Text;
using SkiaSharp;
namespace Knobwave.Video;

public sealed record PcWindow(nint Handle, string Title, SKImage? Icon);

public static class WindowList
{
    delegate bool EnumProc(nint h, nint l);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc p, nint l);
    [DllImport("user32")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowText(nint h, StringBuilder s, int n);
    [DllImport("user32")] static extern long GetWindowLongPtr(nint h, int i);
    [DllImport("user32")] static extern nint GetWindow(nint h, uint c);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int a, out int v, int n);
    static readonly Dictionary<string, SKImage?> icons = [];

    /// "chrome" for a window of chrome.exe.
    public static string Program(nint h) { GetWindowThreadProcessId(h, out int pid); return Path.GetFileNameWithoutExtension(Audio.Native.ProcessPath(pid) ?? "").ToLowerInvariant(); }

    /// Alt-Tab style windows, front to back.
    public static List<PcWindow> Get()
    {
        var list = new List<PcWindow>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || IsIconic(h) || GetWindow(h, 4) != 0 || (GetWindowLongPtr(h, -20) & 0x80) != 0) return true;
            if (DwmGetWindowAttribute(h, 14, out int cloaked, 4) == 0 && cloaked != 0) return true;
            GetWindowThreadProcessId(h, out int pid); if (pid == Environment.ProcessId) return true;
            var sb = new StringBuilder(256); GetWindowText(h, sb, 256); if (sb.Length == 0 || sb.ToString() == "Program Manager") return true;
            SKImage? icon = null;
            if (Audio.Native.ProcessPath(pid) is { } path && !icons.TryGetValue(path, out icon)) icons[path] = icon = Audio.Native.Icon(path).Item1;
            list.Add(new(h, sb.ToString(), icon));
            return true;
        }, 0);
        return list;
    }
}
