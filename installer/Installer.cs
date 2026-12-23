// The setup program: copies Knobwave to your user folder and lets it set up the rest itself (Knobwave.exe --setup).
// Built with the C# compiler that is part of Windows, so it runs on any Windows 11 without anything else installed.
// Quiet: Knobwave-Setup.exe /quiet [/dir=C:\folder] [/noautostart] [/nomenu] [/clock] [/nostart]
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;
[assembly: AssemblyTitle("Knobwave - AX310 Hub Setup")]
[assembly: AssemblyProduct("Knobwave - AX310 Hub")]

static class Installer
{
    const string List = "installed.txt", Exe = "Knobwave.exe";
    static readonly string Test = Environment.GetEnvironmentVariable("AX310_DIR") == null ? "" : " test";
    static string Usual { get { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Knobwave" + Test)) { var at = k == null ? null : k.GetValue("InstallLocation") as string; if (at != null && File.Exists(Path.Combine(at, List))) return at; } return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Knobwave"); } }
    static bool Starts { get { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run")) return k != null && k.GetValue("Knobwave" + Test) != null; } }

    [STAThread]
    static int Main(string[] args)
    {
        Func<string, bool> has = s => args.Contains(s, StringComparer.OrdinalIgnoreCase); string dir = args.Where(a => a.StartsWith("/dir=", StringComparison.OrdinalIgnoreCase)).Select(a => a.Substring(5)).FirstOrDefault() ?? Usual;
        if (has("/quiet")) try { return Install(dir, !has("/noautostart"), !has("/nomenu"), has("/clock"), !has("/nostart"), delegate { }); } catch (Exception e) { File.WriteAllText(Path.Combine(Path.GetTempPath(), "knobwave-setup.txt"), e.ToString()); return 1; }
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new Window(dir)); return 0;
    }

    /// 0 = done, 2 = done, but Windows was not allowed to add the sign-in clock.
    public static int Install(string dir, bool autostart, bool menu, bool clock, bool start, Action<int> progress)
    {
        dir = Path.GetFullPath(dir).TrimEnd('\\'); string list = Path.Combine(dir, List), exe = Path.Combine(dir, Exe);
        if (Directory.Exists(dir) && !File.Exists(list) && Directory.EnumerateFileSystemEntries(dir).Any()) throw new Exception("The folder " + dir + " already has other files in it. Choose an empty one.");
        foreach (var p in Process.GetProcessesByName("Knobwave")) using (p) try { if (p.MainModule.FileName.Equals(exe, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(5000); } } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
        var before = File.Exists(list) ? File.ReadAllLines(list) : new string[0]; var now = new List<string>(); Directory.CreateDirectory(dir);
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip")) using (var zip = new ZipArchive(s))
        {
            var files = zip.Entries.Where(e => e.Name != "").ToList(); File.WriteAllLines(list, before.Union(files.Select(e => e.FullName.Replace('/', '\\')))); // known before the first one lands
            foreach (var e in files)
            {
                string name = e.FullName.Replace('/', '\\'), to = Path.GetFullPath(Path.Combine(dir, name)); if (!to.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) throw new Exception("bad file name in the download: " + name);
                Directory.CreateDirectory(Path.GetDirectoryName(to)); for (int i = 0; ; i++) try { e.ExtractToFile(to, true); break; } catch (IOException) { if (i == 20) throw; Thread.Sleep(150); } // the old one may still be closing
                now.Add(name); progress(now.Count * 90 / files.Count);
            }
        }
        foreach (var old in before.Except(now, StringComparer.OrdinalIgnoreCase)) { string f = Path.GetFullPath(Path.Combine(dir, old)); if (f.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) try { File.Delete(f); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        File.WriteAllLines(list, now); int code; using (var p = Process.Start(new ProcessStartInfo(exe, "--setup apps" + (autostart ? " autostart" : "") + (menu ? " menu" : "") + (clock ? " clock" : "")) { UseShellExecute = false })) { p.WaitForExit(); code = p.ExitCode; }
        if (code == 1) throw new Exception("The files are in place, but Windows could not be set up. See %APPDATA%\\Knobwave\\log.txt."); progress(100);
        if (start) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = dir }).Dispose(); return code;
    }

    sealed class Window : Form
    {
        readonly CheckBox auto = Box("Start with Windows"), menu = Box("Add to the Start menu"), clock = Box("Clock on the sign-in screen (Windows asks for permission)"), start = Box("Open Knobwave now"); readonly TextBox where = new TextBox { Dock = DockStyle.Fill, AccessibleName = "Folder" };
        readonly ProgressBar bar = new ProgressBar { Dock = DockStyle.Fill, Height = 10, Visible = false }; readonly Label note = new Label { AutoSize = true, MaximumSize = new Size(460, 0) };
        static CheckBox Box(string s) { return new CheckBox { Text = s, AutoSize = true, Margin = new Padding(3, 5, 3, 5) }; }
        public Window(string dir)
        {
            bool update = File.Exists(Path.Combine(dir, List)); Text = "Knobwave - AX310 Hub Setup"; Font = new Font("Segoe UI", 10); AutoScaleMode = AutoScaleMode.Dpi; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            auto.Checked = !update || Starts; menu.Checked = start.Checked = true; where.Text = dir; where.Enabled = !update;
            var all = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(20), MinimumSize = new Size(500, 0) };
            all.Controls.Add(new Label { Text = update ? "Update Knobwave - AX310 Hub" : "Install Knobwave - AX310 Hub", Font = new Font("Segoe UI Semibold", 16), AutoSize = true }); all.Controls.Add(new Label { Text = "Knobs, screen and lights of the AVerMedia Live Streamer AX310.", AutoSize = true, Margin = new Padding(3, 3, 3, 14) });
            all.Controls.Add(new Label { Text = "Folder", AutoSize = true }); all.Controls.Add(where); all.Controls.Add(auto); all.Controls.Add(menu); all.Controls.Add(clock); all.Controls.Add(start); all.Controls.Add(bar); all.Controls.Add(note);
            var go = new Button { Text = update ? "Update" : "Install", AutoSize = true, MinimumSize = new Size(110, 34), Anchor = AnchorStyles.Right }; all.Controls.Add(go); Controls.Add(all); AcceptButton = go; bool done = false;
            if (Build < 26100) note.Text = "Knobwave needs Windows 11 24H2 or newer. It may not start on this PC.";
            go.Click += delegate
            {
                if (done) { Close(); return; } go.Enabled = false; bar.Visible = true; note.Text = "Installing…"; string to = where.Text; bool a = auto.Checked, m = menu.Checked, c = clock.Checked, s = start.Checked;
                Task.Factory.StartNew(() => Install(to, a, m, c, s, p => BeginInvoke((Action)(() => bar.Value = p)))).ContinueWith(t =>
                {
                    go.Enabled = true; bar.Visible = false; if (t.Exception != null) { note.Text = t.Exception.InnerException.Message; return; }
                    done = true; go.Text = "Close"; note.Text = t.Result == 2 ? "Done. The sign-in clock was not added; you can switch it on later from the tray icon." : "Done. Knobwave lives in the tray, next to the clock."; foreach (Control x in new Control[] { auto, menu, clock, start, where }) x.Enabled = false;
                }, TaskScheduler.FromCurrentSynchronizationContext());
            };
        }
        static int Build { get { using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion")) { int n; return k != null && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out n) ? n : 0; } } }
    }
}
