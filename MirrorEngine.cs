using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

namespace RitschyMirror;

/// <summary>Ein enumeriertes Display für die lokalen GUI-Auswahllisten.</summary>
public sealed class DisplayInfo
{
    public int Index { get; set; }
    public string Name { get; set; } = "";        // GDI-Name, z.B. \\.\DISPLAY2
    public string Friendly { get; set; } = "";     // EDID-Name, z.B. „LG ULTRAGEAR" (leer = unbekannt)
    public string Key { get; set; } = "";          // stabile Identität (monitorDevicePath, sonst Fallback)
    public string Resolution { get; set; } = "";
    public bool Hdr { get; set; }
    public string Adapter { get; set; } = "";
    public int Left { get; set; }
    public int Top { get; set; }
    public int Right { get; set; }
    public int Bottom { get; set; }

    /// <summary>Anzeigename: Friendly bevorzugt, sonst GDI-Name.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Friendly) ? Name : Friendly;
}

/// <summary>
/// Steuerbare Render-Engine: Start/Stop des Monitor-Mirrors auf einem eigenen Thread
/// (eigenes Win32-Fenster + Message-Pump + D3D-Loop). Frueher war das der Inhalt von
/// Program.Run(); jetzt on-demand startbar (Tray-Menue, lokale GUI, HTTP-Agent).
///
/// Die Konfiguration kommt aus mirror_config.json und wird im Loop live nachgeladen
/// (LIVE-Keys). Struktur-Aenderungen (Display/Aufloesung/output_mode) brauchen Restart().
/// </summary>
public sealed class MirrorEngine
{
    public string ConfigPath { get; }
    public string LogPath { get; }

    private readonly object _gate = new();
    private Thread? _thread;
    private volatile bool _stop;
    public string LastError { get; private set; } = "";

    public MirrorEngine(string baseDir)
    {
        ConfigPath = Path.Combine(baseDir, "mirror_config.json");
        LogPath = Path.Combine(baseDir, "mirror.log");
    }

    public bool IsRunning => _thread is { IsAlive: true };

