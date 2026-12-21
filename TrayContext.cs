using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RitschyMirror;

public sealed class TrayContext : ApplicationContext
{
	private const string AutostartAfterRestartArgument = "--autostart-after-restart";

	private readonly string _baseDir;

	private readonly string _appSettingsPath;

	private readonly MirrorEngine _engine;

	private readonly AppSettings _app;

	private readonly NotifyIcon _tray;

	private readonly ToolStripMenuItem _toggleItem;

	private readonly System.Windows.Forms.Timer _uiTimer;

	private SettingsForm? _settings;

	private readonly Icon _iconOn;

	private readonly Icon _iconOff;

	private bool? _lastRunning;

	private bool _launchedByLogonTask;

	private bool _startupAutoStartPending;

	private bool _simulatedTrayClick;

	private bool _autoStartAfterRestart;

	private DateTime _startupAutoStartDeadlineUtc;

	private DateTime _nextAutoStartAttemptUtc;

	private DateTime? _startupHealthySinceUtc;

	private int _startupAttempts;

	private string _lastStartupWaitReason = "";

	private const int StartupWindowSeconds = 180;

	private const int StartupStableSeconds = 8;

	private EventWaitHandle? _showEvent;

	private RegisteredWaitHandle? _showReg;

	private readonly Control _marshal = new Control();

