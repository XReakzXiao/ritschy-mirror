using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RitschyMirror;

/// <summary>
/// Elternseite des externen GPU-RealTime-Watchdogs. Der Watchdog ist ein eigener Prozess
/// derselben EXE (--gpu-realtime-watchdog), damit er auch dann noch handeln kann, wenn der
/// Renderthread haengt. Heartbeat wird aus der Render-Schleife gesendet. Nach einem Timeout
/// senkt der Watchdog die GPU-Schedulingklasse auf High zurueck; bleibt der Heartbeat aus,
/// beendet er nur den Mirror-Prozess (niemals Spiel/System), damit Windows dessen GPU-Arbeit
/// und Ressourcen freigibt.
/// </summary>
internal sealed class GpuRealtimeGuard : IDisposable
{
    private readonly EventWaitHandle _heartbeat;
    private readonly EventWaitHandle _downgraded;
    private readonly EventWaitHandle _stop;
    private readonly Process _child;
    private bool _seenDowngraded;
    private bool _disposed;
    public int ChildPid { get; }
    public bool WasDowngraded => _seenDowngraded;

    private GpuRealtimeGuard(EventWaitHandle heartbeat, EventWaitHandle downgraded, EventWaitHandle stop, Process child)
    {
        _heartbeat = heartbeat; _downgraded = downgraded; _stop = stop; _child = child;
        ChildPid = child.Id;
    }

    public static GpuRealtimeGuard Start(int timeoutMs, Action<string> log)
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法解析当前exe路径");
        string token = Environment.ProcessId + "." + Guid.NewGuid().ToString("N");
        string hbName = "RitschyMirrorZHCN.GpuRT." + token + ".Heartbeat";
        string downName = "RitschyMirrorZHCN.GpuRT." + token + ".Downgraded";
        string stopName = "RitschyMirrorZHCN.GpuRT." + token + ".Stop";
        EventWaitHandle? hb = null, down = null, stop = null;
        Process? child = null;
        try
        {
            hb = new EventWaitHandle(false, EventResetMode.AutoReset, hbName);
            down = new EventWaitHandle(false, EventResetMode.ManualReset, downName);
            stop = new EventWaitHandle(false, EventResetMode.ManualReset, stopName);
            string logPath = Path.Combine(Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory, "gpu_realtime_watchdog.log");
            var psi = new ProcessStartInfo
            {
                FileName = exe, UseShellExecute = false, CreateNoWindow = true,
                WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
            };
            psi.ArgumentList.Add("--gpu-realtime-watchdog");
            psi.ArgumentList.Add(Environment.ProcessId.ToString());
            psi.ArgumentList.Add(timeoutMs.ToString());
            psi.ArgumentList.Add(hbName);
            psi.ArgumentList.Add(downName);
            psi.ArgumentList.Add(stopName);
            psi.ArgumentList.Add(logPath);
            child = Process.Start(psi) ?? throw new InvalidOperationException("无法启动看门狗进程");
            // Der Watchdog ist fast immer blockiert und soll weder CPU noch GPU konkurrieren.
            try { child.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            return new GpuRealtimeGuard(hb, down, stop, child);
        }
        catch
        {
            try { child?.Kill(); } catch { }
            try { child?.Dispose(); } catch { }
            try { hb?.Dispose(); } catch { }
            try { down?.Dispose(); } catch { }
            try { stop?.Dispose(); } catch { }
            throw;
        }
    }

    /// <summary>Wird aus der Render-Schleife aufgerufen; niemals blockierend.</summary>
    public void Pulse()
    {
        if (_disposed) return;
        try { _heartbeat.Set(); } catch { }
        try { if (_downgraded.WaitOne(0)) _seenDowngraded = true; } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // ZUERST Stop signalisieren, damit der Watchdog nicht waehrend des normalen
        // Herunterfahrens faelschlich einen Heartbeat-Timeout sieht.
        try { _stop.Set(); } catch { }
        try { if (!_child.WaitForExit(600)) _child.Kill(); } catch { }
        try { _child.Dispose(); } catch { }
        try { _heartbeat.Dispose(); } catch { }
        try { _downgraded.Dispose(); } catch { }
        try { _stop.Dispose(); } catch { }
    }
}

/// <summary>Nur der Watchdog-Modus; laeuft ohne Fenster und ohne GPU-Arbeit.</summary>
internal static class GpuRealtimeWatchdog
{
    private const int ProcessSetInformation = 0x0200;
    private const int ProcessTerminate = 0x0001;
    private const int ProcessSynchronize = 0x00100000;
    private const int GpuHigh = 4;
    private const int GpuRealtime = 5;

    public static int Run(string[] args)
    {
        if (args.Length < 7 || !int.TryParse(args[1], out int parentPid) || !int.TryParse(args[2], out int timeoutMs))
            return 2;
        timeoutMs = Math.Clamp(timeoutMs, 1000, 10000);
        string hbName = args[3], downName = args[4], stopName = args[5], logPath = args[6];
        Process? parent = null;
        try { parent = Process.GetProcessById(parentPid); } catch { return 0; }
        try
        {
            using (parent)
            using (var heartbeat = EventWaitHandle.OpenExisting(hbName))
            using (var downgraded = EventWaitHandle.OpenExisting(downName))
            using (var stop = EventWaitHandle.OpenExisting(stopName))
            {
                Write(logPath, $"watchdog started pid={Environment.ProcessId} parent={parentPid} timeout={timeoutMs}ms");
                while (!parent.HasExited)
                {
                    int i = WaitHandle.WaitAny(new WaitHandle[] { stop, heartbeat }, timeoutMs);
                    if (i == 0) { Write(logPath, "normal stop"); return 0; }
                    if (parent.HasExited) return 0;
                    if (i == WaitHandle.WaitTimeout) break;
                }
                if (parent.HasExited) return 0;
                int st = -1;
                IntPtr h = OpenProcess(ProcessSetInformation | ProcessTerminate | ProcessSynchronize, false, parentPid);
                if (h != IntPtr.Zero)
                {
                    try { st = D3DKMTSetProcessSchedulingPriorityClass(h, GpuHigh); }
                    finally { CloseHandle(h); }
                }
                try { downgraded.Set(); } catch { }
                Write(logPath, $"heartbeat timeout {timeoutMs}ms: downgraded parent GPU scheduler to High, NTSTATUS=0x{st:X8}");
                // Kurze Gnadenfrist fuer den fallenden Renderthread. Kommt danach kein Lebenszeichen,
                // wird NUR der haengende Mirror-Prozess beendet (nicht System/Spiel/FurMark).
                int second = WaitHandle.WaitAny(new WaitHandle[] { stop, heartbeat }, 1500);
                if (second == WaitHandle.WaitTimeout && !parent.HasExited)
                {
                    try { parent.Kill(); Write(logPath, "no heartbeat after downgrade: terminated hung mirror process only"); }
                    catch (Exception ex) { Write(logPath, "terminate failed: " + ex.GetType().Name); }
                }
                else if (second == 1) Write(logPath, "heartbeat recovered after downgrade; parent will keep experiment off");
                return 0;
            }
        }
        catch (Exception ex)
        {
            Write(logPath, "watchdog error " + ex.GetType().Name + ": " + ex.Message);
            return 3;
        }
    }

    private static void Write(string path, string line)
    {
        try { File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {line}{Environment.NewLine}"); } catch { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);
    [DllImport("gdi32.dll")]
    private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr hProcess, int priorityClass);
}
