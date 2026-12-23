using System.Runtime.InteropServices;
using Microsoft.Win32;
using SkiaSharp;
namespace AX310Hub.Data;

/// Settings > Personalization > Dynamic Lighting, so the deck's lights match every other RGB device Windows controls.
/// Windows announces changes to the two registry keys, so nothing polls.
public sealed class WindowsLighting : IDisposable
{
    public sealed record Look(bool On, SKColor? Colour, int Effect, int Speed);
    public volatile Look Now; public event Action? Changed;
    readonly string Light, Dwm; readonly ManualResetEvent stop = new(false);
    [DllImport("advapi32")] static extern int RegNotifyChangeKeyValue(SafeHandle key, bool subtree, int filter, SafeHandle ev, bool asynchronous);

    public WindowsLighting(string light = @"Software\Microsoft\Lighting", string dwm = @"Software\Microsoft\Windows\DWM") { Light = light; Dwm = dwm; Now = Read(); new Thread(Watch) { IsBackground = true, Name = "lighting" }.Start(); }
    public void Dispose() => stop.Set();
    void Watch()
    {
        try
        {
            using var a = Registry.CurrentUser.CreateSubKey(Light); using var b = Registry.CurrentUser.CreateSubKey(Dwm); using var ea = new AutoResetEvent(true); using var eb = new AutoResetEvent(true);
            while (true)
            {
                int i = WaitHandle.WaitAny([stop, ea, eb]); if (i == 0) return;
                // ask to be told again before reading, so a change in between is not missed
                if (i == 1) RegNotifyChangeKeyValue(a.Handle, true, 4, ea.SafeWaitHandle, true); else RegNotifyChangeKeyValue(b.Handle, false, 4, eb.SafeWaitHandle, true);
                var n = Read(); if (n != Now) { Now = n; Changed?.Invoke(); }
            }
        }
        catch (Exception e) { Log.Write("windows lighting: " + e.Message); }
    }
    Look Read()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Light); int Get(string n, int d) => k?.GetValue(n) is int v ? v : d;
        int raw = Get("Color", 0); if (Get("UseSystemAccentColor", 1) == 1) { using var w = Registry.CurrentUser.OpenSubKey(Dwm); raw = w?.GetValue("AccentColor") is int v ? v : raw; }
        byte r = (byte)raw, g = (byte)(raw >> 8), b = (byte)(raw >> 16); // stored as ABGR
        float level = Math.Clamp(Get("Brightness", 100), 0, 100) / 100f; int peak = Math.Max(r, Math.Max(g, b));
        // Lights have no "dark": use the hue at full strength and let brightness do the dimming. A black or nearly black accent has no hue.
        SKColor? c = peak < 0x19 ? null : new SKColor((byte)(r * 255 / peak * level), (byte)(g * 255 / peak * level), (byte)(b * 255 / peak * level));
        return new(Get("AmbientLightingEnabled", 1) == 1 && level > 0, c, Get("EffectType", 0), Math.Clamp(Get("Speed", 5), 1, 10));
    }
}
