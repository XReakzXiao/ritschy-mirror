using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace RitschyMirror;

/// <summary>
/// Kontrollierte CPU-/GPU-Scheduling-Prioritaet fuer den Render-Thread. Bewusst KEIN
/// Echtzeit-Prozess (Realtime kann Spiel, Audio und System aushungern): "above_normal"
/// hebt moderat an, "high" ist die staerkste angebotene Stufe. Beim Session-Ende werden
/// die vorherigen Werte wiederhergestellt.
/// </summary>
internal sealed class PerformanceBoost : IDisposable
{
    // D3DKMT_SCHEDULINGPRIORITYCLASS (d3dkmthk.h): Idle=0 ... Normal=2, AboveNormal=3, High=4, Realtime=5.
    private enum GpuSchedulingClass { Normal = 2, AboveNormal = 3, High = 4, Realtime = 5 }

    private ProcessPriorityClass _oldProcess = ProcessPriorityClass.Normal;
    private int _oldThreadPriority;
    private bool _threadChanged;
    private GpuSchedulingClass _targetGpuClass = GpuSchedulingClass.Normal;
    private int _oldGpuClass = (int)GpuSchedulingClass.Normal;
    private bool _oldGpuClassValid;
    private bool _gpuClassChanged;
    private IDXGIDevice? _dxgiDevice;
    private int _oldGpuThreadPriority;
    private bool _gpuThreadChanged;
    private PROCESS_POWER_THROTTLING_STATE _oldPowerState;
    private bool _powerStateChanged;
    private bool _gpuRealtimeExperimentActive;
    private GpuRealtimeGuard? _gpuRealtimeGuard;
    public bool GpuRealtimeExperimentActive => _gpuRealtimeExperimentActive;

