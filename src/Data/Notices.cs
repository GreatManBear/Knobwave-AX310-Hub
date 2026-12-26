using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;
namespace Knobwave.Data;

/// One entry of Windows' notification list. Do opens its program, or is empty.
public sealed record Notice(uint Id, string App, string Do, string Title, string Text, string More, DateTimeOffset At, bool Mail);

/// Windows' own notification list: new mail from whatever mail program runs, messages and alerts. No account or password is needed, and nothing
/// leaves the PC. Windows tells when the list changes, so nothing is asked for in between, and nothing at all while this is switched off.
sealed class Notices : IDisposable
{
    public volatile IReadOnlyList<Notice> Items = []; public volatile bool Denied;
    public event Action? Changed;
    /// The newest one, and how many came together with it.
    public event Action<Notice, int>? Came;
    /// Tests put their own list here, so nobody's mail ends up in a test picture.
    public static Func<IReadOnlyList<Notice>>? Stand;
    HashSet<uint>? known; bool on; int asked; volatile bool gone; readonly object gate = new(); System.Threading.Timer? slow; static Notices? live; static bool told;

    // The event of UserNotificationListener only works for store apps. This is the number the taskbar shows; it also changes when an entry is replaced.
    const ulong Count = 0x0D83063EA3BC1035;
    [DllImport("ntdll")] static extern unsafe int RtlSubscribeWnfStateChangeNotification(out nint sub, ulong state, uint stamp, delegate* unmanaged<ulong, uint, nint, nint, nint, uint, int> f, nint context, nint type, uint group, uint zero);
    [UnmanagedCallersOnly] static int Told(ulong state, uint stamp, nint type, nint context, nint data, uint length) { live?.Look(); return 0; }

    public Notices() { live = this; Config.Changed += Follow; Follow(); }
    public void Dispose() { gone = true; Config.Changed -= Follow; slow?.Dispose(); if (live == this) live = null; }
    unsafe void Follow()
    {
        lock (gate)
        {
            if (gone) return; if (on == Config.Current.Notices) { if (on) Look(); return; } on = Config.Current.Notices; known = null;
            if (!on) { Items = []; Changed?.Invoke(); return; }
            if (!told && Stand is null)
            {
                int r = -1; try { r = RtlSubscribeWnfStateChangeNotification(out _, Count, 0, &Told, 0, 0, 0, 0); } catch (EntryPointNotFoundException) { }
                told = r == 0; if (!told) { Log.Write($"notifications: no signal from Windows ({r:X}), looking once a minute"); slow ??= new(_ => Look(), null, 60000, 60000); }
            }
            Look();
        }
    }
    /// Several changes at once are read together.
    public void Look()
    {
        if (gone || Interlocked.Exchange(ref asked, 1) == 1) return;
        _ = Task.Run(async () => { await Task.Delay(200); Volatile.Write(ref asked, 0); try { await Read(); } catch (Exception e) { Log.Write("notifications: " + e.Message); } });
    }
    readonly SemaphoreSlim one = new(1);
    async Task Read()
    {
        await one.WaitAsync(); try
        {
            if (!on) return; var l = Stand is { } s ? s() : await Listed(); var hidden = Config.Current.NoticesHidden; l = [.. l.Where(n => !hidden.Contains(n.App, StringComparer.OrdinalIgnoreCase)).OrderByDescending(n => n.At)];
            var had = known; known = [.. l.Select(n => n.Id)]; if (!on) return; bool same = l.SequenceEqual(Items); Items = l; if (!same) Changed?.Invoke();
            if (had is not null && l.Where(n => !had.Contains(n.Id)).ToList() is { Count: > 0 } news) Came?.Invoke(news[0], news.Count);
        }
        finally { one.Release(); }
    }
    async Task<IReadOnlyList<Notice>> Listed()
    {
        var w = UserNotificationListener.Current; Denied = w.GetAccessStatus() == UserNotificationListenerAccessStatus.Denied; if (Denied) return [];
        var l = new List<Notice>(); foreach (var n in (await w.GetNotificationsAsync(NotificationKinds.Toast)).OrderByDescending(n => n.CreationTime).Take(60))
            try
            {
                var texts = n.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(t => Plain(t.Text)).Where(t => t != "").ToList(); if (texts is not { Count: > 0 }) continue;
                string app = n.AppInfo.DisplayInfo.DisplayName, id = n.AppInfo.AppUserModelId; l.Add(new(n.Id, app, await Opens(id, app), texts[0], texts.ElementAtOrDefault(1) ?? "", string.Join("  ", texts.Skip(2)), n.CreationTime, IsMail(id, app, texts)));
            }
            catch (Exception e) when (e is COMException or NullReferenceException or ArgumentException) { } // its program is gone
        return l;
    }
    readonly Dictionary<string, string> opens = [];
    /// The program in the Start menu a notification belongs to. Some send under a name of their own: then the one that is called the same.
    async Task<string> Opens(string id, string name)
    {
        if (opens.TryGetValue(id, out var to)) return to; List<Shell.App> all; try { all = await Shell.Apps; } catch (Exception) { return ""; }
        return opens[id] = (all.FirstOrDefault(a => a.Do.Equals(Shell.Folder + id, StringComparison.OrdinalIgnoreCase)) ?? all.FirstOrDefault(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? all.Where(a => a.Name.Length > 4 && name.Contains(a.Name, StringComparison.OrdinalIgnoreCase)).MaxBy(a => a.Name.Length))?.Do ?? "";
    }
    static readonly string[] mailers = ["outlook", "thunderbird", "betterbird", "mailbird", "emclient", "em client", "windowscommunicationsapps", "protonmail", "proton mail"], webMail = ["mail.google.com", "outlook.live.com", "outlook.office.com", "mail.yahoo.com", "mail.proton.me"];
    internal static bool IsMail(string id, string app, IReadOnlyList<string> texts) => mailers.Any(m => id.Contains(m, StringComparison.OrdinalIgnoreCase) || app.Contains(m, StringComparison.OrdinalIgnoreCase)) || texts.Any(t => webMail.Contains(t.ToLowerInvariant()));
    /// On one line, without the invisible filling that newsletters put into their first lines.
    internal static string Plain(string s)
    {
        var b = new StringBuilder(); foreach (var c in s) if (char.IsWhiteSpace(c) || c is '\u2800' or '\u3164') { if (b.Length > 0 && b[^1] != ' ') b.Append(' '); } else if (c == '\u034F' || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control) { } else b.Append(c); return b.ToString().Trim();
    }

    /// Takes them off Windows' list too, as closing them there would.
    public void Remove(IReadOnlyList<Notice> gone)
    {
        Items = [.. Items.Except(gone)]; Changed?.Invoke(); if (Stand is not null) return;
        _ = Task.Run(() => { foreach (var n in gone) try { UserNotificationListener.Current.RemoveNotification(n.Id); } catch (Exception e) when (e is COMException or ArgumentException) { } }); // already closed there
    }
    /// Those that came since the Inbox was last open.
    public List<Notice> Fresh { get { var seen = Config.Current.NoticesSeen; return [.. Items.Where(n => n.At > seen)]; } }
    /// The Inbox was looked at.
    public void See() { if (Items is not [var first, ..] || first.At <= Config.Current.NoticesSeen) return; Config.Current.NoticesSeen = first.At; Config.Save(); }
}
