# What a running Knobwave costs: memory, processor time and wake-ups, and which threads do the work. Usage: cost.ps1 [seconds]
param($secs = 45)
Add-Type 'using System;using System.Runtime.InteropServices;public class Cost{
[DllImport("kernel32")]static extern bool QueryProcessCycleTime(IntPtr h,out ulong c);[DllImport("kernel32")]static extern IntPtr OpenThread(uint a,bool i,uint t);[DllImport("kernel32")]static extern bool QueryThreadCycleTime(IntPtr h,out ulong c);
[DllImport("kernel32",CharSet=CharSet.Unicode)]static extern int GetThreadDescription(IntPtr h,out IntPtr s);[DllImport("kernel32")]static extern bool CloseHandle(IntPtr h);
public static double Cycles(IntPtr h){ulong c;QueryProcessCycleTime(h,out c);return c;}
public static double Thread(uint t){var h=OpenThread(0x0840,false,t);ulong c;QueryThreadCycleTime(h,out c);CloseHandle(h);return c;}
public static string Name(uint t){var h=OpenThread(0x0800,false,t);IntPtr s;GetThreadDescription(h,out s);string r=Marshal.PtrToStringUni(s);CloseHandle(h);return r;}}'
$hz = (Get-CimInstance Win32_Processor | Select-Object -First 1).MaxClockSpeed * 1e6
$main = Get-Process Knobwave -ErrorAction Stop | Sort-Object StartTime | Select-Object -First 1
function Tree($id) { $id; Get-CimInstance Win32_Process -Filter "ParentProcessId=$id" | ForEach-Object { Tree $_.ProcessId } }
function Threads { $h = @{}; Get-CimInstance Win32_PerfRawData_PerfProc_Thread -Filter "IDProcess=$($main.Id)" | ForEach-Object { $h[[uint32]$_.IDThread] = @([double]$_.ContextSwitchesPersec, [double][Cost]::Thread($_.IDThread)) }; $h }
$all = Tree $main.Id | ForEach-Object { Get-Process -Id $_ -ErrorAction SilentlyContinue }; $was = @{}; $all | ForEach-Object { $was[$_.Id] = [double][Cost]::Cycles([IntPtr]$_.Handle) }
$a = Threads; $t = Get-Date; Start-Sleep $secs; $b = Threads; $d = ((Get-Date) - $t).TotalSeconds
foreach ($p in $all) { $p.Refresh(); $c = ([double][Cost]::Cycles([IntPtr]$p.Handle) - $was[$p.Id]) / $d; '{0,-18} {1,5:n0} MB private  {2,6:n2}% of one core  {3} threads' -f $p.ProcessName, ($p.PrivateMemorySize64 / 1MB), (100 * $c / $hz), $p.Threads.Count }
$rows = $b.Keys | Where-Object { $a[$_] } | ForEach-Object { [pscustomobject]@{ Thread = [Cost]::Name($_); WakeUps = [math]::Round(($b[$_][0] - $a[$_][0]) / $d, 1); Percent = [math]::Round(($b[$_][1] - $a[$_][1]) / $d / $hz * 100, 2) } }
'wake-ups a second: {0:n0}' -f ($rows | Measure-Object WakeUps -Sum).Sum; $rows | Sort-Object Percent -Descending | Select-Object -First 12 | Format-Table -AutoSize
