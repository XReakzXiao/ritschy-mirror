using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace RitschyMirror;

public sealed class SettingsForm : Form
{
	private sealed class Choice
	{
		public string Value { get; }

		public string Label { get; }

		public Choice(string value, string label)
		{
			Value = value;
			Label = label;
		}

		public override string ToString()
		{
			return Label;
		}
	}

	private const int LX = 16;

	private const int CX = 230;

	private const int VX = 500;

	private const int ROW = 32;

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

	private ComboBox _srcCombo;

	private ComboBox _dstCombo;

	private ComboBox _modeCombo;

	private ComboBox _winCombo;

	private List<DisplayInfo> _displays = new List<DisplayInfo>();

	private List<WindowInfo> _windows = new List<WindowInfo>();

	private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

	public SettingsForm(MirrorEngine engine, string appSettingsPath, AppSettings app, Action restartApplication)
	{
		_engine = engine;
		_appSettingsPath = appSettingsPath;
		_restartApplication = restartApplication;
		_app = new AppSettings
		{
			AutostartMirror = app.AutostartMirror
		};
		_loginAutostart = IsLoginAutostart();
		_cfg = MirrorConfig.Load(engine.ConfigPath);
		_cfg.OutputMode = _cfg.ResolveOutputMode();
		_cfg.RenderScale = _cfg.ResolveRenderScale();
		_cfg.MaxFps = _cfg.ResolveMaxFps();
		_cfg.PriorityMode = _cfg.ResolvePriorityMode();
		Text = "RitschyMirrorZHCN — 设置  v" + AppInfo.Version;
		base.Icon = AppIcon.Load(small: false);
		base.ShowInTaskbar = !_cfg.HideTaskbarIcon;
		if (_cfg.HideTaskbarIcon)
		{
			base.MinimizeBox = false;
		}
		base.ClientSize = new Size(620, 780);
		base.StartPosition = FormStartPosition.CenterScreen;
		MinimumSize = new Size(520, 420);
		Rectangle? rectangle = Screen.PrimaryScreen?.WorkingArea;
		if (rectangle.HasValue)
		{
			Rectangle valueOrDefault = rectangle.GetValueOrDefault();
			if (base.Height > valueOrDefault.Height - 16)
			{
				base.Height = valueOrDefault.Height - 16;
			}
		}
		_panel = new Panel
		{
			Dock = DockStyle.Fill,
			AutoScroll = true,
			Padding = new Padding(8)
		};
		Panel panel = new Panel
		{
			Dock = DockStyle.Bottom,
			Height = 48,
			BackColor = SystemColors.ControlLight
		};
		base.Controls.Add(_panel);
		base.Controls.Add(panel);
		_loading = true;
		BuildSourceTarget();
		BuildImage();
		BuildPerformance();
		BuildCrop();
		BuildConnection();
		BuildAbout();
		_loading = false;
		Button button = new Button
		{
			Text = "开始 / 停止",
			Location = new Point(12, 9),
			Width = 135,
			Height = 30
		};
		button.Click += delegate
		{
			if (HandlePendingBeforeAction())
			{
				if (_engine.IsRunning)
				{
					_engine.Stop();
				}
				else
				{
					StartWithCheck();
				}
			}
		};
		Button button2 = new Button
		{
			Text = "重启软件（应用设置）",
			Location = new Point(153, 9),
			Width = 190,
			Height = 30
		};
		button2.Click += delegate
		{
			RequestSoftwareRestart();
		};
		Button button3 = new Button
		{
			Text = "关闭",
			Location = new Point(496, 9),
			Width = 112,
			Height = 30
		};
		button3.Click += delegate
		{
			Close();
		};
		panel.Controls.AddRange(button, button2, button3);
	}

	private void StartWithCheck()
	{
		string text = _engine.Preflight();
		if (text != null)
		{
			MessageBox.Show(this, text + "。", "RitschyMirrorZHCN", MessageBoxButtons.OK, MessageBoxIcon.Exclamation);
		}
		else
		{
			_engine.Start();
		}
	}

	private void SaveCfg()
	{
		MarkDirty();
	}

	private void SaveApp()
	{
		MarkDirty();
	}

	private void MarkDirty()
	{
		if (!_loading && !_dirty)
		{
			_dirty = true;
			UpdateTitle();
		}
	}