    public static PerformanceBoost Apply(ID3D11Device device, string mode, bool gpuRealtimeExperiment, Action<string> log)
    {
        var b = new PerformanceBoost();
        int level = mode == "high" ? 2 : mode == "above_normal" ? 1 : 0;
        var processTarget = level == 2 ? ProcessPriorityClass.High
                           : level == 1 ? ProcessPriorityClass.AboveNormal
                           : ProcessPriorityClass.Normal;
        int threadTarget = level == 2 ? 15 /*THREAD_PRIORITY_TIME_CRITICAL*/
                           : level == 1 ? 2 /*THREAD_PRIORITY_HIGHEST*/ : 0;
        int gpuThreadTarget = level == 2 ? 7 : level == 1 ? 4 : 0;
        b._targetGpuClass = level == 2 ? GpuSchedulingClass.High
                            : level == 1 ? GpuSchedulingClass.AboveNormal
                            : GpuSchedulingClass.Normal;
        bool wantGpuRealtime = gpuRealtimeExperiment && level == 2;
        if (wantGpuRealtime) b._targetGpuClass = GpuSchedulingClass.Realtime;
        bool cpuOk = true, gpuThreadOk = false, gpuClassOk = false;

        try
        {
            var proc = Process.GetCurrentProcess();
            b._oldProcess = proc.PriorityClass;
            b._oldThreadPriority = GetThreadPriority(GetCurrentThread());
            if (b._oldThreadPriority is > 15 or < -15) b._oldThreadPriority = 0;
            // Nur anheben, niemals waehrend der Session absenken: manche Shells/Job-Objekte
            // starten den Prozess bereits mit hoher Klasse; ein Downgrade waere dann ein
            // unnoetiger Zugriffskonflikt. Dispose stellt den urspruenglichen Wert wieder her.
            if (threadTarget > b._oldThreadPriority)
            {
                b._threadChanged = SetThreadPriority(GetCurrentThread(), threadTarget);
                if (!b._threadChanged) { cpuOk = false; log("性能：设置渲染线程优先级被拒绝（继续正常运行）。"); }
            }
            threadTarget = b._threadChanged ? threadTarget : b._oldThreadPriority;
            if (PriorityRank(processTarget) > PriorityRank(b._oldProcess))
                proc.PriorityClass = processTarget;
            processTarget = proc.PriorityClass;
        }
        catch (Exception ex)
        {
            cpuOk = false;
            log("性能：调整 CPU 优先级失败（继续正常运行）：" + ex.Message);
        }

        // Windows kann Hintergrund-/Nicht-Vordergrundarbeit per EcoQoS (Execution Speed) drosseln.
        // Fuer den einen schlanken Render-Thread ist das kontraproduktiv; Zustand wird beim Stop
        // exakt auf den vorherigen Wert zurueckgesetzt. Nur Best-Effort, kein Startfehler.
        if (level > 0)
        {
            try
            {
                IntPtr me = GetCurrentProcess();
                uint size = (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>();
                if (GetProcessInformation(me, 4 /*ProcessPowerThrottling*/, out var oldState, size))
                {
                    b._oldPowerState = oldState;
                    oldState.Version = 1;
                    oldState.ControlMask |= 1;       // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
                    oldState.StateMask &= ~1u;       // 0 = nicht drosseln
                    b._powerStateChanged = SetProcessInformation(me, 4, ref oldState, size);
                }
            }
            catch { /* APIs auf aelteren Windows-Builds fehlen evtl. — kein Problem */ }
        }

        try
        {
            b._dxgiDevice = device.QueryInterface<IDXGIDevice>();
            if (b._dxgiDevice.GetGPUThreadPriority(out b._oldGpuThreadPriority).Success)
            {
                if (b._dxgiDevice.SetGPUThreadPriority(gpuThreadTarget).Success)
                    b._gpuThreadChanged = true;
                else log("性能：GPU 线程优先级被驱动拒绝（继续正常运行）。");
            }
            gpuThreadOk = b._gpuThreadChanged;
        }
        catch (Exception ex)
        {
            log("性能：GPU 线程优先级不可用（继续正常运行）：" + ex.Message);
        }

        try
        {
            IntPtr me = GetCurrentProcess();
            if (GetProcessGpuPriority(me, out b._oldGpuClass) == 0) b._oldGpuClassValid = true;
            int status = SetProcessGpuPriority(me, (int)b._targetGpuClass);
            gpuClassOk = status == 0;
            b._gpuClassChanged = gpuClassOk;
            if (!gpuClassOk) log($"性能：GPU 调度优先级设置被系统拒绝（NTSTATUS 0x{status:X8}，继续正常运行）。");
        }
        catch (Exception ex)
        {
            log("性能：GPU 调度优先级接口不可用（继续正常运行）：" + ex.Message);
        }

        log($"性能设置已应用：CPU/进程 {Describe(processTarget)}{(cpuOk ? "" : "（失败）")}，"
            + $"渲染线程 {DescribeThread(threadTarget)}，GPU 线程优先级 {gpuThreadTarget}{(gpuThreadOk ? "" : "（未生效）")}，"
            + $"GPU 调度类 {b._targetGpuClass}{(gpuClassOk ? "" : "（未生效）")}"
            + $"{(b._powerStateChanged ? "，EcoQoS 速度节流已关闭" : "")}。");
        if (wantGpuRealtime && gpuClassOk)
        {
            b._gpuRealtimeExperimentActive = true;
            try
            {
                b._gpuRealtimeGuard = GpuRealtimeGuard.Start(3000, log);
                log($"GPU RealTime实验：已启用，仅GPU调度类=Realtime；CPU保持{Describe(processTarget)}/渲染线程{DescribeThread(threadTarget)}，未设为CPU Realtime。"
                    + $"外部看门狗PID={b._gpuRealtimeGuard.ChildPid}，心跳超时3000ms自动降回GPU High，再1500ms无心跳只结束镜像进程。本次镜像会话结束自动恢复。");
            }
            catch (Exception ex)
            {
                b.AbortGpuRealtime("外部看门狗启动失败：" + ex.Message, log);
            }
        }
        else if (wantGpuRealtime)
        {
            log("GPU RealTime实验：系统/驱动未接受Realtime类，保持实际GPU调度类并继续正常运行。");
        }
        else if (gpuRealtimeExperiment)
        {
            log("GPU RealTime实验：仅priority_mode=high时允许；当前模式未启用该实验。");
        }
        return b;
    }

    /// <summary>Heartbeat + Erkennung, ob der externe Watchdog bereits zurueckgestuft hat.</summary>
    public void PulseGpuRealtime(Action<string> log)
    {
        if (!_gpuRealtimeExperimentActive) return;
        var g = _gpuRealtimeGuard;
        if (g == null) { AbortGpuRealtime("看门狗不可用", log); return; }
        try { g.Pulse(); } catch { }
        if (g.WasDowngraded) AbortGpuRealtime("看门狗检测到心跳超时，已由外部降回GPU High", log);
    }

    /// <summary>
    /// Notfall-Ruecknahme WAEHREND der Session. Setzt nur die GPU-Schedulingklasse auf High
    /// zurueck (CPU bleibt wie konfiguriert), stoppt den Watchdog und laesst den Mirror weiterlaufen.
    /// </summary>
    public void AbortGpuRealtime(string reason, Action<string> log)
    {
        if (!_gpuRealtimeExperimentActive) return;
        _gpuRealtimeExperimentActive = false;
        try { _gpuRealtimeGuard?.Dispose(); } catch { }
        _gpuRealtimeGuard = null;
        int fallback = _oldGpuClassValid && _oldGpuClass >= (int)GpuSchedulingClass.Realtime ? _oldGpuClass : (int)GpuSchedulingClass.High;
        int status = -1;
        try { status = SetProcessGpuPriority(GetCurrentProcess(), fallback); } catch { }
        log($"GPU RealTime实验：已自动回退到GPU调度类{(fallback == 5 ? "Realtime(启动前原值)" : "High")}（NTSTATUS 0x{status:X8}）；原因：{reason}。镜像继续运行，本次会话不再重新启用RealTime。");
    }

    private static string Describe(ProcessPriorityClass p) => p switch
    {
        ProcessPriorityClass.High => "高",
        ProcessPriorityClass.AboveNormal => "高于正常",
        ProcessPriorityClass.BelowNormal => "低于正常",
        ProcessPriorityClass.Idle => "空闲",
        _ => "正常",
    };

    private static int PriorityRank(ProcessPriorityClass p) => p switch
    {
        ProcessPriorityClass.Idle => 0,
        ProcessPriorityClass.BelowNormal => 1,
        ProcessPriorityClass.Normal => 2,
        ProcessPriorityClass.AboveNormal => 3,
        ProcessPriorityClass.High => 4,
        ProcessPriorityClass.RealTime => 5,
        _ => 2,
    };

    private static string DescribeThread(int p) => p switch
    {
        15 => "时间关键(15)",
        2 => "最高(2)",
        1 => "高于正常(1)",
        -1 => "低于正常(-1)",
        -2 => "最低(-2)",
        _ => "正常(0)",
    };

    public void Dispose()
    {
        try { _gpuRealtimeGuard?.Dispose(); } catch { }
        _gpuRealtimeGuard = null;
        _gpuRealtimeExperimentActive = false;
        if (_powerStateChanged)
            try { SetProcessInformation(GetCurrentProcess(), 4, ref _oldPowerState, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()); } catch { }
        _powerStateChanged = false;
        try
        {
            if (_gpuThreadChanged && _dxgiDevice != null)
                _dxgiDevice.SetGPUThreadPriority(_oldGpuThreadPriority);
        }
        catch { }
        try { _dxgiDevice?.Dispose(); } catch { }
        _dxgiDevice = null;

        try
        {
            if (_gpuClassChanged)
                SetProcessGpuPriority(GetCurrentProcess(), _oldGpuClassValid ? _oldGpuClass : (int)GpuSchedulingClass.Normal);
        }
        catch { }
        try { Process.GetCurrentProcess().PriorityClass = _oldProcess; } catch { }
        if (_threadChanged) try { SetThreadPriority(GetCurrentThread(), _oldThreadPriority); } catch { }
    }

    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] private static extern IntPtr GetCurrentThread();
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool SetThreadPriority(IntPtr hThread, int priority);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern int GetThreadPriority(IntPtr hThread);
    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_POWER_THROTTLING_STATE { public uint Version, ControlMask, StateMask; }
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessInformation(IntPtr hProcess, int infoClass, out PROCESS_POWER_THROTTLING_STATE info, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr hProcess, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, uint size);
    [DllImport("gdi32.dll")] private static extern int D3DKMTSetProcessSchedulingPriorityClass(IntPtr hProcess, int priorityClass);
    [DllImport("gdi32.dll")] private static extern int D3DKMTGetProcessSchedulingPriorityClass(IntPtr hProcess, out int priorityClass);
    private static int SetProcessGpuPriority(IntPtr process, int priorityClass)
        => D3DKMTSetProcessSchedulingPriorityClass(process, priorityClass);
    private static int GetProcessGpuPriority(IntPtr process, out int priorityClass)
        => D3DKMTGetProcessSchedulingPriorityClass(process, out priorityClass);
}
