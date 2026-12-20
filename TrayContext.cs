using System.Diagnostics;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace RitschyMirror;

/// <summary>
/// Tray-Host: die App startet beim Login, wartet idle im Tray und spiegelt rein lokal.
/// "Mirror starten" beginnt das Rendern, "Mirror stoppen" beendet es — die App bleibt im
/// Tray erreichbar. Loest die fruehere Session-0-Scheduled-Task-Kruecke
/// (laeuft in der interaktiven Session → immer Display-Zugriff).
/// </summary>
public sealed class TrayContext : ApplicationContext
{
    private readonly string _baseDir;
    private readonly string _appSettingsPath;
    private readonly MirrorEngine _engine;
    private readonly AppSettings _app;

    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _toggleItem;
    private readonly System.Windows.Forms.Timer _uiTimer;
    private SettingsForm? _settings;

    private readonly Icon _iconOn;       // Tray grün = Mirror läuft
    private readonly Icon _iconOff;      // Tray rot  = Mirror gestoppt
    private bool? _lastRunning;          // nur bei Statuswechsel Icon tauschen

    // Single-Instance: zweite Instanz signalisiert hierüber „Einstellungen zeigen".
    private EventWaitHandle? _showEvent;
    private RegisteredWaitHandle? _showReg;
    private readonly Control _marshal = new();  // UI-Thread-Marshaling (Handle-Anker)

    public TrayContext(string[]? args = null)
    {
        _baseDir = AppContext.BaseDirectory;
        _appSettingsPath = Path.Combine(_baseDir, "app_settings.json");
        _app = AppSettings.Load(_appSettingsPath);
        _engine = new MirrorEngine(_baseDir);

        _iconOn = AppIcon.LoadStatus(running: true);
        _iconOff = AppIcon.LoadStatus(running: false);
        _ = _marshal.Handle;  // erzwingt Handle-Erzeugung für Cross-Thread-BeginInvoke

        _toggleItem = new ToolStripMenuItem("开始镜像", null, (_, _) => ToggleMirror());
        var menu = new ContextMenuStrip();
        menu.Items.Add(_toggleItem);
        menu.Items.Add(new ToolStripMenuItem("设置…", null, (_, _) => OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem("打开日志", null, (_, _) => OpenLog()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => Quit()));

        _tray = new NotifyIcon
        {
            Icon = _iconOff,
            Text = AppInfo.Name,
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.DoubleClick += (_, _) => OpenSettings();

        // Single-Instance: auf das „Einstellungen zeigen"-Signal einer zweiten Instanz lauschen.
        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowSettingsEvent);
            _showReg = ThreadPool.RegisterWaitForSingleObject(
                _showEvent, (_, _) => { try { _marshal.BeginInvoke((Action)OpenSettings); } catch { } },
                null, -1, executeOnlyOnce: false);
        }
        catch { /* ohne Signalisierung läuft die App trotzdem (Single-Instance via Mutex greift weiter) */ }

        if (_app.AutostartMirror)
        {
            var err = _engine.Preflight();
            if (err == null) _engine.Start();
            else _engine.Log("已跳过启动时自动镜像：" + err);
        }

        // Menue-/Tooltip-Status aktuell halten
        _uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        _uiTimer.Tick += (_, _) => RefreshUi();
        _uiTimer.Start();
        RefreshUi();

        // Direkt die Einstellungen oeffnen (z.B. eigene „Einstellungen"-Verknuepfung / Test).
        if (args != null && Array.Exists(args, a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
            OpenSettings();
    }

    private void ToggleMirror()
    {
        if (_engine.IsRunning)
        {
            _engine.Stop();
        }
        else
        {
            var err = _engine.Preflight();
            if (err != null)
            {
                _tray.ShowBalloonTip(4000, AppInfo.Name, err + "。", ToolTipIcon.Warning);
                RefreshUi();
                return;
            }
            _engine.Start();
        }
        RefreshUi();
    }

    private void OpenSettings()
    {
        if (_settings is { IsDisposed: false })
        {
            if (_settings.WindowState == FormWindowState.Minimized)
                _settings.WindowState = FormWindowState.Normal;
            _settings.Show();
            _settings.Activate();
            return;
        }
        _settings = new SettingsForm(_engine, _appSettingsPath, _app, RestartApplication);
        _settings.FormClosed += (_, _) => _settings = null;
        _settings.Show();
    }

    private void OpenLog()
    {
        try
        {
            if (!File.Exists(_engine.LogPath)) File.WriteAllText(_engine.LogPath, "");
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{_engine.LogPath}\"") { UseShellExecute = true });
        }
        catch (Exception ex) { _engine.Log("打开日志失败：" + ex.Message); }
    }

    private void RefreshUi()
    {
        bool running = _engine.IsRunning;
        _toggleItem.Text = running ? "停止镜像" : "开始镜像";
        _tray.Text = $"{AppInfo.Name} — {(running ? "运行中" : "空闲")}";
        if (_lastRunning != running)  // Tray-Icon grün/rot nur bei Statuswechsel tauschen
        {
            _lastRunning = running;
            _tray.Icon = running ? _iconOn : _iconOff;
        }
    }

    private void Quit()
    {
        _uiTimer.Stop();
        try { _showReg?.Unregister(null); } catch { }
        try { _showEvent?.Dispose(); } catch { }
        try { _engine.Stop(); } catch { }
        _tray.Visible = false;
        _tray.Dispose();
        try { _marshal.Dispose(); } catch { }
        ExitThread();
    }

    /// <summary>Vollstaendiger Software-Neustart (nicht nur Mirror-Restart): wartet extern auf das
    /// Ende dieser Instanz, damit Mutex/Tray/GPU-Session sauber freigegeben sind, und startet
    /// dann dieselbe EXE mit den neu gespeicherten Einstellungen.</summary>
    public void RestartApplication()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法解析当前exe路径");
        var psi = new ProcessStartInfo
        {
            FileName = exe, UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory,
        };
        psi.ArgumentList.Add("--restart-after-exit");
        psi.ArgumentList.Add(Environment.ProcessId.ToString());
        psi.ArgumentList.Add(exe);
        var helper = Process.Start(psi) ?? throw new InvalidOperationException("无法启动重启助手");
        try { helper.PriorityClass = ProcessPriorityClass.Normal; } catch { }
        Quit();
    }
}