	private void UpdateTitle()
	{
		Text = "RitschyMirrorZHCN — 设置  v" + AppInfo.Version;
		if (_dirty)
		{
			Text += "  *（待保存：重启软件后生效）";
		}
		else if (File.Exists(_engine.ConfigPath))
		{
			Text += "  （已保存：下次启动生效）";
		}
	}

	private bool PersistDraft()
	{
		try
		{
			_cfg.Save(_engine.ConfigPath);
			_app.Save(_appSettingsPath);
			if (_loginAutostart != IsLoginAutostart())
			{
				ApplyLoginAutostart(_loginAutostart);
			}
			_dirty = false;
			UpdateTitle();
			return true;
		}
		catch (Exception ex)
		{
			MessageBox.Show(this, "保存设置失败：" + ex.Message + "\r\n本次不会应用任何新设置。", "RitschyMirrorZHCN", MessageBoxButtons.OK, MessageBoxIcon.Hand);
			return false;
		}
	}

	private bool SaveAndAskRestart()
	{
		if (!PersistDraft())
		{
			return false;
		}
		if (MessageBox.Show(this, "所有设置已保存。\r\n\r\n这些修改需要重启整个 RitschyMirrorZHCN 软件后才会生效。\r\n是否立即重启软件？\r\n\r\n【是】立即退出当前软件并重新启动，应用新设置。\r\n【否】本次不应用：继续使用当前运行中的旧设置；下次启动软件时自动应用。", "需要重启软件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
		{
			return false;
		}
		TriggerRestart();
		return true;
	}

	private void TriggerRestart()
	{
		if (_restarting)
		{
			return;
		}
		_restarting = true;
		_allowClose = true;
		Close();
		try
		{
			_restartApplication();
		}
		catch (Exception ex)
		{
			_restarting = false;
			MessageBox.Show(this, "立即重启失败：" + ex.Message + "\r\n设置已保存，请手动退出并重新打开软件。", "RitschyMirrorZHCN", MessageBoxButtons.OK, MessageBoxIcon.Hand);
		}
	}

	private bool HandlePendingBeforeAction()
	{
		if (!_dirty)
		{
			return true;
		}
		return !SaveAndAskRestart();
	}

	private void RequestSoftwareRestart()
	{
		if (_dirty)
		{
			SaveAndAskRestart();
		}
		else if (MessageBox.Show(this, "是否立即重启整个 RitschyMirrorZHCN 软件？\r\n\r\n当前镜像会先正常停止，新进程会重新加载已保存的设置。", "重启软件", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
		{
			TriggerRestart();
		}
	}

	protected override void OnFormClosing(FormClosingEventArgs e)
	{
		if (_dirty && !_allowClose)
		{
			e.Cancel = true;
			if (!SaveAndAskRestart())
			{
				_allowClose = true;
				BeginInvoke(base.Close);
			}
		}
		else
		{
			base.OnFormClosing(e);
		}
	}

	private void Header(string text)
	{
		_y += 8;
		_panel.Controls.Add(new Label
		{
			Text = text,
			Location = new Point(12, _y),
			AutoSize = true,
			Font = new Font(Font, FontStyle.Bold)
		});
		_y += 24;
	}

	private void Lbl(string text)
	{
		_panel.Controls.Add(new Label
		{
			Text = text,
			Location = new Point(16, _y + 4),
			AutoSize = true
		});
	}

	private void Note(string text)
	{
		_panel.Controls.Add(new Label
		{
			Text = text,
			Location = new Point(16, _y),
			AutoSize = true,
			ForeColor = Color.DimGray
		});
		_y += 22;
	}

	private static Choice[] Choices(params (string Value, string Label)[] items)
	{
		return items.Select(((string Value, string Label) i) => new Choice(i.Value, i.Label)).ToArray();
	}

	private static void SelectChoice(ComboBox combo, string value)
	{
		combo.SelectedItem = combo.Items.Cast<Choice>().FirstOrDefault((Choice c) => string.Equals(c.Value, value, StringComparison.OrdinalIgnoreCase));
	}

	private ComboBox ComboRow(string label, Choice[] items, string current, Action<string> set)
	{
		Lbl(label);
		ComboBox c = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Location = new Point(230, _y),
			Width = 250
		};
		c.Items.AddRange(items);
		c.SelectedItem = items.FirstOrDefault((Choice i) => string.Equals(i.Value, current, StringComparison.OrdinalIgnoreCase)) ?? ((items.Length != 0) ? items[0] : null);
		c.SelectedIndexChanged += delegate
		{
			if (!_loading && c.SelectedItem is Choice choice)
			{
				set(choice.Value);
				SaveCfg();
			}
		};
		_panel.Controls.Add(c);
		_y += 32;
		return c;
	}

	private void FloatRow(string label, float min, float max, float val, string fmt, Action<float> set)
	{
		Lbl(label);
		TrackBar tb = new TrackBar
		{
			Minimum = 0,
			Maximum = 1000,
			TickStyle = TickStyle.None,
			Location = new Point(230, _y - 4),
			Width = 260
		};
		Label vl = new Label
		{
			Location = new Point(500, _y + 4),
			AutoSize = true,
			Text = val.ToString(fmt)
		};
		tb.Value = Math.Clamp(ToTick(val), 0, 1000);
		tb.Scroll += delegate
		{
			float obj = ToVal(tb.Value);
			vl.Text = obj.ToString(fmt);
			if (!_loading)
			{
				set(obj);
				SaveCfg();
			}
		};
		_panel.Controls.Add(tb);
		_panel.Controls.Add(vl);
		_y += 42;
		int ToTick(float v)
		{
			return (int)Math.Round((v - min) / (max - min) * 1000f);
		}
		float ToVal(int t)
		{
			return min + (max - min) * (float)t / 1000f;
		}
	}

	private NumericUpDown NumRow(string label, decimal min, decimal max, decimal val, decimal step, int dec, Action<decimal> set, bool app = false)
	{
		Lbl(label);
		NumericUpDown n = new NumericUpDown
		{
			Location = new Point(230, _y),
			Width = 110,
			Minimum = min,
			Maximum = max,
			Value = Math.Clamp(val, min, max),
			Increment = step,
			DecimalPlaces = dec
		};
		n.ValueChanged += delegate
		{
			if (!_loading)
			{
				set(n.Value);
				if (app)
				{
					SaveApp();
				}
				else
				{
					SaveCfg();
				}
			}
		};
		_panel.Controls.Add(n);
		_y += 32;
		return n;
	}

	private CheckBox CheckRow(string label, bool val, Action<bool> set, bool app = false)
	{
		CheckBox c = new CheckBox
		{
			Text = label,
			Location = new Point(16, _y),
			AutoSize = true,
			Checked = val
		};
		c.CheckedChanged += delegate
		{
			if (!_loading)
			{
				set(c.Checked);
				if (app)
				{
					SaveApp();
				}
				else
				{
					SaveCfg();
				}
			}
		};
		_panel.Controls.Add(c);
		_y += 28;
		return c;
	}

	private void BuildSourceTarget()
	{
		Header("来源 / 目标与模式");
		_displays = MirrorEngine.EnumerateDisplays();
		string[] array = DisplayNames();
		_modeCombo = ComboRow("采集模式", Choices(("monitor", "整屏采集（monitor）"), ("window", "单个窗口（window）")), _cfg.ResolveCaptureMode(), delegate(string s)
		{
			_cfg.CaptureMode = s;
		});
		Note("monitor = 整个桌面  ·  window = 仅采集一个窗口或全屏应用");
		Note("（窗口模式在切到后台时不会露出桌面，更安全。）");
		Lbl("来源显示器（仅 monitor 模式）");
		_srcCombo = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Location = new Point(230, _y),
			Width = 330
		};
		ComboBox.ObjectCollection items = _srcCombo.Items;
		object[] items2 = array;
		items.AddRange(items2);
		int num = FindByIdentity(_cfg.SourceKey, _cfg.SourceLabel, _cfg.SourceDisplay);
		if (num >= 0)
		{
			_srcCombo.SelectedIndex = num;
		}
		_srcCombo.SelectedIndexChanged += delegate
		{
			if (!_loading)
			{
				StoreSelection(_srcCombo, src: true);
			}
		};
		_panel.Controls.Add(_srcCombo);
		_y += 32;
		_windows = WindowEnum.List();
		Lbl("来源窗口（仅 window 模式）");
		_winCombo = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Location = new Point(230, _y),
			Width = 330
		};
		ComboBox.ObjectCollection items3 = _winCombo.Items;
		items2 = _windows.Select((WindowInfo w) => w.DisplayName).ToArray();
		items3.AddRange(items2);
		int num2 = FindWindowIndex();
		if (num2 >= 0)
		{
			_winCombo.SelectedIndex = num2;
		}
		_winCombo.SelectedIndexChanged += delegate
		{
			if (!_loading)
			{
				StoreWindow();
			}
		};
		_panel.Controls.Add(_winCombo);
		Button button = new Button
		{
			Text = "↻",
			Location = new Point(568, _y - 1),
			Width = 32,
			Height = 26
		};
		button.Click += delegate
		{
			RefreshWindows();
		};
		_panel.Controls.Add(button);
		_y += 32;
		if (num2 < 0 && HasWindowIdentity())
		{
			Note("⚠ 已保存的窗口“" + WindowLabel() + "”当前未打开（选择仍会保留）。");
		}
		Lbl("目标显示器");
		_dstCombo = new ComboBox
		{
			DropDownStyle = ComboBoxStyle.DropDownList,
			Location = new Point(230, _y),
			Width = 330
		};
		ComboBox.ObjectCollection items4 = _dstCombo.Items;
		items2 = array;
		items4.AddRange(items2);
		int num3 = FindByIdentity(_cfg.TargetKey, _cfg.TargetLabel, _cfg.TargetDisplay);
		if (num3 >= 0)
		{
			_dstCombo.SelectedIndex = num3;
		}
		_dstCombo.SelectedIndexChanged += delegate
		{
			if (!_loading)
			{
				StoreSelection(_dstCombo, src: false);
			}
		};
		_panel.Controls.Add(_dstCombo);
		Button button2 = new Button
		{
			Text = "↻",
			Location = new Point(568, _y - 1),
			Width = 32,
			Height = 26
		};
		button2.Click += delegate
		{
			RefreshDisplays();
		};
		_panel.Controls.Add(button2);
		_y += 32;
		if (num < 0 && HasIdentity(_cfg.SourceKey, _cfg.SourceLabel))
		{
			Note("⚠ 已保存的来源“" + LabelOf(_cfg.SourceKey, _cfg.SourceLabel) + "”当前未连接。");
		}
		if (num3 < 0 && HasIdentity(_cfg.TargetKey, _cfg.TargetLabel))
		{
			Note("⚠ 已保存的目标“" + LabelOf(_cfg.TargetKey, _cfg.TargetLabel) + "”当前未连接。");
		}
		ComboRow("布局模式", Choices(("fit", "完整适配（fit）"), ("stretch", "拉伸铺满（stretch）"), ("top_strip", "顶部条带（top_strip）"), ("crop_region", "自定义裁剪（crop_region）")), _cfg.LayoutMode, delegate(string s)
		{
			_cfg.LayoutMode = s;
		});
		ComboRow("输出模式", Choices(("windowed", "窗口模式（windowed）"), ("borderless", "无边框全屏（borderless）"), ("fullscreen_block", "全屏并锁定鼠标（fullscreen_block）")), _cfg.ResolveOutputMode(), delegate(string s)
		{
			_cfg.OutputMode = s;
		});
		ComboRow("输出位深", Choices(("8", "8 位"), ("10", "10 位")), _cfg.OutputBitDepth.ToString(), delegate(string s)
		{
			_cfg.OutputBitDepth = (int.TryParse(s, out var result) ? result : 10);
		});
		CheckRow("隐藏任务栏图标（托盘仍可使用）", _cfg.HideTaskbarIcon, delegate(bool v)
		{
			_cfg.HideTaskbarIcon = v;
		});
		NumRow("测试窗口宽度", 320m, 7680m, _cfg.WindowWidth, 16m, 0, delegate(decimal v)
		{
			_cfg.WindowWidth = (int)v;
		});
		NumRow("测试窗口高度", 240m, 4320m, _cfg.WindowHeight, 16m, 0, delegate(decimal v)
		{
			_cfg.WindowHeight = (int)v;
		});
		Note("所有设置保存后需重启整个软件才生效，正在运行的镜像本次保持旧设置。");
		Note("底部按钮/关闭窗口时若已修改设置，会询问是否立即重启软件。");
	}

	private void BuildImage()
	{
		Header("画面 / 色调映射");
		CheckRow("启用色调映射（HDR → SDR）", _cfg.TonemapEnabled, delegate(bool v)
		{
			_cfg.TonemapEnabled = v;
		});
		ComboRow("映射算子", Choices(("bt2390", "BT.2390（bt2390）"), ("reinhard", "Reinhard（reinhard）"), ("hable", "Hable（hable）"), ("aces", "ACES（aces）")), _cfg.Operator, delegate(string s)
		{
			_cfg.Operator = s;
		});
		FloatRow("曝光（档）", -3f, 3f, _cfg.Exposure, "0.00", delegate(float v)
		{
			_cfg.Exposure = v;
		});
		FloatRow("饱和度", 0f, 2f, _cfg.Saturation, "0.00", delegate(float v)
		{
			_cfg.Saturation = v;
		});
		FloatRow("对比度", 0f, 2f, _cfg.Contrast, "0.00", delegate(float v)
		{
			_cfg.Contrast = v;
		});
		FloatRow("伽马", 0.3f, 3f, _cfg.Gamma, "0.00", delegate(float v)
		{
			_cfg.Gamma = v;
		});
		FloatRow("白点（nits）", 80f, 400f, _cfg.TargetPaperwhite, "0", delegate(float v)
		{
			_cfg.TargetPaperwhite = v;
		});
		FloatRow("来源峰值（nits）", 200f, 4000f, _cfg.SourcePeakNits, "0", delegate(float v)
		{
			_cfg.SourcePeakNits = v;
		});
		NumRow("垂直偏移（px）", -2160m, 2160m, _cfg.ContentOffsetY, 2m, 0, delegate(decimal v)
		{
			_cfg.ContentOffsetY = (int)v;
		});
		CheckRow("显示鼠标指针", _cfg.ShowCursor, delegate(bool v)
		{
			_cfg.ShowCursor = v;
		});
		CheckRow("垂直同步（VSync）", _cfg.Vsync, delegate(bool v)
		{
			_cfg.Vsync = v;
		});
		CheckRow("镜像时阻止睡眠和关闭显示器", _cfg.KeepAwake, delegate(bool v)
		{
			_cfg.KeepAwake = v;
		});
	}

	private void BuildPerformance()
	{
		Header("性能优化（CPU / GPU 竞争时）");
		ComboRow("镜像渲染分辨率", Choices(("100", "100% — 原始清晰度"), ("85", "85% — 均衡"), ("75", "75% — 性能优先（1.3.3 默认推荐）"), ("50", "50% — 极速 / 最低 GPU 负载")), _cfg.RenderScale.ToString(), delegate(string s)
		{
			_cfg.RenderScale = (int.TryParse(s, out var result) ? result : 75);
		});
		ComboRow("最大镜像帧率", Choices(("0", "跟随 VSync（不额外限帧）"), ("120", "120 FPS"), ("90", "90 FPS"), ("60", "60 FPS（默认推荐）"), ("45", "45 FPS — 省资源"), ("40", "40 FPS — 高负载稳定"), ("30", "30 FPS — 最低 CPU/GPU 负载")), _cfg.MaxFps.ToString(), delegate(string s)
		{
			_cfg.MaxFps = (int.TryParse(s, out var result) ? result : 60);
		});
		ComboRow("CPU / GPU 调度优先级", Choices(("normal", "正常 — 与普通程序相同"), ("above_normal", "较高 — 温和优先"), ("high", "高 — 1.3.3 默认（镜像优先）")), _cfg.ResolvePriorityMode(), delegate(string s)
		{
			_cfg.PriorityMode = s;
		});
		CheckRow("GPU高负载时自动降到40 FPS保平滑", _cfg.AdaptivePacing, delegate(bool v)
		{
			_cfg.AdaptivePacing = v;
		});
		CheckRow("非阻塞Present（防游戏满载卡死呈现）", _cfg.NonBlockingPresent, delegate(bool v)
		{
			_cfg.NonBlockingPresent = v;
		});
		CheckRow("实验：GPU调度RealTime（仅GPU；独立看门狗，异常自动回退）", _cfg.GpuRealtimeExperiment, delegate(bool v)
		{
			_cfg.GpuRealtimeExperiment = v;
		});
		Note("降低渲染分辨率只减少镜像输出的像素填充/显存开销，采集仍是来源的原始分辨率。");
		Note("High不设CPU RealTime；本版GPU RealTime默认开，异常自动回退，可在本页关闭。");
		Note("固定节拍；GPU压力自动降40档；非阻塞Present暂不可呈现时重试同一帧（不重绘）。");
		Note("渲染分辨率、优先级、帧率等全部设置都在重启整个软件后生效，本次不热更新。");
	}

	private void BuildCrop()
	{
		Header("裁剪（仅 crop_region 布局模式）");
		NumRow("裁剪起点 X（0–1）", 0m, 1m, (decimal)_cfg.CropX, 0.01m, 2, delegate(decimal v)
		{
			_cfg.CropX = (float)v;
		});
		NumRow("裁剪起点 Y（0–1）", 0m, 1m, (decimal)_cfg.CropY, 0.01m, 2, delegate(decimal v)
		{
			_cfg.CropY = (float)v;
		});
		NumRow("裁剪宽度（0–1）", 0.01m, 1m, (decimal)_cfg.CropW, 0.01m, 2, delegate(decimal v)
		{
			_cfg.CropW = (float)v;
		});
		NumRow("裁剪高度（0–1）", 0.01m, 1m, (decimal)_cfg.CropH, 0.01m, 2, delegate(decimal v)
		{
			_cfg.CropH = (float)v;
		});
	}

	private void BuildConnection()
	{
		Header("启动选项");
		CheckRow("应用启动时自动开始镜像", _app.AutostartMirror, delegate(bool v)
		{
			_app.AutostartMirror = v;
		}, app: true);
		CheckBox al = new CheckBox
		{
			Text = "登录 Windows 时自动启动本应用",
			Location = new Point(16, _y),
			AutoSize = true,
			Checked = IsLoginAutostart()
		};
		al.CheckedChanged += delegate
		{
			if (!_loading)
			{
				SetLoginAutostart(al.Checked);
			}
		};
		_panel.Controls.Add(al);
		_y += 28;
		Note("启动选项与其他设置一起保存，重启软件后生效；本离线版本不会启动任何网络服务。");
	}

	private void BuildAbout()
	{
		Header("关于");
		Note("RitschyMirrorZHCN  v" + AppInfo.Version);
		Note("© 2026 RitschyRigz（原作者）· MIT 许可证");
		Note("原项目：" + "https://github.com/RitschyRigz/ritschy-mirror".Replace("https://", ""));
		Note("本版本为完全离线构建：不检查更新，不启动 HTTP 服务，不监听网络端口。");
	}

	private string[] DisplayNames()
	{
		return _displays.Select((DisplayInfo d) => $"{d.Index}: {d.DisplayName}  {d.Resolution}{(d.Hdr ? " HDR" : "")}  [{d.Adapter}]").ToArray();
	}

	private static bool HasIdentity(string key, string label)
	{
		if (string.IsNullOrWhiteSpace(key))
		{
			return !string.IsNullOrWhiteSpace(label);
		}
		return true;
	}

	private static string LabelOf(string key, string label)
	{
		if (string.IsNullOrWhiteSpace(label))
		{
			return key;
		}
		return label;
	}

	private int FindByIdentity(string key, string label, int index)
	{
		if (HasIdentity(key, label))
		{
			if (!string.IsNullOrWhiteSpace(key))
			{
				int num = _displays.FindIndex((DisplayInfo d) => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
				if (num >= 0)
				{
					return num;
				}
			}
			if (!string.IsNullOrWhiteSpace(label))
			{
				List<DisplayInfo> list = _displays.FindAll((DisplayInfo d) => string.Equals(d.Friendly, label, StringComparison.OrdinalIgnoreCase));
				if (list.Count == 1)
				{
					return _displays.IndexOf(list[0]);
				}
			}
			return -1;
		}
		if (index < 0 || index >= _displays.Count)
		{
			return -1;
		}
		return index;
	}

	private void StoreSelection(ComboBox combo, bool src)
	{
		int selectedIndex = combo.SelectedIndex;
		if (selectedIndex >= 0 && selectedIndex < _displays.Count)
		{
			DisplayInfo displayInfo = _displays[selectedIndex];
			if (src)
			{
				_cfg.SourceDisplay = selectedIndex;
				_cfg.SourceKey = displayInfo.Key;
				_cfg.SourceLabel = displayInfo.Friendly;
			}
			else
			{
				_cfg.TargetDisplay = selectedIndex;
				_cfg.TargetKey = displayInfo.Key;
				_cfg.TargetLabel = displayInfo.Friendly;
			}
			SaveCfg();
		}
	}

	private void RefreshDisplays()
	{
		_displays = MirrorEngine.EnumerateDisplays();
		string[] array = DisplayNames();
		_loading = true;
		_srcCombo.Items.Clear();
		ComboBox.ObjectCollection items = _srcCombo.Items;
		object[] items2 = array;
		items.AddRange(items2);
		_dstCombo.Items.Clear();
		ComboBox.ObjectCollection items3 = _dstCombo.Items;
		items2 = array;
		items3.AddRange(items2);
		int num = FindByIdentity(_cfg.SourceKey, _cfg.SourceLabel, _cfg.SourceDisplay);
		int num2 = FindByIdentity(_cfg.TargetKey, _cfg.TargetLabel, _cfg.TargetDisplay);
		_srcCombo.SelectedIndex = ((num >= 0) ? num : (-1));
		_dstCombo.SelectedIndex = ((num2 >= 0) ? num2 : (-1));
		_loading = false;
	}

	private bool HasWindowIdentity()
	{
		if (string.IsNullOrWhiteSpace(_cfg.WindowExe))
		{
			return !string.IsNullOrWhiteSpace(_cfg.WindowTitle);
		}
		return true;
	}

	private string WindowLabel()
	{
		if (!string.IsNullOrWhiteSpace(_cfg.WindowExe))
		{
			return _cfg.WindowTitle + " (" + _cfg.WindowExe + ")";
		}
		return _cfg.WindowTitle;
	}

	private int FindWindowIndex()
	{
		if (!HasWindowIdentity())
		{
			return -1;
		}
		int num = _windows.FindIndex((WindowInfo w) => string.Equals(w.Exe, _cfg.WindowExe, StringComparison.OrdinalIgnoreCase) && string.Equals(w.Title, _cfg.WindowTitle, StringComparison.OrdinalIgnoreCase));
		if (num >= 0)
		{
			return num;
		}
		int num2 = _windows.FindIndex((WindowInfo w) => string.Equals(w.Exe, _cfg.WindowExe, StringComparison.OrdinalIgnoreCase));
		if (num2 >= 0)
		{
			return num2;
		}
		return _windows.FindIndex((WindowInfo w) => string.Equals(w.Title, _cfg.WindowTitle, StringComparison.OrdinalIgnoreCase));
	}

	private void StoreWindow()
	{
		int selectedIndex = _winCombo.SelectedIndex;
		if (selectedIndex >= 0 && selectedIndex < _windows.Count)
		{
			WindowInfo windowInfo = _windows[selectedIndex];
			_cfg.WindowExe = windowInfo.Exe;
			_cfg.WindowTitle = windowInfo.Title;
			_cfg.CaptureMode = "window";
			_loading = true;
			SelectChoice(_modeCombo, "window");
			_loading = false;
			SaveCfg();
		}
	}

	private void RefreshWindows()
	{
		_windows = WindowEnum.List();
		_loading = true;
		_winCombo.Items.Clear();
		ComboBox.ObjectCollection items = _winCombo.Items;
		object[] items2 = _windows.Select((WindowInfo w) => w.DisplayName).ToArray();
		items.AddRange(items2);
		int num = FindWindowIndex();
		_winCombo.SelectedIndex = ((num >= 0) ? num : (-1));
		_loading = false;
	}

	private static bool IsLoginAutostart()
	{
		return LoginAutostart.IsEnabled();
	}

	private void SetLoginAutostart(bool on)
	{
		if (!_loading)
		{
			_loginAutostart = on;
			MarkDirty();
		}
	}

	private void ApplyLoginAutostart(bool on)
	{
		bool ok = on ? LoginAutostart.TryEnable(_engine.Log) : LoginAutostart.TryDisable(_engine.Log);
		if (!ok)
		{
			MessageBox.Show(this, "登录自启动的任务计划更新失败，请打开日志查看原因。\r\n其他设置已保存。", "RitschyMirrorZHCN", MessageBoxButtons.OK, MessageBoxIcon.Warning);
		}
	}
}
