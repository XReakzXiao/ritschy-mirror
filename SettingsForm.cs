using Microsoft.Win32;
using System.Drawing;
using System.Windows.Forms;

namespace RitschyMirror;

/// <summary>
/// Lokale Einstellungs-GUI — dieselben Parameter, die sonst remote ueber das Cockpit
/// gestellt werden. Alle Aenderungen sind ein lokaler Entwurf und werden erst beim
/// Speichern ueber die unteren Buttons/Fensterschliessen persistiert. Die Dateien werden
/// NICHT mehr in die laufende Session hot-reloaded: sie gelten erst nach Neustart der
/// gesamten Software. Nach dem Speichern fragt die Oberflaeche, ob sofort neu gestartet
/// werden soll; bei "Nein" laeuft die alte Session unveraendert weiter.
///
/// Layout bewusst MANUELL (Location/Size, scrollbares Panel) — verschachtelte
/// AutoSize-Container (FlowLayout→GroupBox→TableLayout) kollabierten auf Hoehe 0.
/// </summary>
public sealed class SettingsForm : Form
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = AppInfo.Name;
    private const int LX = 16, CX = 230, VX = 500, ROW = 32;

    private readonly MirrorEngine _engine;
    private readonly string _appSettingsPath;
    private readonly AppSettings _app;
    private readonly Action _restartApplication;
    private MirrorConfig _cfg;
    private bool _loading;
    private bool _dirty;
    private bool _allowClose;
    private bool _restarting;
    private bool _loginAutostart;

    private readonly Panel _panel;
    private int _y = 12;
    private ComboBox _srcCombo = null!, _dstCombo = null!;
    private ComboBox _modeCombo = null!, _winCombo = null!;
    private List<DisplayInfo> _displays = new();
    private List<WindowInfo> _windows = new();

    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    public SettingsForm(MirrorEngine engine, string appSettingsPath, AppSettings app, Action restartApplication)
    {
        _engine = engine; _appSettingsPath = appSettingsPath; _restartApplication = restartApplication;
        // Entwurf: die vom Tray gehaltene AppSettings-Instanz darf sich erst bei Uebernahme aendern.
        _app = new AppSettings { AutostartMirror = app.AutostartMirror };
        _loginAutostart = IsLoginAutostart();
        _cfg = MirrorConfig.Load(engine.ConfigPath);
        _cfg.OutputMode = _cfg.ResolveOutputMode();  // legacy "exclusive" -> fullscreen_block
        _cfg.RenderScale = _cfg.ResolveRenderScale();
        _cfg.MaxFps = _cfg.ResolveMaxFps();
        _cfg.PriorityMode = _cfg.ResolvePriorityMode();

        Text = $"{AppInfo.Name} — 设置  v{AppInfo.Version}";
        Icon = AppIcon.Load(small: false);
        ShowInTaskbar = !_cfg.HideTaskbarIcon;
        if (_cfg.HideTaskbarIcon) MinimizeBox = false;
        ClientSize = new Size(620, 780);
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(520, 420);
        // Auf kleinen/kurzen Bildschirmen nie höher als der Arbeitsbereich — sonst rutscht die
        // untere Button-Leiste (Schließen) aus dem sichtbaren Fenster.
        var wa = Screen.PrimaryScreen?.WorkingArea;
        if (wa is { } a && Height > a.Height - 16) Height = a.Height - 16;

        _panel = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8) };
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = SystemColors.ControlLight };
        Controls.Add(_panel);
        Controls.Add(bottom);

        _loading = true;
        BuildSourceTarget();
        BuildImage();
        BuildPerformance();
        BuildCrop();
        BuildConnection();
        BuildAbout();
        _loading = false;

        var start = new Button { Text = "开始 / 停止", Location = new Point(12, 9), Width = 135, Height = 30 };
        start.Click += (_, _) =>
        {
            if (!HandlePendingBeforeAction()) return;
            if (_engine.IsRunning) _engine.Stop(); else StartWithCheck();
        };
        var restart = new Button { Text = "重启软件（应用设置）", Location = new Point(153, 9), Width = 190, Height = 30 };
        restart.Click += (_, _) => RequestSoftwareRestart();
        var close = new Button { Text = "关闭", Location = new Point(496, 9), Width = 112, Height = 30 };
        close.Click += (_, _) => Close();
        bottom.Controls.AddRange(new Control[] { start, restart, close });
    }

    /// <summary>Start mit Vorab-Check — bei fehlendem Quell-/Ziel-Monitor klare Meldung statt
    /// still den falschen Bildschirm zu spiegeln.</summary>
    private void StartWithCheck()
    {
        var err = _engine.Preflight();
        if (err != null)
        {
            MessageBox.Show(this, err + "。", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _engine.Start();
    }

    // ── Persistenz ────────────────────────────────────────────────────────
    private void SaveCfg() => MarkDirty();
    private void SaveApp() => MarkDirty();

    private void MarkDirty()
    {
        if (_loading || _dirty) return;
        _dirty = true;
        UpdateTitle();
    }

    private void UpdateTitle()
    {
        Text = $"{AppInfo.Name} — 设置  v{AppInfo.Version}";
        if (_dirty) Text += "  *（待保存：重启软件后生效）";
        else if (File.Exists(_engine.ConfigPath)) Text += "  （已保存：下次启动生效）";
    }

    /// <summary>Speichert den Entwurf; die laufende Session wird wegen deaktiviertem Hot-Reload
    /// erst nach einem echten Software-Neustart geaendert. Rueckgabe false = Speicherfehler.</summary>
    private bool PersistDraft()
    {
        try
        {
            _cfg.Save(_engine.ConfigPath);
            _app.Save(_appSettingsPath);
            if (_loginAutostart != IsLoginAutostart()) ApplyLoginAutostart(_loginAutostart);
            _dirty = false;
            UpdateTitle();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存设置失败：" + ex.Message + "\r\n本次不会应用任何新设置。", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    /// <summary>Speichert und fragt nach einem Neustart der GESAMTEN Software.
    /// true = Neustart wurde gerade angestossen. false = kein Neustart (bei "Nein" bleibt die
    /// alte laufende Session unveraendert; der gespeicherte Entwurf gilt beim naechsten Start).</summary>
    private bool SaveAndAskRestart()
    {
        if (!PersistDraft()) return false;
        var r = MessageBox.Show(this,
            "所有设置已保存。\r\n\r\n这些修改需要重启整个 RitschyMirrorZHCN 软件后才会生效。\r\n是否立即重启软件？\r\n\r\n【是】立即退出当前软件并重新启动，应用新设置。\r\n【否】本次不应用：继续使用当前运行中的旧设置；下次启动软件时自动应用。",
            "需要重启软件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (r != DialogResult.Yes) return false;
        TriggerRestart();
        return true;
    }

    private void TriggerRestart()
    {
        if (_restarting) return;
        _restarting = true;
        _allowClose = true;
        Close();
        try { _restartApplication(); }
        catch (Exception ex)
        {
            _restarting = false;
            MessageBox.Show(this, "立即重启失败：" + ex.Message + "\r\n设置已保存，请手动退出并重新打开软件。", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>Behandelt die unteren Aktionsbuttons bei ausstehendem Entwurf gleichartig.
    /// Rueckgabe true = mit der alten/aktuellen Session fortfahren; false = Neustart laeuft.</summary>
    private bool HandlePendingBeforeAction()
    {
        if (!_dirty) return true;
        return !SaveAndAskRestart();
    }

    private void RequestSoftwareRestart()
    {
        if (_dirty)
        {
            SaveAndAskRestart();
            return;
        }
        var r = MessageBox.Show(this,
            "是否立即重启整个 RitschyMirrorZHCN 软件？\r\n\r\n当前镜像会先正常停止，新进程会重新加载已保存的设置。",
            "重启软件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
        if (r == DialogResult.Yes) TriggerRestart();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_dirty && !_allowClose)
        {
            e.Cancel = true;
            if (SaveAndAskRestart()) return;
            // Auch bei "Nein" wurde der Entwurf gespeichert; Fenster schliessen, Session bleibt alt.
            _allowClose = true;
            BeginInvoke((Action)Close);
            return;
        }
        base.OnFormClosing(e);
    }

    // ── Layout-Helfer (manuell, y-Cursor) ────────────────────────────────
    private void Header(string text)
    {
        _y += 8;
        _panel.Controls.Add(new Label { Text = text, Location = new Point(LX - 4, _y), AutoSize = true, Font = new Font(Font, FontStyle.Bold) });
        _y += 24;
    }

    private void Lbl(string text) =>
        _panel.Controls.Add(new Label { Text = text, Location = new Point(LX, _y + 4), AutoSize = true });

    private void Note(string text)
    {
        _panel.Controls.Add(new Label { Text = text, Location = new Point(LX, _y), AutoSize = true, ForeColor = Color.DimGray });
        _y += 22;
    }

    private sealed class Choice
    {
        public string Value { get; }
        public string Label { get; }
        public Choice(string value, string label) { Value = value; Label = label; }
        public override string ToString() => Label;
    }

    private static Choice[] Choices(params (string Value, string Label)[] items) =>
        items.Select(i => new Choice(i.Value, i.Label)).ToArray();

    private static void SelectChoice(ComboBox combo, string value)
    {
        combo.SelectedItem = combo.Items.Cast<Choice>()
            .FirstOrDefault(c => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase));
    }

    private ComboBox ComboRow(string label, Choice[] items, string current, Action<string> set)
    {
        Lbl(label);
        var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(CX, _y), Width = 250 };
        c.Items.AddRange(items);
        c.SelectedItem = items.FirstOrDefault(i => string.Equals(i.Value, current, StringComparison.OrdinalIgnoreCase))
                         ?? (items.Length > 0 ? items[0] : null);
        c.SelectedIndexChanged += (_, _) => { if (!_loading && c.SelectedItem is Choice choice) { set(choice.Value); SaveCfg(); } };
        _panel.Controls.Add(c);
        _y += ROW;
        return c;
    }

    private void FloatRow(string label, float min, float max, float val, string fmt, Action<float> set)
    {
        Lbl(label);
        var tb = new TrackBar { Minimum = 0, Maximum = 1000, TickStyle = TickStyle.None, Location = new Point(CX, _y - 4), Width = 260 };
        var vl = new Label { Location = new Point(VX, _y + 4), AutoSize = true, Text = val.ToString(fmt) };
        int ToTick(float v) => (int)Math.Round((v - min) / (max - min) * 1000);
        float ToVal(int t) => min + (max - min) * t / 1000f;
        tb.Value = Math.Clamp(ToTick(val), 0, 1000);
        tb.Scroll += (_, _) => { float v = ToVal(tb.Value); vl.Text = v.ToString(fmt); if (!_loading) { set(v); SaveCfg(); } };
        _panel.Controls.Add(tb); _panel.Controls.Add(vl);
        _y += 42;
    }

    private NumericUpDown NumRow(string label, decimal min, decimal max, decimal val, decimal step, int dec, Action<decimal> set, bool app = false)
    {
        Lbl(label);
        var n = new NumericUpDown { Location = new Point(CX, _y), Width = 110, Minimum = min, Maximum = max, Value = Math.Clamp(val, min, max), Increment = step, DecimalPlaces = dec };
        n.ValueChanged += (_, _) => { if (!_loading) { set(n.Value); if (app) SaveApp(); else SaveCfg(); } };
        _panel.Controls.Add(n);
        _y += ROW;
        return n;
    }

    private CheckBox CheckRow(string label, bool val, Action<bool> set, bool app = false)
    {
        var c = new CheckBox { Text = label, Location = new Point(LX, _y), AutoSize = true, Checked = val };
        c.CheckedChanged += (_, _) => { if (!_loading) { set(c.Checked); if (app) SaveApp(); else SaveCfg(); } };
        _panel.Controls.Add(c);
        _y += 28;
        return c;
    }

    // ── Gruppen ───────────────────────────────────────────────────────────
    private void BuildSourceTarget()
    {
        Header("来源 / 目标与模式");
        _displays = MirrorEngine.EnumerateDisplays();
        var names = DisplayNames();

        // Quellen-Modus: ganzer Monitor (Desktop Duplication) ODER ein Fenster (Windows.Graphics.Capture).
        _modeCombo = ComboRow("采集模式", Choices(
                                  ("monitor", "整屏采集（monitor）"),
                                  ("window", "单个窗口（window）")),
                              _cfg.ResolveCaptureMode(),
                              s => _cfg.CaptureMode = s);
        Note("monitor = 整个桌面  ·  window = 仅采集一个窗口或全屏应用");
        Note("（窗口模式在切到后台时不会露出桌面，更安全。）");

        Lbl("来源显示器（仅 monitor 模式）");
        _srcCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(CX, _y), Width = 330 };
        _srcCombo.Items.AddRange(names);
        int siSel = FindByIdentity(_cfg.SourceKey, _cfg.SourceLabel, _cfg.SourceDisplay);
        if (siSel >= 0) _srcCombo.SelectedIndex = siSel;
        _srcCombo.SelectedIndexChanged += (_, _) => { if (!_loading) StoreSelection(_srcCombo, src: true); };
        _panel.Controls.Add(_srcCombo);
        _y += ROW;

        // Fenster-Quelle (Modus „window") — identitäts-stabil über Exe + Titel, wie die Monitor-Auswahl.
        _windows = WindowEnum.List();
        Lbl("来源窗口（仅 window 模式）");
        _winCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(CX, _y), Width = 330 };
        _winCombo.Items.AddRange(_windows.Select(w => w.DisplayName).ToArray());
        int wiSel = FindWindowIndex();
        if (wiSel >= 0) _winCombo.SelectedIndex = wiSel;
        _winCombo.SelectedIndexChanged += (_, _) => { if (!_loading) StoreWindow(); };
        _panel.Controls.Add(_winCombo);
        var winRefresh = new Button { Text = "↻", Location = new Point(CX + 338, _y - 1), Width = 32, Height = 26 };
        winRefresh.Click += (_, _) => RefreshWindows();
        _panel.Controls.Add(winRefresh);
        _y += ROW;
        if (wiSel < 0 && HasWindowIdentity())
            Note($"⚠ 已保存的窗口“{WindowLabel()}”当前未打开（选择仍会保留）。");

        Lbl("目标显示器");
        _dstCombo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(CX, _y), Width = 330 };
        _dstCombo.Items.AddRange(names);
        int diSel = FindByIdentity(_cfg.TargetKey, _cfg.TargetLabel, _cfg.TargetDisplay);
        if (diSel >= 0) _dstCombo.SelectedIndex = diSel;
        _dstCombo.SelectedIndexChanged += (_, _) => { if (!_loading) StoreSelection(_dstCombo, src: false); };
        _panel.Controls.Add(_dstCombo);
        var refresh = new Button { Text = "↻", Location = new Point(CX + 338, _y - 1), Width = 32, Height = 26 };
        refresh.Click += (_, _) => RefreshDisplays();
        _panel.Controls.Add(refresh);
        _y += ROW;

        // Hinweis, falls eine gespeicherte Auswahl gerade nicht verbunden ist (bleibt gespeichert).
        if (siSel < 0 && HasIdentity(_cfg.SourceKey, _cfg.SourceLabel))
            Note($"⚠ 已保存的来源“{LabelOf(_cfg.SourceKey, _cfg.SourceLabel)}”当前未连接。");
        if (diSel < 0 && HasIdentity(_cfg.TargetKey, _cfg.TargetLabel))
            Note($"⚠ 已保存的目标“{LabelOf(_cfg.TargetKey, _cfg.TargetLabel)}”当前未连接。");

        ComboRow("布局模式", Choices(
                      ("fit", "完整适配（fit）"),
                      ("stretch", "拉伸铺满（stretch）"),
                      ("top_strip", "顶部条带（top_strip）"),
                      ("crop_region", "自定义裁剪（crop_region）")),
                  _cfg.LayoutMode, s => _cfg.LayoutMode = s);
        ComboRow("输出模式", Choices(
                      ("windowed", "窗口模式（windowed）"),
                      ("borderless", "无边框全屏（borderless）"),
                      ("fullscreen_block", "全屏并锁定鼠标（fullscreen_block）")),
                  _cfg.ResolveOutputMode(), s => _cfg.OutputMode = s);
        ComboRow("输出位深", Choices(("8", "8 位"), ("10", "10 位")),
                  _cfg.OutputBitDepth.ToString(), s => _cfg.OutputBitDepth = int.TryParse(s, out var v) ? v : 10);
        CheckRow("隐藏任务栏图标（托盘仍可使用）", _cfg.HideTaskbarIcon, v => _cfg.HideTaskbarIcon = v);
        NumRow("测试窗口宽度", 320, 7680, _cfg.WindowWidth, 16, 0, v => _cfg.WindowWidth = (int)v);
        NumRow("测试窗口高度", 240, 4320, _cfg.WindowHeight, 16, 0, v => _cfg.WindowHeight = (int)v);
        Note("所有设置保存后需重启整个软件才生效，正在运行的镜像本次保持旧设置。");
        Note("底部按钮/关闭窗口时若已修改设置，会询问是否立即重启软件。");
    }

    private void BuildImage()
    {
        Header("画面 / 色调映射");
        CheckRow("启用色调映射（HDR → SDR）", _cfg.TonemapEnabled, v => _cfg.TonemapEnabled = v);
        ComboRow("映射算子", Choices(
                      ("bt2390", "BT.2390（bt2390）"),
                      ("reinhard", "Reinhard（reinhard）"),
                      ("hable", "Hable（hable）"),
                      ("aces", "ACES（aces）")),
                  _cfg.Operator, s => _cfg.Operator = s);
        FloatRow("曝光（档）", -3f, 3f, _cfg.Exposure, "0.00", v => _cfg.Exposure = v);
        FloatRow("饱和度", 0f, 2f, _cfg.Saturation, "0.00", v => _cfg.Saturation = v);
        FloatRow("对比度", 0f, 2f, _cfg.Contrast, "0.00", v => _cfg.Contrast = v);
        FloatRow("伽马", 0.3f, 3f, _cfg.Gamma, "0.00", v => _cfg.Gamma = v);
        FloatRow("白点（nits）", 80f, 400f, _cfg.TargetPaperwhite, "0", v => _cfg.TargetPaperwhite = v);
        FloatRow("来源峰值（nits）", 200f, 4000f, _cfg.SourcePeakNits, "0", v => _cfg.SourcePeakNits = v);
        NumRow("垂直偏移（px）", -2160, 2160, _cfg.ContentOffsetY, 2, 0, v => _cfg.ContentOffsetY = (int)v);
        CheckRow("显示鼠标指针", _cfg.ShowCursor, v => _cfg.ShowCursor = v);
        CheckRow("垂直同步（VSync）", _cfg.Vsync, v => _cfg.Vsync = v);
        CheckRow("镜像时阻止睡眠和关闭显示器",
                 _cfg.KeepAwake, v => _cfg.KeepAwake = v);
    }

    private void BuildPerformance()
    {
        Header("性能优化（CPU / GPU 竞争时）");
        ComboRow("镜像渲染分辨率", Choices(
                      ("100", "100% — 原始清晰度"),
                      ("85", "85% — 均衡"),
                      ("75", "75% — 性能优先（1.3.3 默认推荐）"),
                      ("50", "50% — 极速 / 最低 GPU 负载")),
                  _cfg.RenderScale.ToString(), s => _cfg.RenderScale = int.TryParse(s, out var v) ? v : 75);
        ComboRow("最大镜像帧率", Choices(
                      ("0", "跟随 VSync（不额外限帧）"),
                      ("120", "120 FPS"),
                      ("90", "90 FPS"),
                      ("60", "60 FPS（默认推荐）"),
                      ("45", "45 FPS — 省资源"),
                      ("40", "40 FPS — 高负载稳定"),
                      ("30", "30 FPS — 最低 CPU/GPU 负载")),
                  _cfg.MaxFps.ToString(), s => _cfg.MaxFps = int.TryParse(s, out var v) ? v : 60);
        ComboRow("CPU / GPU 调度优先级", Choices(
                      ("normal", "正常 — 与普通程序相同"),
                      ("above_normal", "较高 — 温和优先"),
                      ("high", "高 — 1.3.3 默认（镜像优先）")),
                  _cfg.ResolvePriorityMode(), s => _cfg.PriorityMode = s);
        CheckRow("GPU高负载时自动降到40 FPS保平滑", _cfg.AdaptivePacing, v => _cfg.AdaptivePacing = v);
        CheckRow("非阻塞Present（防游戏满载卡死呈现）", _cfg.NonBlockingPresent, v => _cfg.NonBlockingPresent = v);
        CheckRow("实验：GPU调度RealTime（仅GPU；独立看门狗，异常自动回退）", _cfg.GpuRealtimeExperiment, v => _cfg.GpuRealtimeExperiment = v);
        Note("降低渲染分辨率只减少镜像输出的像素填充/显存开销，采集仍是来源的原始分辨率。");
        Note("High不设CPU RealTime；本版GPU RealTime默认开，异常自动回退，可在本页关闭。");
        Note("固定节拍；GPU压力自动降40档；非阻塞Present暂不可呈现时重试同一帧（不重绘）。");
        Note("渲染分辨率、优先级、帧率等全部设置都在重启整个软件后生效，本次不热更新。");
    }

    private void BuildCrop()
    {
        Header("裁剪（仅 crop_region 布局模式）");
        NumRow("裁剪起点 X（0–1）", 0m, 1m, (decimal)_cfg.CropX, 0.01m, 2, v => _cfg.CropX = (float)v);
        NumRow("裁剪起点 Y（0–1）", 0m, 1m, (decimal)_cfg.CropY, 0.01m, 2, v => _cfg.CropY = (float)v);
        NumRow("裁剪宽度（0–1）", 0.01m, 1m, (decimal)_cfg.CropW, 0.01m, 2, v => _cfg.CropW = (float)v);
        NumRow("裁剪高度（0–1）", 0.01m, 1m, (decimal)_cfg.CropH, 0.01m, 2, v => _cfg.CropH = (float)v);
    }

    private void BuildConnection()
    {
        Header("启动选项");
        CheckRow("应用启动时自动开始镜像", _app.AutostartMirror, v => _app.AutostartMirror = v, app: true);
        var al = new CheckBox { Text = "登录 Windows 时自动启动本应用", Location = new Point(LX, _y), AutoSize = true, Checked = IsLoginAutostart() };
        al.CheckedChanged += (_, _) => { if (!_loading) SetLoginAutostart(al.Checked); };
        _panel.Controls.Add(al);
        _y += 28;
        Note("启动选项与其他设置一起保存，重启软件后生效；本离线版本不会启动任何网络服务。");
    }

    // ── 关于 ──────────────────────────────────────────────────────────────
    private void BuildAbout()
    {
        Header("关于");
        Note($"{AppInfo.Name}  v{AppInfo.Version}");
        Note(AppInfo.Copyright);

        Note($"原项目：{AppInfo.RepoUrl.Replace("https://", "")}");
        Note("本版本为完全离线构建：不检查更新，不启动 HTTP 服务，不监听网络端口。");
    }

    // ── Displays ──────────────────────────────────────────────────────────
    private string[] DisplayNames() =>
        _displays.Select(d => $"{d.Index}: {d.DisplayName}  {d.Resolution}{(d.Hdr ? " HDR" : "")}  [{d.Adapter}]").ToArray();

    private static bool HasIdentity(string key, string label) =>
        !string.IsNullOrWhiteSpace(key) || !string.IsNullOrWhiteSpace(label);

    private static string LabelOf(string key, string label) =>
        !string.IsNullOrWhiteSpace(label) ? label : key;

    /// <summary>Combo-Index für die gespeicherte Auswahl: per Key → eindeutigem Label →
    /// (nur ohne Identität) Index. -1 = Identität gesetzt, aber kein passendes Display da.</summary>
    private int FindByIdentity(string key, string label, int index)
    {
        if (HasIdentity(key, label))
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                int i = _displays.FindIndex(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
                if (i >= 0) return i;
            }
            if (!string.IsNullOrWhiteSpace(label))
            {
                var m = _displays.FindAll(d => string.Equals(d.Friendly, label, StringComparison.OrdinalIgnoreCase));
                if (m.Count == 1) return _displays.IndexOf(m[0]);
            }
            return -1;
        }
        return (index >= 0 && index < _displays.Count) ? index : -1;
    }

    /// <summary>Auswahl persistieren: Index (Abwärtskompat) UND stabile Identität (key+label).</summary>
    private void StoreSelection(ComboBox combo, bool src)
    {
        int i = combo.SelectedIndex;
        if (i < 0 || i >= _displays.Count) return;
        var d = _displays[i];
        if (src) { _cfg.SourceDisplay = i; _cfg.SourceKey = d.Key; _cfg.SourceLabel = d.Friendly; }
        else { _cfg.TargetDisplay = i; _cfg.TargetKey = d.Key; _cfg.TargetLabel = d.Friendly; }
        SaveCfg();
    }

    private void RefreshDisplays()
    {
        _displays = MirrorEngine.EnumerateDisplays();
        var names = DisplayNames();
        _loading = true;
        _srcCombo.Items.Clear(); _srcCombo.Items.AddRange(names);
        _dstCombo.Items.Clear(); _dstCombo.Items.AddRange(names);
        int s = FindByIdentity(_cfg.SourceKey, _cfg.SourceLabel, _cfg.SourceDisplay);
        int d = FindByIdentity(_cfg.TargetKey, _cfg.TargetLabel, _cfg.TargetDisplay);
        _srcCombo.SelectedIndex = s >= 0 ? s : -1;
        _dstCombo.SelectedIndex = d >= 0 ? d : -1;
        _loading = false;
    }

    // ── Fenster-Auswahl (Fenster-Capture-Modus) ───────────────────────────
    private bool HasWindowIdentity() =>
        !string.IsNullOrWhiteSpace(_cfg.WindowExe) || !string.IsNullOrWhiteSpace(_cfg.WindowTitle);

    private string WindowLabel() =>
        string.IsNullOrWhiteSpace(_cfg.WindowExe) ? _cfg.WindowTitle : $"{_cfg.WindowTitle} ({_cfg.WindowExe})";

    /// <summary>Combo-Index für die gespeicherte Fenster-Identität: gleiche Exe + exakter Titel →
    /// erste gleiche Exe → exakter Titel. -1 = nicht gefunden (Fenster nicht offen).</summary>
    private int FindWindowIndex()
    {
        if (!HasWindowIdentity()) return -1;
        int exact = _windows.FindIndex(w =>
            string.Equals(w.Exe, _cfg.WindowExe, OIC) && string.Equals(w.Title, _cfg.WindowTitle, OIC));
        if (exact >= 0) return exact;
        int byExe = _windows.FindIndex(w => string.Equals(w.Exe, _cfg.WindowExe, OIC));
        if (byExe >= 0) return byExe;
        return _windows.FindIndex(w => string.Equals(w.Title, _cfg.WindowTitle, OIC));
    }

    /// <summary>Fenster-Auswahl persistieren (Exe + Titel) und den Quellen-Modus auf „window"
    /// mitziehen — ein Fenster zu wählen heißt: Fenster spiegeln.</summary>
    private void StoreWindow()
    {
        int i = _winCombo.SelectedIndex;
        if (i < 0 || i >= _windows.Count) return;
        var w = _windows[i];
        _cfg.WindowExe = w.Exe;
        _cfg.WindowTitle = w.Title;
        _cfg.CaptureMode = "window";
        _loading = true;
        SelectChoice(_modeCombo, "window");
        _loading = false;
        SaveCfg();
    }

    private void RefreshWindows()
    {
        _windows = WindowEnum.List();
        _loading = true;
        _winCombo.Items.Clear();
        _winCombo.Items.AddRange(_windows.Select(w => w.DisplayName).ToArray());
        int i = FindWindowIndex();
        _winCombo.SelectedIndex = i >= 0 ? i : -1;
        _loading = false;
    }

    // ── Login-Autostart (HKCU\...\Run) ────────────────────────────────────
    private static bool IsLoginAutostart()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue(RunValue) != null; }
        catch { return false; }
    }

    private void SetLoginAutostart(bool on)
    {
        if (_loading) return;
        _loginAutostart = on;
        MarkDirty();
    }

    private void ApplyLoginAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (on) k!.SetValue(RunValue, $"\"{Application.ExecutablePath}\"");
            else k!.DeleteValue(RunValue, throwOnMissingValue: false);
        }
        catch (Exception ex) { _engine.Log("设置登录自启动失败：" + ex.Message); }
    }
}
