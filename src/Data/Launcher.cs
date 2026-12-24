using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;
namespace Knobwave.Data;

/// The one way to open a program, file or address on the PC.
static partial class Launcher
{
    /// Tests must never open anything on somebody's PC: what they would have opened is kept here instead.
    public static List<string>? Kept;
    [GeneratedRegex("^([a-z][a-z0-9+.-]+):", RegexOptions.IgnoreCase)] private static partial Regex Scheme();

    /// Null when it was opened, or else why not.
    public static string? Open(string what)
    {
        what = Environment.ExpandEnvironmentVariables(what); bool shell = what.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        // Windows answers an unknown kind of link with a "Pick an app" box on the PC, which nobody at the deck asked for
        if (!shell && Scheme().Match(what) is { Success: true } m && !Known(m.Groups[1].Value)) { Log.Write($"open: no program for {m.Groups[1].Value}: links"); return "No program opens that"; }
        if (Kept is { } k) { lock (k) k.Add(what); return null; }
        try { (shell ? Process.Start("explorer.exe", what) : Process.Start(new ProcessStartInfo(what) { UseShellExecute = true }))?.Dispose(); return null; }
        catch (Exception x) { Log.Write("open: " + x.Message); return "Could not open that"; }
    }
    static bool Known(string scheme) { using var k = Registry.ClassesRoot.OpenSubKey(scheme); return k?.GetValue("URL Protocol") is not null; }
}