    public void Log(string msg)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {msg}";
        Console.WriteLine(line);
        try { File.AppendAllText(LogPath, line + Environment.NewLine); } catch { }
    }

    // ── Steuerung ─────────────────────────────────────────────────────────
    public void Start()
    {
        lock (_gate)
        {
            if (IsRunning) return;
            _stop = false;
            LastError = "";
            _thread = new Thread(RenderThreadMain) { IsBackground = true, Name = "MirrorRender" };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }
    }

    public void Stop()
    {
        Thread? t;
        lock (_gate) { _stop = true; t = _thread; }
        if (t != null && t.IsAlive && Thread.CurrentThread != t)
            t.Join(4000);
        lock (_gate) { _thread = null; }
    }

    public void Restart() { Stop(); Start(); }

    // ── Stabile Monitor-Identität ─────────────────────────────────────────
    /// <summary>Stabiler Schlüssel für einen Monitor: bevorzugt der CCD-DevicePath, sonst
    /// EDID-Name, sonst GDI-Name. Wird in der Config als source_key/target_key abgelegt.</summary>
    public static string MakeKey(string devicePath, string friendly, string gdiName)
    {
        if (!string.IsNullOrWhiteSpace(devicePath)) return "path:" + devicePath;
        if (!string.IsNullOrWhiteSpace(friendly)) return "edid:" + friendly;
        return "gdi:" + gdiName;
    }

    /// <summary>
    /// Löst eine gespeicherte Monitor-Auswahl gegen die aktuell vorhandenen Displays auf.
    /// Reihenfolge: exakter key (DevicePath) → eindeutiger label (EDID-Name) → (nur wenn KEINE
    /// Identität gespeichert ist) der alte Index als Abwärtskompat-Fallback. Ist eine Identität
    /// gesetzt, passt aber kein Monitor ⇒ idx=-1 + Klartext-Fehler, damit NICHT still der falsche
    /// Bildschirm gespiegelt wird.
    /// </summary>
    public static (int idx, string error) ResolveSelection(
        string key, string label, int index,
        IReadOnlyList<(string Key, string Label)> displays, string role)
    {
        if (displays.Count == 0) return (-1, "未检测到显示器");
        bool hasIdentity = !string.IsNullOrWhiteSpace(key) || !string.IsNullOrWhiteSpace(label);
        if (hasIdentity)
        {
            if (!string.IsNullOrWhiteSpace(key))
                for (int i = 0; i < displays.Count; i++)
                    if (string.Equals(displays[i].Key, key, StringComparison.OrdinalIgnoreCase)) return (i, "");
            if (!string.IsNullOrWhiteSpace(label))
            {
                int found = -1, count = 0;
                for (int i = 0; i < displays.Count; i++)
                    if (string.Equals(displays[i].Label, label, StringComparison.OrdinalIgnoreCase)) { found = i; count++; }
                if (count == 1) return (found, "");
            }
            string name = string.IsNullOrWhiteSpace(label) ? key : label;
            return (-1, $"{role}显示器“{name}”未连接");
        }
        return (Math.Clamp(index, 0, displays.Count - 1), ""); // alte Config ohne Identität
    }

    /// <summary>Vorab-Check (Tray/GUI): sind die konfigurierten Quelle+Ziel aktuell auflösbar?
    /// null = ok, sonst Klartext-Fehler. Startet nichts.</summary>
    public string? Preflight()
    {
        var displays = EnumerateDisplays();
        if (displays.Count == 0) return "未检测到显示器";
        var cfg = MirrorConfig.Load(ConfigPath);
        var ids = displays.Select(d => (Key: d.Key, Label: d.Friendly)).ToList();
        var (_, se) = ResolveSelection(cfg.SourceKey, cfg.SourceLabel, cfg.SourceDisplay, ids, "来源");
        if (se.Length != 0) return se;
        var (_, de) = ResolveSelection(cfg.TargetKey, cfg.TargetLabel, cfg.TargetDisplay, ids, "目标");
        if (de.Length != 0) return de;
        return null;
    }

    // ── Render-Thread ─────────────────────────────────────────────────────
    /// <summary>Ausgang einer Render-Session: sauber gestoppt, transient verloren (Reinit),
    /// oder fatal (Konfig-/Auswahl-Fehler — Reinit würde nichts bringen).</summary>
    private enum SessionResult { Stopped, Lost, Fatal }

    // Eine Session, die so viele Frames sauber gerendert hat, gilt als „lief gesund" → ein
    // danach folgender Verlust ist transient und setzt das Reinit-Budget zurück (nur enge
    // Fehlschlag-Ketten zählen Richtung Abbruch-Limit). ~5 s bei 60 fps.
    private const long HealthyFrameThreshold = 300;
    private const int MaxConsecutiveReinit = 8;

    private void RenderThreadMain()
    {
        int consecutive = 0;
        while (!_stop)
        {
            SessionResult result;
            long frames = 0;
            try
            {
                (result, frames) = RunSession();
            }
            catch (Exception ex)
            {
                // Harter Fehler beim Aufsetzen (z.B. Device/Capture-Erstellung) → wie ein
                // Verlust behandeln und mit Backoff erneut versuchen, statt den Thread zu killen.
                LastError = ex.Message;
                Log("错误（渲染会话）：" + ex);
                result = SessionResult.Lost;
            }

            if (_stop || result == SessionResult.Stopped || result == SessionResult.Fatal)
                break;

            // Lief die Session vorher lange genug gesund, war der Verlust transient → Budget zurück.
            if (frames >= HealthyFrameThreshold) consecutive = 0;
            consecutive++;
            if (consecutive > MaxConsecutiveReinit)
            {
                LastError = "多次重试后仍无法恢复镜像，已停止。";
                Log("中止：" + LastError);
                break;
            }

            // Exponentielles Backoff (250 ms → max 5 s), unterbrechbar durch Stop().
            int backoffMs = Math.Min(5000, 250 * (1 << Math.Min(consecutive - 1, 4)));
            Log($"镜像中断 — 将在 {backoffMs} ms 后完整重建（第 {consecutive}/{MaxConsecutiveReinit} 次尝试）。");
            InterruptibleSleep(backoffMs);
        }
        Log("渲染线程已结束。");
    }

    /// <summary>Schlaf, der bei Stop() sofort abbricht (50-ms-Takt) — damit ein Backoff den
    /// Engine-Stop nicht um Sekunden verzögert.</summary>
    private void InterruptibleSleep(int ms)
    {
        for (int slept = 0; slept < ms && !_stop; slept += 50)
            Thread.Sleep(Math.Min(50, ms - slept));
    }

    /// <summary>Schneller Versuch, die Quelle nach einem Verlust (ACCESS_LOST / Frame-Pool-Fehler)
    /// OHNE Voll-Reinit wieder aufzusetzen — deckt den häufigen transienten Fall ab (Auflösungs-/
    /// Moduswechsel an der Quelle, Vollbild-App, UAC-Sicherheitsdesktop). false = nicht erholt
    /// → der Aufrufer bricht die Session ab und der Supervisor baut die ganze Kette neu.</summary>
    private bool TryRecoverCapture(ICaptureSource capture)
    {
        for (int attempt = 0; attempt < 5 && !_stop; attempt++)
        {
            if (capture.Recover()) { Log("画面来源已恢复。"); return true; }
            InterruptibleSleep(120);
        }
        return false;
    }

    private (SessionResult result, long frames) RunSession()
    {
        LastError = "";  // optimistisch: ein geglückter Reinit soll keine Altmeldung stehen lassen
        var cfg = MirrorConfig.Load(ConfigPath);
            Log($"{AppInfo.Name} 开始渲染。");

        var factory = CreateDXGIFactory2<IDXGIFactory2>(false);

        // ALLE Adapter + Outputs enumerieren (Quelle/Ziel koennen an versch. Adaptern haengen).
        var meta = MonitorNames.GetMonitorMeta();  // GDI-Name → {Friendly, DevicePath}
        var adapters = new List<IDXGIAdapter1>();
        var displays = new List<(IDXGIAdapter1 Adapter, IDXGIOutput6 Output,
                                 int L, int T, int R, int B, bool Hdr, string Name, string Friendly, string Key)>();
        // Bei einem Fehler irgendwo in der Aufbaukette (z.B. Renderer/Shader oder Capture)
        // MUESSEN alle bereits erzeugten Ressourcen deterministisch freigegeben werden.
        // Sonst haelt der RCW der ersten Desktop-Duplication den Output belegt und jeder
        // Reinit scheitert mit E_INVALIDARG — aus einem einmaligen Fehler wird eine Kette.
        ID3D11Device device = null!;
        ID3D11DeviceContext context = null!;
        ICaptureSource capture = null!;
        Win32Window window = null!;
        Renderer renderer = null!;
        PerformanceBoost? boost = null;
        IntPtr pacerTimer = IntPtr.Zero;
        bool keepAwakeOn = false;
        try
        {
            for (uint a = 0; ; a++)
            {
                if (factory.EnumAdapters1(a, out IDXGIAdapter1? ad).Failure || ad is null) break;
                adapters.Add(ad);
                string adName = ad.Description1.Description;
                for (uint o = 0; ; o++)
                {
                    if (ad.EnumOutputs(o, out IDXGIOutput? outp).Failure || outp is null) break;
                    var o6 = outp.QueryInterface<IDXGIOutput6>();
                    var d = o6.Description1;
                    bool hdr = d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020
                            || d.ColorSpace == ColorSpaceType.RgbFullG10NoneP709;
                    var dc = d.DesktopCoordinates;
                    meta.TryGetValue(d.DeviceName, out var mm);
                    string friendly = mm.Friendly ?? "";
                    string key = MakeKey(mm.DevicePath ?? "", friendly, d.DeviceName);
                    displays.Add((ad, o6, dc.Left, dc.Top, dc.Right, dc.Bottom, hdr, $"{d.DeviceName} [{adName}]", friendly, key));
                    outp.Dispose();
                    Log($"  显示器 {displays.Count - 1}: {d.DeviceName} ({(friendly.Length > 0 ? friendly : "未知")})  {dc.Right - dc.Left}x{dc.Bottom - dc.Top}  HDR={hdr}  [{adName}]");
                }
            }
            if (displays.Count == 0) { Log("未检测到显示器。"); LastError = "未检测到显示器"; return (SessionResult.Fatal, 0); }

            // Ziel-Monitor immer über stabile Identität auflösen (beide Quellen-Modi spiegeln dorthin);
            // fehlt der konfigurierte Monitor → sauberer Abbruch mit Klartext.
            var ids = displays.Select(x => (Key: x.Key, Label: x.Friendly)).ToList();
            var (dstIdx, dstErr) = ResolveSelection(cfg.TargetKey, cfg.TargetLabel, cfg.TargetDisplay, ids, "目标");
            if (dstErr.Length != 0)
            {
                Log("启动已取消：" + dstErr);
                LastError = dstErr;
                return (SessionResult.Fatal, 0);
            }
            var dst = displays[dstIdx];
            string mode = cfg.ResolveOutputMode();
            string captureMode = cfg.ResolveCaptureMode();

            var featureLevels = new[] { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0 };
            if (captureMode == "window")
            {
                // Fenster-Quelle (WGC): gespeicherte Identität → aktuelles HWND. Fehlt das Fenster
                // (App nicht offen) → sauberer Abbruch mit Klartext, statt blind etwas zu spiegeln.
                var (hwnd, winErr) = WindowEnum.Resolve(cfg.WindowExe, cfg.WindowTitle);
                if (winErr.Length != 0 || hwnd == IntPtr.Zero)
                {
                    string e = winErr.Length != 0 ? winErr : "未选择窗口";
                    Log("启动已取消：" + e);
                    LastError = e;
                    return (SessionResult.Fatal, 0);
                }
                // Device auf dem ZIEL-Adapter (Present same-adapter); WGC liefert das Fensterbild
                // adapter-übergreifend über den DWM — genau das macht es Cross-GPU-robust.
                D3D11CreateDevice(dst.Adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, featureLevels,
                    out device, out context).CheckError();
                // HDR-Erkennung: hängt das Fenster (Mittelpunkt) auf einem HDR-Monitor? → Tonemap rollt Highlights.
                bool winHdr = false;
                if (GetWindowRect(hwnd, out RECT wr))
                {
                    int cx = (wr.Left + wr.Right) / 2, cy = (wr.Top + wr.Bottom) / 2;
                    foreach (var d in displays)
                        if (cx >= d.L && cx < d.R && cy >= d.T && cy < d.B) { winHdr = d.Hdr; break; }
                }
                Log($"来源 = 窗口“{cfg.WindowTitle}”({cfg.WindowExe})，目标 = 显示器 {dstIdx}（{dst.Name}），output_mode={mode}，layout={cfg.LayoutMode}，HDR={winHdr}");
                capture = new WindowCapture(device, hwnd, winHdr, cfg.ShowCursor);
            }
            else
            {
                // Monitor-Quelle (Desktop Duplication, duplication-gebunden) → Device auf QUELL-Adapter.
                var (srcIdx, srcErr) = ResolveSelection(cfg.SourceKey, cfg.SourceLabel, cfg.SourceDisplay, ids, "来源");
                if (srcErr.Length != 0)
                {
                    Log("启动已取消：" + srcErr);
                    LastError = srcErr;
                    return (SessionResult.Fatal, 0);
                }
                var src = displays[srcIdx];
                D3D11CreateDevice(src.Adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, featureLevels,
                    out device, out context).CheckError();
                Log($"来源 = 显示器 {srcIdx}（{src.Name}），目标 = 显示器 {dstIdx}（{dst.Name}），output_mode={mode}，layout={cfg.LayoutMode}");
                capture = new DuplicationCapture(device, src.Output);
            }

#if FAULT_INJECT_AFTER_CAPTURE
            // Nur fuer den automatisierten Ausnahmepfad-Test (siehe tests/fault_injection_check.ps1).
            // Im normalen Release-Build ist dieses Symbol nicht definiert und der Block verschwindet.
            throw new InvalidOperationException("故障注入：采集源创建后初始化失败。");
#endif

            // Fenstergeometrie nach output_mode (immer vom ZIEL-Display)
            bool windowed = mode == "windowed";
            int x, y, outW, outH; bool borderless;
            if (windowed)
            {
                x = 100; y = 100; outW = cfg.WindowWidth; outH = cfg.WindowHeight; borderless = false;
            }
            else
            {
                x = dst.L; y = dst.T; outW = dst.R - dst.L; outH = dst.B - dst.T; borderless = true;
            }

            Log("步骤：创建窗口…");
                window = new Win32Window(AppInfo.Name, x, y, outW, outH, borderless, cfg.HideTaskbarIcon);
            Log("步骤：创建渲染器/交换链…");
            int renderScale = cfg.ResolveRenderScale();
            int renderW = Math.Max(1, (int)Math.Round(outW * renderScale / 100.0, MidpointRounding.AwayFromZero));
            int renderH = Math.Max(1, (int)Math.Round(outH * renderScale / 100.0, MidpointRounding.AwayFromZero));
            renderer = new Renderer(factory, device, context, window.Hwnd, renderW, renderH, cfg.OutputBitDepth);
            Log($"采集 {capture.Width}x{capture.Height} HDR={capture.InputIsHdr} → 输出 {outW}x{outH}（{(cfg.OutputBitDepth >= 10 ? "10 位" : "8 位")}；"
                + $"镜像渲染 {renderW}x{renderH}，{renderScale}%；帧率上限 {(cfg.ResolveMaxFps() > 0 ? cfg.ResolveMaxFps() + " FPS" : "跟随 VSync")}；优先级 {cfg.ResolvePriorityMode()}）。");
            Log(capture.InputIsHdr
                ? $"来源为 HDR → 色调映射{(cfg.TonemapEnabled ? "已开启" : "已关闭")}（峰值 {cfg.SourcePeakNits:F0} nits，白点 {cfg.TargetPaperwhite:F0} nits）。"
                : "来源为 SDR → 原样直通，不进行色调映射（source_peak_nits/target_paperwhite 在此模式下不起作用）。");

            // 仅保留无边框全屏 + 可选鼠标锁定；独占全屏（exclusive）已移除。
            if (!windowed && mode == "fullscreen_block")
            {
                window.EnableCursorBlock(dst.L, dst.T, dst.R, dst.B);
                Log("已启用鼠标锁定（fullscreen_block）。");
            }

            // Ab hier wird wirklich gespiegelt → optional Bildschirm/Schlaf blockieren (Auto-Freigabe
            // beim Stop). Live umschaltbar: keep_awake wird im Hot-Reload unten nachgezogen.
            if (cfg.KeepAwake) { KeepAwakeBegin(); keepAwakeOn = true; }
            try { boost = PerformanceBoost.Apply(device, cfg.ResolvePriorityMode(), cfg.GpuRealtimeExperiment, Log); }
            catch (Exception ex) { Log("性能：优先级设置失败（继续正常运行）：" + ex.Message); }
            pacerTimer = CreateWaitableTimerExW(IntPtr.Zero, null, CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);

            bool lastSrcHdr = capture.InputIsHdr;
            int frame = 0;
            long framesRendered = 0;
            var sessionResult = SessionResult.Stopped;  // sauberer Default: Fenster zu / Stop()
            var sessionClock = Stopwatch.StartNew();
            // Leichtgewichtige 5-Sekunden-Telemetrie: zeigt bei einer weiteren Meldung sofort,
            // ob die Zeit in Acquire (Quelle), Render-Submission, Present (GPU/VSync) oder in
            // zu wenigen Quellframes steckt. Keine Datei-I/O pro Frame.
            long statWindowStart = Stopwatch.GetTimestamp();
            long statAcquireTicks = 0, statRenderTicks = 0, statPresentTicks = 0;
            long statMaxAcquire = 0, statMaxPresent = 0, statMaxGap = 0, lastFrameStart = 0;
            long statSlowTicks = 0, statObservedTicks = 0;
            long totalSlowTicks = 0, totalObservedTicks = 0;
            int statFrames = 0, statNewFrames = 0, statRepeats = 0, statEmpty = 0, statStutters = 0, totalStutters = 0;
            int statPresentSkips = 0, totalPresentSkips = 0;
            long statSlow30Ticks = 0, totalSlow30Ticks = 0;
            bool pathLogged = false;
            int requestedFps = cfg.ResolveMaxFps();
            int pacingFps = requestedFps;
            int pressureFrames = 0;
            double presentEwmaMs = -1;
            bool adaptiveReduced = false;
            bool presentPending = false;
            void LogPerfWindow(bool force)
            {
                long now = Stopwatch.GetTimestamp();
                double seconds = (now - statWindowStart) / (double)Stopwatch.Frequency;
                if (!force && seconds < 5.0) return;
                if (statFrames == 0) { statWindowStart = now; return; }
                double msPerTick = 1000.0 / Stopwatch.Frequency;
                double avgAcq = statNewFrames > 0 ? statAcquireTicks * msPerTick / statNewFrames : 0;
                double avgRender = statFrames > 0 ? statRenderTicks * msPerTick / statFrames : 0;
                double avgPresent = statFrames > 0 ? statPresentTicks * msPerTick / statFrames : 0;
                double below48 = statObservedTicks > 0 ? statSlowTicks * 100.0 / statObservedTicks : 0;
                double below30 = statObservedTicks > 0 ? statSlow30Ticks * 100.0 / statObservedTicks : 0;
                double stuttersPerMin = statStutters * 60.0 / Math.Max(0.001, seconds);
                bool lowTarget = pacingFps > 0 && pacingFps <= 40;
                string verdict = lowTarget
                    ? ((100 - below30) >= 95.0 && statFrames / Math.Max(0.001, seconds) >= 30.0 ? "高负载达标" : "未达标")
                    : (below48 <= 5.0 && stuttersPerMin < 1.0 ? "达标" : "未达标");
                Log($"性能指标（{seconds:F1} 秒，{verdict}，当前目标 {(pacingFps > 0 ? pacingFps + "FPS" : "跟随VSync")}）：输出 {statFrames} 帧 = {statFrames / Math.Max(0.001, seconds):F1} FPS；"
                    + $"新画面 {statNewFrames} 帧、重复上一画面 {statRepeats} 帧、尚无新画面 {statEmpty} 次；"
                    + $"非阻塞Present暂未接收而跳过 {statPresentSkips} 次；"
                    + $"≥48FPS时间 {100 - below48:F1}%、≥30FPS时间 {100 - below30:F1}%；卡顿(间隔>33.3ms) {statStutters} 次 = {stuttersPerMin:F1} 次/分钟；"
                    + $"最大间隔 {statMaxGap * msPerTick:F1} ms；"
                    + $"平均 获取 {avgAcq:F2} / 渲染提交 {avgRender:F2} / Present {avgPresent:F2} ms，最大 获取 {statMaxAcquire * msPerTick:F1} / Present {statMaxPresent * msPerTick:F1} ms；"
                    + "采集 安全拷贝快照（源帧已立即释放）。");
                statWindowStart = now;
                statAcquireTicks = statRenderTicks = statPresentTicks = 0;
                statMaxAcquire = statMaxPresent = statMaxGap = 0;
                statSlowTicks = statObservedTicks = 0;
                statSlow30Ticks = 0;
                statFrames = statNewFrames = statRepeats = statEmpty = statStutters = statPresentSkips = 0;
            }
            void CheckGpuRealtimeStall(double gapMs)
            {
                if (boost != null && boost.GpuRealtimeExperimentActive && gapMs > 750.0)
                    boost.AbortGpuRealtime($"RealTime实验仍出现 {gapMs:F0}ms 输出停顿", Log);
            }
            void CheckGpuRealtimeSkipPressure()
            {
                if (boost != null && boost.GpuRealtimeExperimentActive && statPresentSkips >= 20)
                    boost.AbortGpuRealtime("RealTime实验下Present连续被跳过20次，未能稳定呈现", Log);
            }

            while (window.Running && !_stop)
            {
                window.PumpMessages();
                try { boost?.PulseGpuRealtime(Log); } catch { }

                // Einstellungen werden bewusst NICHT mehr in die laufende Session hot-reloaded.
                // Die Settings-UI persistiert erst beim Speichern und fragt dann nach einem
                // Neustart der gesamten Software. Bei "Nein" bleibt diese Session alt; der neue
                // Entwurf wird ausschliesslich beim naechsten App-Start geladen. Dadurch kann
                // eine gespeicherte, aber abgelehnte Aenderung die laufende Wiedergabe niemals
                // mid-session veraendern (auch nicht MaxFPS/Prioritaet/Tonemapping).

                // HDR am Monitor an/aus im Betrieb nachziehen (ca. alle 256 Frames). Ohne das rechnet
                // der Shader nach einem Umschalten mit der falschen Quell-Kennlinie weiter: HDR-Quelle
                // als SDR = ausgefressen, SDR-Quelle als HDR = zu dunkel.
                if ((frame & 255) == 0)
                {
                    capture.RefreshSourceState();
                    if (capture.InputIsHdr != lastSrcHdr)
                    {
                        lastSrcHdr = capture.InputIsHdr;
                        Log(lastSrcHdr
                            ? "来源已切换为 HDR → 启用色调映射。"
                            : "来源已切换为 SDR → 原样直通，不进行色调映射。");
                    }
                }

                long frameStartTicks = Stopwatch.GetTimestamp();
                if (presentPending)
                {
                    // Der zuletzt gezeichnete Backbuffer wartet noch auf Annahme durch DXGI.
                    // Keinen neuen Frame zeichnen/kopieren: nur denselben Backbuffer erneut
                    // nicht-blockierend Presenten, bis die GPU ihn annimmt. So bleibt der
                    // Renderthread auch unter extremer GPU-Konkurrenz ansprechbar.
                    long retryStartTicks = frameStartTicks;
                    bool retried = renderer.Present(cfg.Vsync, true);
                    long retryDoneTicks = Stopwatch.GetTimestamp();
                    long retryTicks = retryDoneTicks - retryStartTicks;
                    statPresentTicks += retryTicks;
                    if (retryTicks > statMaxPresent) statMaxPresent = retryTicks;
                    if (retried)
                    {
                        presentPending = false;
                        framesRendered++;
                        statFrames++;
                        double retryMs = retryTicks * 1000.0 / Stopwatch.Frequency;
                        presentEwmaMs = presentEwmaMs < 0 ? retryMs : presentEwmaMs * 0.75 + retryMs * 0.25;
                        if (lastFrameStart != 0)
                        {
                            long gap = retryDoneTicks - lastFrameStart;
                            if (gap > statMaxGap) statMaxGap = gap;
                            statObservedTicks += gap;
                            totalObservedTicks += gap;
                            double gapMs = gap * 1000.0 / Stopwatch.Frequency;
                            CheckGpuRealtimeStall(gapMs);
                            if (gapMs > 1000.0 / 48.0) { statSlowTicks += gap; totalSlowTicks += gap; }
                            if (gapMs > 1000.0 / 30.0) { statStutters++; totalStutters++; statSlow30Ticks += gap; totalSlow30Ticks += gap; }
                        }
                        lastFrameStart = retryDoneTicks;
                    }
                    else
                    {
                        statPresentSkips++;
                        totalPresentSkips++;
                        CheckGpuRealtimeSkipPressure();
                        if (cfg.NonBlockingPresent && cfg.AdaptivePacing && requestedFps > 40 && !adaptiveReduced)
                        {
                            pressureFrames += 4;
                            if (pressureFrames >= 8)
                            {
                                adaptiveReduced = true;
                                pacingFps = 40;
                                pressureFrames = 0;
                                Log($"性能：非阻塞Present连续暂未接收（DO_NOT_WAIT跳过，GPU压力），自动把输出目标从 {requestedFps} 降到 40 FPS；本次会话保持，重启镜像恢复。");
                            }
                        }
                    }
                    PaceFrame(pacingFps, frameStartTicks, pacerTimer);
                    LogPerfWindow(false);
                    continue;
                }
                bool acquired;
                // Nicht blockierend pollen: der Ausgabetakt bleibt fest (Default 60 Hz), auch
                // wenn die Quelle gerade weniger neue Bilder liefert. Ist bereits ein Sicherheits-
                // Snapshot vorhanden, wird dieser bei fehlendem neuen Bild wiederholt ausgegeben.
                // Genau das entkoppelt die Bildausgabe von den ungleichmaessigen DWM/Spiel-Frames.
                try { acquired = capture.TryAcquire(context, 0); }
                catch (Exception ex)
                {
                    // ACCESS_LOST o.ä. → erst schnelle Wiederherstellung der Quelle (transienter Fall).
                    Log("画面来源丢失（" + ex.Message + "），正在重建。");
                    if (!TryRecoverCapture(capture))
                    {
                        // Bleibt sie tot (z.B. Device verloren, Cross-Adapter) → KEIN Weiterspinnen,
                        // sondern Session abbrechen → Supervisor baut die ganze Kette neu.
                        Log("桌面复制恢复失败 → 完整重建渲染链。");
                        sessionResult = SessionResult.Lost;
                        break;
                    }
                    continue;  // frische Duplication → nächste Runde sauber neu acquiren
                }

                long acquireDoneTicks = Stopwatch.GetTimestamp();
                if (capture.Srv is null)
                {
                    // Noch kein erstes Bild: kurze Pause statt CPU-Spin. Sobald ein Snapshot da ist,
                    // wird unten jeder Ausgabetakt gerendert (echtes Bild oder letztes Bild wiederholt).
                    statEmpty++;
                    if (acquired) statNewFrames++;
                    Thread.Sleep(1);
                    LogPerfWindow(false);
                    continue;
                }

                if (acquired)
                {
                    statNewFrames++;
                    long acquireTicks = acquireDoneTicks - frameStartTicks;
                    statAcquireTicks += acquireTicks;
                    if (acquireTicks > statMaxAcquire) statMaxAcquire = acquireTicks;
                }
                else statRepeats++;

                long renderStartTicks = Stopwatch.GetTimestamp();
                long renderDoneTicks, presentDoneTicks;
                renderer.Render(capture, cfg);
                renderDoneTicks = Stopwatch.GetTimestamp();
                bool presented = renderer.Present(cfg.Vsync, cfg.NonBlockingPresent);
                presentDoneTicks = Stopwatch.GetTimestamp();
                if (!pathLogged)
                {
                    pathLogged = true;
                    Log($"性能：采集路径=安全拷贝快照（独立纹理，立即释放源帧；已回退曾引起白闪的零拷贝试验）；输出采用固定节拍，来源缺帧时重复上一张；使用DXGI默认呈现队列；非阻塞Present={cfg.NonBlockingPresent}（DO_NOT_WAIT）。");
                }
                statRenderTicks += renderDoneTicks - renderStartTicks;
                statPresentTicks += presentDoneTicks - renderDoneTicks;
                if (presentDoneTicks - renderDoneTicks > statMaxPresent) statMaxPresent = presentDoneTicks - renderDoneTicks;
                if (presented)
                {
                    framesRendered++;
                    statFrames++;
                    double presentMs = (presentDoneTicks - renderDoneTicks) * 1000.0 / Stopwatch.Frequency;
                    presentEwmaMs = presentEwmaMs < 0 ? presentMs : presentEwmaMs * 0.75 + presentMs * 0.25;
                    if (cfg.AdaptivePacing && requestedFps > 40 && !adaptiveReduced)
                    {
                        if (presentEwmaMs > 5.5) pressureFrames++;
                        else pressureFrames = Math.Max(0, pressureFrames - 2);
                        if (pressureFrames >= 8)
                        {
                            adaptiveReduced = true;
                            pacingFps = 40;
                            pressureFrames = 0;
                            Log($"性能：检测到持续GPU压力（Present平滑耗时 {presentEwmaMs:F1} ms），自动把输出目标从 {requestedFps} 降到 40 FPS 以保持平滑；本次会话保持，重启镜像恢复。");
                        }
                    }
                    if (lastFrameStart != 0)
                    {
                        long gap = presentDoneTicks - lastFrameStart;
                        if (gap > statMaxGap) statMaxGap = gap;
                        statObservedTicks += gap;
                        totalObservedTicks += gap;
                        double gapMs = gap * 1000.0 / Stopwatch.Frequency;
                        CheckGpuRealtimeStall(gapMs);
                        if (gapMs > 1000.0 / 48.0)
                        {
                            statSlowTicks += gap;
                            totalSlowTicks += gap;
                        }
                        if (gapMs > 1000.0 / 30.0)
                        {
                            statStutters++;
                            totalStutters++;
                            statSlow30Ticks += gap;
                            totalSlow30Ticks += gap;
                        }
                    }
                    lastFrameStart = presentDoneTicks;
                }
                else
                {
                    // DXGI_ERROR_WAS_STILL_DRAWING: Backbuffer bleibt ausstehend. Nicht als
                    // Ausgabeframe zaehlen und keinen neuen Frame zeichnen, bis Retry klappt.
                    presentPending = true;
                    statPresentSkips++;
                    totalPresentSkips++;
                    CheckGpuRealtimeSkipPressure();
                    if (cfg.NonBlockingPresent && cfg.AdaptivePacing && requestedFps > 40 && !adaptiveReduced)
                    {
                        pressureFrames += 4;
                        if (pressureFrames >= 8)
                        {
                            adaptiveReduced = true;
                            pacingFps = 40;
                            pressureFrames = 0;
                            Log($"性能：非阻塞Present暂未接收（DO_NOT_WAIT跳过，GPU压力），自动把输出目标从 {requestedFps} 降到 40 FPS；本次会话保持，重启镜像恢复。");
                        }
                    }
                }
                PaceFrame(pacingFps, frameStartTicks, pacerTimer);
                LogPerfWindow(false);
            }

            LogPerfWindow(true);
            double sessionSec = Math.Max(0.001, sessionClock.Elapsed.TotalSeconds);
            double sessionBelow48 = totalObservedTicks > 0 ? totalSlowTicks * 100.0 / totalObservedTicks : 0;
            double sessionBelow30 = totalObservedTicks > 0 ? totalSlow30Ticks * 100.0 / totalObservedTicks : 0;
            Log($"本次渲染 {framesRendered} 帧，用时 {sessionSec:F1} 秒，平均 {framesRendered / sessionSec:F1} FPS；"
                + $"≥48FPS时间 {100 - sessionBelow48:F1}%、≥30FPS时间 {100 - sessionBelow30:F1}%，卡顿(间隔>33.3ms) {totalStutters} 次 = {totalStutters * 60.0 / sessionSec:F2} 次/分钟；"
                + $"非阻塞Present跳过 {totalPresentSkips} 次。");
            Log(sessionResult == SessionResult.Lost
                ? "渲染会话已丢失，正在清理资源以重新初始化。"
                : "渲染已结束，正在清理资源。");
            return (sessionResult, framesRendered);
        }
        finally
        {
            // Jede Teilressource einzeln und null-sicher freigeben: der Aufbau kann an jeder
            // Stelle werfen (z.B. schon nach der Duplication, aber vor dem ersten Frame).
            // Reihenfolge beibehalten: Fenster zuletzt vor Device/Freigabe; die Capture
            // haelt Output/Device-Referenzen.
            try { boost?.Dispose(); } catch { }
            if (pacerTimer != IntPtr.Zero) { try { CloseHandle(pacerTimer); } catch { } pacerTimer = IntPtr.Zero; }
            if (keepAwakeOn) { try { KeepAwakeEnd(); } catch { } }
            if (window is not null)
            {
                try { window.DisableCursorBlock(); } catch { }
            }
            try { capture?.Dispose(); } catch { }
            try { renderer?.Dispose(); } catch { }
            try { window?.Destroy(); } catch { }
            try { context?.Dispose(); } catch { }
            try { device?.Dispose(); } catch { }
            foreach (var disp in displays) { try { disp.Output.Dispose(); } catch { } }
            foreach (var ad in adapters) { try { ad.Dispose(); } catch { } }
            try { factory.Dispose(); } catch { }
        }
    }

    /// <summary>Zusaetzlicher Frame-Pacer fuer max_fps &gt; 0. VSync bleibt unberuehrt; die
    /// Wartezeit ist unterbrechbar, damit Stop() sofort reagiert. Die letzten Millisekunden
    /// werden fein nachgewartet, damit 30/45/60 FPS nicht durch die Sleep-Zeitscheibe flattern.</summary>
    private void PaceFrame(int maxFps, long frameStartTicks, IntPtr highResTimer)
    {
        if (maxFps <= 0) return;
        double budgetMs = 1000.0 / maxFps;
        while (!_stop)
        {
            double elapsedMs = (Stopwatch.GetTimestamp() - frameStartTicks) * 1000.0 / Stopwatch.Frequency;
            double remainingMs = budgetMs - elapsedMs;
            if (remainingMs <= 0.0) break;
            if (remainingMs > 0.08 && highResTimer != IntPtr.Zero)
            {
                // Negative DueTime = relative in 100-ns units. High-resolution waitable timers
                // (Win10 1803+) vermeiden die klassische 15,6-ms-Sleep-Ueberziehung, die ein
                // 60-FPS-Limit sonst faktisch auf ~50 FPS druecken wuerde.
                long due = -Math.Max(1L, (long)(remainingMs * 10000.0));
                if (SetWaitableTimer(highResTimer, ref due, 0, IntPtr.Zero, IntPtr.Zero, false))
                {
                    WaitForSingleObject(highResTimer, (uint)Math.Min(250, Math.Ceiling(remainingMs) + 10));
                    continue;
                }
            }
            if (remainingMs > 2.0) Thread.Sleep((int)Math.Min(remainingMs - 1.0, 10.0));
            else if (remainingMs > 0.25) Thread.Yield();
            else Thread.SpinWait(32);
        }
    }

    private DateTime SafeWriteTime()
    {
        try { return File.GetLastWriteTimeUtc(ConfigPath); } catch { return DateTime.MinValue; }
    }

    // ── Schlafmodus / Monitor-Abschaltung verhindern, solange gespiegelt wird ──
    // Wie ein Videoplayer: ES_DISPLAY_REQUIRED haelt den Bildschirm an, ES_SYSTEM_REQUIRED
    // verhindert das Einschlafen des Rechners. ES_CONTINUOUS macht den Zustand dauerhaft,
    // bis wir ihn (auf DEMSELBEN Thread) wieder zuruecknehmen. Beendet der Thread, faellt der
    // Zustand automatisch zurueck — ein gestopptes/abgestuerztes Mirroring blockiert also nie.
    [Flags]
    private enum ExecutionState : uint
    {
        Continuous = 0x80000000,
        SystemRequired = 0x00000001,
        DisplayRequired = 0x00000002,
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

    private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 0x00000002;
    private const uint TIMER_ALL_ACCESS = 0x001F0003;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWaitableTimerExW(IntPtr attrs, string? name, uint flags, uint access);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(IntPtr timer, ref long dueTime, int periodMs, IntPtr completion, IntPtr arg, bool resume);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    // Fensterrechteck (für die HDR-Erkennung im Fenster-Capture-Modus: auf welchem Monitor liegt es?).
    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private void KeepAwakeBegin()
    {
        var r = SetThreadExecutionState(
            ExecutionState.Continuous | ExecutionState.SystemRequired | ExecutionState.DisplayRequired);
        Log(r == 0 ? "警告：阻止睡眠/熄屏失败（SetThreadExecutionState）。"
                   : "已阻止睡眠和关闭显示器（镜像运行中）。");
    }

    private void KeepAwakeEnd()
    {
        // Nur ES_CONTINUOUS = Anforderungen zuruecknehmen, normales Energieverhalten wieder erlauben.
        SetThreadExecutionState(ExecutionState.Continuous);
        Log("已恢复系统正常的睡眠/熄屏策略。");
    }

    // ── Display-Enumeration ohne laufendes Rendern (GUI-Dropdowns + Agent) ──
    public static List<DisplayInfo> EnumerateDisplays()
    {
        var result = new List<DisplayInfo>();
        var meta = MonitorNames.GetMonitorMeta();  // \\.\DISPLAYx → {Friendly, DevicePath}
        IDXGIFactory2? factory = null;
        try
        {
            factory = CreateDXGIFactory2<IDXGIFactory2>(false);
            for (uint a = 0; ; a++)
            {
                if (factory.EnumAdapters1(a, out IDXGIAdapter1? ad).Failure || ad is null) break;
                string adName = ad.Description1.Description;
                for (uint o = 0; ; o++)
                {
                    if (ad.EnumOutputs(o, out IDXGIOutput? outp).Failure || outp is null) break;
                    var o6 = outp.QueryInterface<IDXGIOutput6>();
                    var d = o6.Description1;
                    bool hdr = d.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020
                            || d.ColorSpace == ColorSpaceType.RgbFullG10NoneP709;
                    var dc = d.DesktopCoordinates;
                    meta.TryGetValue(d.DeviceName, out var mm);
                    string friendlyName = mm.Friendly ?? "";
                    result.Add(new DisplayInfo
                    {
                        Index = result.Count,
                        Name = d.DeviceName,
                        Friendly = friendlyName,
                        Key = MakeKey(mm.DevicePath ?? "", friendlyName, d.DeviceName),
                        Resolution = $"{dc.Right - dc.Left}x{dc.Bottom - dc.Top}",
                        Hdr = hdr,
                        Adapter = adName,
                        Left = dc.Left, Top = dc.Top, Right = dc.Right, Bottom = dc.Bottom,
                    });
                    o6.Dispose();
                    outp.Dispose();
                }
                ad.Dispose();
            }
        }
        catch { /* leere Liste = keine Displays ermittelbar */ }
        finally { factory?.Dispose(); }
        return result;
    }
}