	public TrayContext(string[]? args = null)
	{
		_baseDir = AppContext.BaseDirectory;
		_appSettingsPath = Path.Combine(_baseDir, "app_settings.json");
		_app = AppSettings.Load(_appSettingsPath);
		_engine = new MirrorEngine(_baseDir);
		_launchedByLogonTask = args != null && Array.Exists(args, (string a) => string.Equals(a, LoginAutostart.AutostartArgument, StringComparison.OrdinalIgnoreCase));
		_autoStartAfterRestart = args != null && Array.Exists(args, (string a) => string.Equals(a, AutostartAfterRestartArgument, StringComparison.OrdinalIgnoreCase));
		_engine.StopRequested += CancelStartupAutoStart;

		// Upgrade path for 1.3.3 users: replace the old HKCU Run value by a logon task.
		LoginAutostart.MigrateLegacyIfNeeded(_engine.Log);
		// Refresh the registered definition on task launch so an existing 1.3.4 task
		// without this update loses its trigger delay and runs the 3-second in-app flow.
		if (_launchedByLogonTask)
		{
			LoginAutostart.TryEnable(_engine.Log);
		}

		_iconOn = AppIcon.LoadStatus(running: true);
		_iconOff = AppIcon.LoadStatus(running: false);
		_ = _marshal.Handle;
		_toggleItem = new ToolStripMenuItem("开始镜像", null, delegate
		{
			ToggleMirror();
		});
		ContextMenuStrip contextMenuStrip = new ContextMenuStrip
		{
			Items =
			{
				(ToolStripItem)_toggleItem,
				(ToolStripItem)new ToolStripMenuItem("设置…", null, delegate
				{
					OpenSettings();
				}),
				(ToolStripItem)new ToolStripMenuItem("打开日志", null, delegate
				{
					OpenLog();
				}),
				(ToolStripItem)new ToolStripSeparator(),
				(ToolStripItem)new ToolStripMenuItem("退出", null, delegate
				{
					Quit();
				})
			}
		};
		_tray = new NotifyIcon
		{
			Icon = _iconOff,
			Text = "RitschyMirrorZHCN",
			Visible = true,
			ContextMenuStrip = contextMenuStrip
		};
		_tray.DoubleClick += delegate
		{
			OpenSettings();
		};
		try
		{
			_showEvent = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, Program.ShowSettingsEvent);
			_showReg = ThreadPool.RegisterWaitForSingleObject(_showEvent, delegate
			{
				try
				{
					_marshal.BeginInvoke(OpenSettings);
				}
				catch
				{
				}
			}, null, -1, executeOnlyOnce: false);
		}
		catch
		{
		}
		if (_app.AutostartMirror)
		{
			if (_launchedByLogonTask)
			{
				BeginStartupAutoStart();
			}
			else
			{
				string? error = _engine.Preflight();
				if (error == null)
				{
					_engine.Start();
				}
				else
				{
					_engine.Log("已跳过启动时自动镜像：" + error);
				}
			}
		}
		else if (_launchedByLogonTask)
		{
			_engine.Log("登录自启动：登录任务已启动应用；设置中未开启“应用启动时自动开始镜像”，本次仅驻留托盘。");
		}
		_uiTimer = new System.Windows.Forms.Timer
		{
			Interval = 1000
		};
		_uiTimer.Tick += delegate
		{
			RefreshUi();
			AdvanceStartupAutoStart();
		};
		_uiTimer.Start();
		RefreshUi();
		if (args != null && Array.Exists(args, (string a) => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
		{
			OpenSettings();
		}
	}

	private void BeginStartupAutoStart()
	{
		DateTime now = DateTime.UtcNow;
		_startupAutoStartPending = true;
		_startupAutoStartDeadlineUtc = now.AddSeconds(StartupWindowSeconds);
		_nextAutoStartAttemptUtc = now.AddSeconds(3);
		_startupHealthySinceUtc = null;
		_startupAttempts = 0;
		_lastStartupWaitReason = "";
		if (_autoStartAfterRestart)
		{
			_engine.Log("登录自启动：软件已在启动镜像前完成一次重启，当前为重启后的新实例，镜像关闭；等待 3 秒后模拟手动点击托盘“开始镜像”。");
		}
		else
		{
			_engine.Log("登录自启动：已由任务计划以管理员令牌启动，当前镜像关闭；等待 3 秒后先重启软件一次，再由新实例模拟手动点击托盘“开始镜像”。");
		}
	}

	private void CancelStartupAutoStart()
	{
		if (_startupAutoStartPending)
		{
			_startupAutoStartPending = false;
			_startupHealthySinceUtc = null;
			_engine.Log("登录自启动：检测到手动停止或退出，已取消后续自动启动重试。");
		}
	}

	private void ReportStartupWait(string reason)
	{
		if (!string.Equals(reason, _lastStartupWaitReason, StringComparison.Ordinal))
		{
			_lastStartupWaitReason = reason;
			_engine.Log(reason);
		}
	}

	private void AdvanceStartupAutoStart()
	{
		if (!_startupAutoStartPending)
		{
			return;
		}
		DateTime now = DateTime.UtcNow;
		if (_engine.IsRunning)
		{
			if (!_startupHealthySinceUtc.HasValue)
			{
				_startupHealthySinceUtc = now;
			}
			if (now - _startupHealthySinceUtc.Value >= TimeSpan.FromSeconds(StartupStableSeconds))
			{
				_startupAutoStartPending = false;
				_engine.Log("登录自启动：镜像已稳定运行（本次启动尝试 " + _startupAttempts + " 次）。");
			}
			return;
		}
		_startupHealthySinceUtc = null;
		if (now >= _startupAutoStartDeadlineUtc)
		{
			_startupAutoStartPending = false;
			string last = string.IsNullOrWhiteSpace(_lastStartupWaitReason) ? _engine.LastError : _lastStartupWaitReason;
			_engine.Log("登录自启动：" + StartupWindowSeconds + " 秒内未能启动镜像，已停止重试。" + (string.IsNullOrWhiteSpace(last) ? "" : " 最后原因：" + last) + " 可在托盘手动开始镜像或打开设置检查。");
			return;
		}
		if (now < _nextAutoStartAttemptUtc)
		{
			return;
		}
		if (!IsShellReady())
		{
			ReportStartupWait("登录自启动：等待 Windows 桌面和任务栏（explorer.exe）就绪…");
			_nextAutoStartAttemptUtc = now.AddMilliseconds(750);
			return;
		}
		string? error = _engine.Preflight();
		if (error != null)
		{
			ReportStartupWait("登录自启动：等待镜像环境就绪：" + error);
			_nextAutoStartAttemptUtc = now.AddSeconds(2);
			return;
		}
		_startupAttempts++;
		_lastStartupWaitReason = "";
		if (_autoStartAfterRestart && (_startupAttempts == 1 || _startupAttempts % 5 == 0))
		{
			_engine.Log("登录自启动：桌面、显示器与配置预检已通过，模拟手动点击托盘“开始镜像”（第 " + _startupAttempts + " 次尝试）。");
		}
		if (!_autoStartAfterRestart)
		{
			if (_startupAttempts == 1 || _startupAttempts % 5 == 0)
			{
				_engine.Log("登录自启动：桌面、显示器与配置预检已通过，先调用现有重启助手重启软件一次，再由重启后的新实例开始镜像。");
			}
			try
			{
				RestartApplicationCore(new string[2] { LoginAutostart.AutostartArgument, AutostartAfterRestartArgument });
				return;
			}
			catch (Exception ex)
			{
				_engine.Log("登录自启动：启动镜像前自动重启失败，改为在当前实例模拟手动点击托盘“开始镜像”：" + ex.Message);
			}
		}
		_simulatedTrayClick = true;
		try
		{
			// Execute the exact same menu-item Click handler as a manual tray click.
			_toggleItem.PerformClick();
		}
		finally
		{
			_simulatedTrayClick = false;
		}
		_startupHealthySinceUtc = _engine.IsRunning ? now : (DateTime?)null;
		_nextAutoStartAttemptUtc = now.AddSeconds(2);
	}

	private void ToggleMirror()
	{
		if (!_simulatedTrayClick)
		{
			CancelStartupAutoStart();
		}
		if (_engine.IsRunning)
		{
			_engine.Stop();
		}
		else
		{
			string? error = _engine.Preflight();
			if (error != null)
			{
				_tray.ShowBalloonTip(4000, "RitschyMirrorZHCN", error + "。", ToolTipIcon.Warning);
				RefreshUi();
				return;
			}
			_engine.Start();
		}
		RefreshUi();
	}

	private void OpenSettings()
	{
		SettingsForm? settings = _settings;
		if (settings != null && !settings.IsDisposed)
		{
			if (settings.WindowState == FormWindowState.Minimized)
			{
				settings.WindowState = FormWindowState.Normal;
			}
			settings.Show();
			settings.Activate();
		}
		else
		{
			settings = new SettingsForm(_engine, _appSettingsPath, _app, RestartApplication);
			settings.FormClosed += delegate
			{
				_settings = null;
			};
			_settings = settings;
			settings.Show();
		}
	}

	private void OpenLog()
	{
		try
		{
			if (!File.Exists(_engine.LogPath))
			{
				File.WriteAllText(_engine.LogPath, "");
			}
			Process.Start(new ProcessStartInfo("notepad.exe", "\"" + _engine.LogPath + "\"")
			{
				UseShellExecute = true
			});
		}
		catch (Exception ex)
		{
			_engine.Log("打开日志失败：" + ex.Message);
		}
	}

	private void RefreshUi()
	{
		bool isRunning = _engine.IsRunning;
		_toggleItem.Text = isRunning ? "停止镜像" : "开始镜像";
		_tray.Text = "RitschyMirrorZHCN — " + (isRunning ? "运行中" : "空闲");
		if (_lastRunning != isRunning)
		{
			_lastRunning = isRunning;
			_tray.Icon = isRunning ? _iconOn : _iconOff;
		}
	}

	private void Quit()
	{
		_uiTimer.Stop();
		_startupAutoStartPending = false;
		_engine.StopRequested -= CancelStartupAutoStart;
		try
		{
			_showReg?.Unregister(null);
		}
		catch
		{
		}
		try
		{
			_showEvent?.Dispose();
		}
		catch
		{
		}
		try
		{
			_engine.Stop();
		}
		catch
		{
		}
		_tray.Visible = false;
		_tray.Dispose();
		try
		{
			_marshal.Dispose();
		}
		catch
		{
		}
		ExitThread();
	}

	public void RestartApplication()
	{
		RestartApplicationCore(Array.Empty<string>());
	}

	private void RestartApplicationCore(string[] restartArguments)
	{
		string executable = Environment.ProcessPath ?? throw new InvalidOperationException("无法解析当前exe路径");
		ProcessStartInfo startInfo = new ProcessStartInfo
		{
			FileName = executable,
			UseShellExecute = false,
			CreateNoWindow = true,
			WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory,
			ArgumentList =
			{
				"--restart-after-exit",
				Environment.ProcessId.ToString(),
				executable
			}
		};
		foreach (string restartArgument in restartArguments)
		{
			startInfo.ArgumentList.Add(restartArgument);
		}
		Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动重启助手");
		try
		{
			process.PriorityClass = ProcessPriorityClass.Normal;
		}
		catch
		{
		}
		Quit();
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint FindWindow(string? lpClassName, string? lpWindowName);

	private static bool IsShellReady()
	{
		return FindWindow("Shell_TrayWnd", null) != IntPtr.Zero;
	}
}
