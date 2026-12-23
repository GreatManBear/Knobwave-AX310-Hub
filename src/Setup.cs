using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;
namespace Knobwave;

/// What makes the program at home on this PC: start with Windows, Start menu, the sign-in clock and Installed apps.
/// The installer and the tray menu use the same switches. Only the sign-in clock needs administrator rights.
static class Setup
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run"; static readonly string Test = Environment.GetEnvironmentVariable("AX310_DIR") is null ? "" : " test"; // a trial install leaves the real one alone
    static readonly string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Knobwave" + Test, Name = "Knobwave" + Test, Task = "Knobwave sign-in clock" + Test, OldTask = "AX310" + " Hub sign-in clock" + Test;
    static readonly string Exe = Environment.ProcessPath!, Home = AppContext.BaseDirectory.TrimEnd('\\');
    static readonly string Link = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), $"Knobwave - AX310 Hub{Test}.lnk");

    public static bool Autostart
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(Name) is not null; }
        set { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (value) k.SetValue(Name, $"\"{Exe}\""); else k.DeleteValue(Name, false); }
    }
    /// Someone who had the old name start with Windows gets the new one instead.
    public static void MoveOld()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey); foreach (var old in new[] { "Six" + "deck", "AX310" + "Hub" }) if (k.GetValue(old) is not null) { k.DeleteValue(old, false); Autostart = true; }
        if (k.GetValue(Name) is string now && now != $"\"{Exe}\"" && !File.Exists(now.Trim('"'))) Autostart = true; // the folder was moved
    }

    static void Shortcut(bool on)
    {
        if (!on) { File.Delete(Link); return; }
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!; dynamic s = shell.CreateShortcut(Link); s.TargetPath = Exe; s.WorkingDirectory = Home; s.Description = "Knobs, screen and lights of the AX310"; s.Save();
    }
    static void Register()
    {
        using var k = Registry.CurrentUser.CreateSubKey(AppsKey); k.SetValue("DisplayName", "Knobwave - AX310 Hub"); k.SetValue("DisplayVersion", typeof(Setup).Assembly.GetName().Version!.ToString(3)); k.SetValue("Publisher", "Knobwave project"); k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", Home);
        k.SetValue("UninstallString", $"\"{Exe}\" --remove"); k.SetValue("QuietUninstallString", $"\"{Exe}\" --remove quiet"); k.SetValue("NoModify", 1); k.SetValue("NoRepair", 1); k.SetValue("EstimatedSize", (int)(new DirectoryInfo(Home).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024));
    }

    static bool Exists(string task) => Run("schtasks.exe", ["/Query", "/TN", task], false) == 0;
    public static bool HasSignInClock => Exists(Task);
    static int Run(string file, string[] args, bool admin)
    {
        try
        {
            var i = new ProcessStartInfo(file) { UseShellExecute = admin, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden }; if (admin) i.Verb = "runas"; else i.RedirectStandardError = i.RedirectStandardOutput = true; foreach (var a in args) i.ArgumentList.Add(a);
            using var p = Process.Start(i)!; if (!admin) { p.OutputDataReceived += (_, _) => { }; p.ErrorDataReceived += (_, _) => { }; p.BeginOutputReadLine(); p.BeginErrorReadLine(); } p.WaitForExit(); return p.ExitCode;
        }
        catch (System.ComponentModel.Win32Exception) { return -1; } // the Windows prompt was declined
    }
    /// Shows a clock on the deck before anyone signs in: a task that runs as this user, without admin rights and without a
    /// saved password. Windows asks an administrator once to create or remove it.
    public static bool SignInClock(bool on)
    {
        bool old = Exists(OldTask); if (!on && !old && !HasSignInClock) return true; string file = Path.Combine(Path.GetTempPath(), $"knobwave-{Guid.NewGuid():N}.xml"); string user = WindowsIdentity.GetCurrent().User!.Value;
        try
        {
            var steps = new List<string>(); if (old) steps.Add($"schtasks /Delete /F /TN \"{OldTask}\"");
            if (on) { File.WriteAllText(file, Xml(user), System.Text.Encoding.Unicode); steps.Add($"schtasks /Create /F /TN \"{Task}\" /XML \"{file}\""); } else if (HasSignInClock) steps.Add($"schtasks /Delete /F /TN \"{Task}\"");
            var i = new ProcessStartInfo("cmd.exe", $"/d /s /c \"{string.Join(" & ", steps)}\"") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden }; try { using var p = Process.Start(i)!; p.WaitForExit(); } catch (System.ComponentModel.Win32Exception) { }
            bool ok = HasSignInClock == on; Log.Write($"sign-in clock {(on ? "on" : "off")}: {(ok ? "done" : "not changed")}"); return ok;
        }
        finally { File.Delete(file); }
    }
    static string Xml(string user) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.3" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo><Description>Shows a clock on the AX310 until someone signs in.</Description></RegistrationInfo>
          <Triggers>
            <BootTrigger />
            <EventTrigger><Delay>PT10S</Delay><Subscription>&lt;QueryList&gt;&lt;Query Id="0" Path="System"&gt;&lt;Select Path="System"&gt;*[System[Provider[@Name='Microsoft-Windows-Winlogon'] and EventID=7002]]&lt;/Select&gt;&lt;/Query&gt;&lt;/QueryList&gt;</Subscription></EventTrigger>
          </Triggers>
          <Principals><Principal id="Author"><UserId>{user}</UserId><LogonType>S4U</LogonType><RunLevel>LeastPrivilege</RunLevel></Principal></Principals>
          <Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy><DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries><StopIfGoingOnBatteries>false</StopIfGoingOnBatteries><ExecutionTimeLimit>PT0S</ExecutionTimeLimit></Settings>
          <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(Exe)}</Command><Arguments>--sign-in-clock</Arguments><WorkingDirectory>{SecurityElement.Escape(Home)}</WorkingDirectory></Exec></Actions>
        </Task>
        """;

    /// --setup [autostart] [menu] [clock] [apps], from the installer; --remove [quiet], from Windows' Installed apps.
    public static void Command(string[] args)
    {
        try
        {
            if (args.Contains("--setup")) { MoveOld(); Autostart = args.Contains("autostart"); Shortcut(args.Contains("menu")); if (args.Contains("apps")) Register(); if (args.Contains("clock")) Environment.ExitCode = SignInClock(true) ? 0 : 2; else if (Exists(OldTask)) SignInClock(false); return; }
            bool quiet = args.Contains("quiet"), ours = false; using (var k = Registry.CurrentUser.OpenSubKey(AppsKey)) ours = k?.GetValue("InstallLocation") is string at && at.Equals(Home, StringComparison.OrdinalIgnoreCase) && File.Exists(Path.Combine(Home, "installed.txt"));
            if (!quiet && MessageBox.Show("Remove Knobwave from this PC?\n\nYour settings stay in %APPDATA%\\Knobwave.", "Knobwave", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            foreach (var p in Process.GetProcessesByName("Knobwave")) using (p) try { if (p.Id != Environment.ProcessId && p.MainModule?.FileName is { } f && f.Equals(Exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(4000); } } catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            Autostart = false; Shortcut(false); if (HasSignInClock) SignInClock(false); Registry.CurrentUser.DeleteSubKeyTree(AppsKey, false);
            // Only a folder the installer made is deleted, and only the files it put there. This program is still running, so that happens right after it ends.
            if (ours) { string bat = Path.Combine(Path.GetTempPath(), $"knobwave-{Guid.NewGuid():N}.cmd"); File.WriteAllLines(bat, ["@echo off", "chcp 65001 >nul", "ping -n 3 127.0.0.1 >nul", $"cd /d \"{Home}\" || exit /b", "for /f \"usebackq delims=\" %%f in (\"installed.txt\") do del /f /q \"%%f\" 2>nul", "del /f /q installed.txt", "for /f \"delims=\" %%d in ('dir /ad /b /s ^| %SystemRoot%\\System32\\sort.exe /r') do rd \"%%d\" 2>nul", "cd /d \"%TEMP%\"", $"rd \"{Home}\" 2>nul", "del \"%~f0\""], new System.Text.UTF8Encoding(false)); Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c \"{bat}\"") { CreateNoWindow = true, UseShellExecute = false })?.Dispose(); }
        }
        catch (Exception e) { Log.Write("setup: " + e); Environment.ExitCode = 1; }
    }
}
