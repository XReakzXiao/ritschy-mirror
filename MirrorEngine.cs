using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Vortice;
using Vortice.DXGI;
using Vortice.Direct3D;
using Vortice.Direct3D11;

namespace RitschyMirror;

public sealed class MirrorEngine
{
	private enum SessionResult
	{
		Stopped,
		Lost,
		Fatal
	}

	[Flags]
	private enum ExecutionState : uint
	{
		Continuous = 0x80000000u,
		SystemRequired = 1u,
		DisplayRequired = 2u
	}

	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private readonly object _gate = new object();

	private Thread? _thread;

	private volatile bool _stop;

	/// <summary>用户请求停止镜像时触发，用于取消登录自启动的后续重试。</summary>
	public event Action? StopRequested;

	private const long HealthyFrameThreshold = 300L;

	private const int MaxConsecutiveReinit = 8;

	private const uint CREATE_WAITABLE_TIMER_HIGH_RESOLUTION = 2u;

	private const uint TIMER_ALL_ACCESS = 2031619u;

	public string ConfigPath { get; }

	public string LogPath { get; }

	public string LastError { get; private set; } = "";

	public bool IsRunning => _thread?.IsAlive ?? false;

	public MirrorEngine(string baseDir)
	{
		ConfigPath = Path.Combine(baseDir, "mirror_config.json");
		LogPath = Path.Combine(baseDir, "mirror.log");
	}

	public void Log(string msg)
	{
		string text = $"[{DateTime.Now:HH:mm:ss}] {msg}";
		Console.WriteLine(text);
		try
		{
			File.AppendAllText(LogPath, text + Environment.NewLine);
		}
		catch
		{
		}
	}

	public void Start()
	{
		lock (_gate)
		{
			if (!IsRunning)
			{
				_stop = false;
				LastError = "";
				_thread = new Thread(RenderThreadMain)
				{
					IsBackground = true,
					Name = "MirrorRender"
				};
				_thread.SetApartmentState(ApartmentState.STA);
				_thread.Start();
			}
		}
	}

	public void Stop()
	{
		Thread thread;
		lock (_gate)
		{
			_stop = true;
			thread = _thread;
		}
		if (thread != null && thread.IsAlive && Thread.CurrentThread != thread)
		{
			thread.Join(4000);
		}
		lock (_gate)
		{
			_thread = null;
		}
		try
		{
			StopRequested?.Invoke();
		}
		catch
		{
		}
	}

	public void Restart()
	{
		Stop();
		Start();
	}

	public static string MakeKey(string devicePath, string friendly, string gdiName)
	{
		if (!string.IsNullOrWhiteSpace(devicePath))
		{
			return "path:" + devicePath;
		}
		if (!string.IsNullOrWhiteSpace(friendly))
		{
			return "edid:" + friendly;
		}
		return "gdi:" + gdiName;
	}

	public static (int idx, string error) ResolveSelection(string key, string label, int index, IReadOnlyList<(string Key, string Label)> displays, string role)
	{
		if (displays.Count == 0)
		{
			return (idx: -1, error: "未检测到显示器");
		}
		if (!string.IsNullOrWhiteSpace(key) || !string.IsNullOrWhiteSpace(label))
		{
			if (!string.IsNullOrWhiteSpace(key))
			{
				for (int i = 0; i < displays.Count; i++)
				{
					if (string.Equals(displays[i].Key, key, StringComparison.OrdinalIgnoreCase))
					{
						return (idx: i, error: "");
					}
				}
			}
			if (!string.IsNullOrWhiteSpace(label))
			{
				int item = -1;
				int num = 0;
				for (int j = 0; j < displays.Count; j++)
				{
					if (string.Equals(displays[j].Label, label, StringComparison.OrdinalIgnoreCase))
					{
						item = j;
						num++;
					}
				}
				if (num == 1)
				{
					return (idx: item, error: "");
				}
			}
			string text = (string.IsNullOrWhiteSpace(label) ? key : label);
			return (idx: -1, error: role + "显示器“" + text + "”未连接");
		}
		return (idx: Math.Clamp(index, 0, displays.Count - 1), error: "");
	}

	public string? Preflight()
	{
		List<DisplayInfo> list = EnumerateDisplays();
		if (list.Count == 0)
		{
			return "未检测到显示器";
		}
		MirrorConfig mirrorConfig = MirrorConfig.Load(ConfigPath);
		List<(string, string)> displays = list.Select((DisplayInfo d) => (Key: d.Key, Label: d.Friendly)).ToList();
		string item = ResolveSelection(mirrorConfig.SourceKey, mirrorConfig.SourceLabel, mirrorConfig.SourceDisplay, displays, "来源").error;
		if (item.Length != 0)
		{
			return item;
		}
		string item2 = ResolveSelection(mirrorConfig.TargetKey, mirrorConfig.TargetLabel, mirrorConfig.TargetDisplay, displays, "目标").error;
		if (item2.Length != 0)
		{
			return item2;
		}
		return null;
	}

	private void RenderThreadMain()
	{
		int num = 0;
		while (!_stop)
		{
			long num2 = 0L;
			SessionResult sessionResult;
			try
			{
				(sessionResult, num2) = RunSession();
			}
			catch (Exception ex)
			{
				LastError = ex.Message;
				Log("错误（渲染会话）：" + ex);
				sessionResult = SessionResult.Lost;
			}
			if (_stop || sessionResult == SessionResult.Stopped || sessionResult == SessionResult.Fatal)
			{
				break;
			}
			if (num2 >= 300)
			{
				num = 0;
			}
			num++;
			if (num > 8)
			{
				LastError = "多次重试后仍无法恢复镜像，已停止。";
				Log("中止：" + LastError);
				break;
			}
			int num3 = Math.Min(5000, 250 * (1 << Math.Min(num - 1, 4)));
			Log($"镜像中断 — 将在 {num3} ms 后完整重建（第 {num}/{8} 次尝试）。");
			InterruptibleSleep(num3);
		}
		Log("渲染线程已结束。");
	}

	private void InterruptibleSleep(int ms)
	{
		for (int i = 0; i < ms; i += 50)
		{
			if (_stop)
			{
				break;
			}
			Thread.Sleep(Math.Min(50, ms - i));
		}
	}

	private bool TryRecoverCapture(ICaptureSource capture)
	{
		for (int i = 0; i < 5; i++)
		{
			if (_stop)
			{
				break;
			}
			if (capture.Recover())
			{
				Log("画面来源已恢复。");
				return true;
			}
			InterruptibleSleep(120);
		}
		return false;
	}

	private (SessionResult result, long frames) RunSession()
	{
		LastError = "";
		MirrorConfig mirrorConfig = MirrorConfig.Load(ConfigPath);
		Log("RitschyMirrorZHCN 开始渲染。");
		IDXGIFactory2 iDXGIFactory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(debug: false);
		Dictionary<string, MonitorMeta> monitorMeta = MonitorNames.GetMonitorMeta();
		List<IDXGIAdapter1> list = new List<IDXGIAdapter1>();
		List<(IDXGIAdapter1, IDXGIOutput6, int, int, int, int, bool, string, string, string)> list2 = new List<(IDXGIAdapter1, IDXGIOutput6, int, int, int, int, bool, string, string, string)>();
		ID3D11Device device = null;
		ID3D11DeviceContext immediateContext = null;
		ICaptureSource captureSource = null;
		Win32Window win32Window = null;
		Renderer renderer = null;
		PerformanceBoost boost = null;
		nint num = IntPtr.Zero;
		bool flag = false;
		try
		{
			IDXGIAdapter1 adapterOut;
			for (uint num2 = 0u; !iDXGIFactory.EnumAdapters1(num2, out adapterOut).Failure; num2++)
			{
				if ((object)adapterOut == null)
				{
					break;
				}
				list.Add(adapterOut);
				string description = adapterOut.Description1.Description;
				IDXGIOutput outputOut;
				for (uint num3 = 0u; !adapterOut.EnumOutputs(num3, out outputOut).Failure; num3++)
				{
					if ((object)outputOut == null)
					{
						break;
					}
					IDXGIOutput6 iDXGIOutput = outputOut.QueryInterface<IDXGIOutput6>();
					OutputDescription1 description2 = iDXGIOutput.Description1;
					bool flag2 = description2.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020 || description2.ColorSpace == ColorSpaceType.RgbFullG10NoneP709;
					RawRect desktopCoordinates = description2.DesktopCoordinates;
					monitorMeta.TryGetValue(description2.DeviceName, out var value);
					string text = value.Friendly ?? "";
					string item = MakeKey(value.DevicePath ?? "", text, description2.DeviceName);
					list2.Add((adapterOut, iDXGIOutput, desktopCoordinates.Left, desktopCoordinates.Top, desktopCoordinates.Right, desktopCoordinates.Bottom, flag2, description2.DeviceName + " [" + description + "]", text, item));
					outputOut.Dispose();
					Log($"  显示器 {list2.Count - 1}: {description2.DeviceName} ({((text.Length > 0) ? text : "未知")})  {desktopCoordinates.Right - desktopCoordinates.Left}x{desktopCoordinates.Bottom - desktopCoordinates.Top}  HDR={flag2}  [{description}]");
				}
			}
			if (list2.Count == 0)
			{
				Log("未检测到显示器。");
				LastError = "未检测到显示器";
				return (result: SessionResult.Fatal, frames: 0L);
			}
			List<(string, string)> displays = list2.Select<(IDXGIAdapter1, IDXGIOutput6, int, int, int, int, bool, string, string, string), (string, string)>(((IDXGIAdapter1 Adapter, IDXGIOutput6 Output, int L, int T, int R, int B, bool Hdr, string Name, string Friendly, string Key) tuple6) => (Key: tuple6.Rest.Item3, Label: tuple6.Rest.Item2)).ToList();
			var (num4, text2) = ResolveSelection(mirrorConfig.TargetKey, mirrorConfig.TargetLabel, mirrorConfig.TargetDisplay, displays, "目标");
			if (text2.Length != 0)
			{
				Log("启动已取消：" + text2);
				LastError = text2;
				return (result: SessionResult.Fatal, frames: 0L);
			}
			(IDXGIAdapter1, IDXGIOutput6, int, int, int, int, bool, string, string, string) tuple2 = list2[num4];
			string text3 = mirrorConfig.ResolveOutputMode();
			string text4 = mirrorConfig.ResolveCaptureMode();
			FeatureLevel[] featureLevels = new FeatureLevel[2]
			{
				FeatureLevel.Level_11_1,
				FeatureLevel.Level_11_0
			};
			if (text4 == "window")
			{
				var (num5, text5) = WindowEnum.Resolve(mirrorConfig.WindowExe, mirrorConfig.WindowTitle);
				if (text5.Length != 0 || num5 == IntPtr.Zero)
				{
					string text6 = ((text5.Length != 0) ? text5 : "未选择窗口");
					Log("启动已取消：" + text6);
					LastError = text6;
					return (result: SessionResult.Fatal, frames: 0L);
				}
				D3D11.D3D11CreateDevice((IDXGIAdapter?)tuple2.Item1, DriverType.Unknown, DeviceCreationFlags.BgraSupport, featureLevels, out device, out immediateContext).CheckError();
				bool flag3 = false;
				if (GetWindowRect(num5, out var lpRect))
				{
					int num6 = (lpRect.Left + lpRect.Right) / 2;
					int num7 = (lpRect.Top + lpRect.Bottom) / 2;
					foreach (var item2 in list2)
					{
						if (num6 >= item2.Item3 && num6 < item2.Item5 && num7 >= item2.Item4 && num7 < item2.Item6)
						{
							flag3 = item2.Item7;
							break;
						}
					}
				}
				Log($"来源 = 窗口“{mirrorConfig.WindowTitle}”({mirrorConfig.WindowExe})，目标 = 显示器 {num4}（{tuple2.Rest.Item1}），output_mode={text3}，layout={mirrorConfig.LayoutMode}，HDR={flag3}");
				captureSource = new WindowCapture(device, num5, flag3, mirrorConfig.ShowCursor);
			}
			else
			{
				var (num8, text7) = ResolveSelection(mirrorConfig.SourceKey, mirrorConfig.SourceLabel, mirrorConfig.SourceDisplay, displays, "来源");
				if (text7.Length != 0)
				{
					Log("启动已取消：" + text7);
					LastError = text7;
					return (result: SessionResult.Fatal, frames: 0L);
				}
				(IDXGIAdapter1, IDXGIOutput6, int, int, int, int, bool, string, string, string) tuple5 = list2[num8];
				D3D11.D3D11CreateDevice((IDXGIAdapter?)tuple5.Item1, DriverType.Unknown, DeviceCreationFlags.BgraSupport, featureLevels, out device, out immediateContext).CheckError();
				Log($"来源 = 显示器 {num8}（{tuple5.Rest.Item1}），目标 = 显示器 {num4}（{tuple2.Rest.Item1}），output_mode={text3}，layout={mirrorConfig.LayoutMode}");
				captureSource = new DuplicationCapture(device, tuple5.Item2);
			}
			bool num9 = text3 == "windowed";
			int x;
			int y;
			int num10;
			int num11;
			bool borderless;
			if (num9)
			{
				x = 100;
				y = 100;
				num10 = mirrorConfig.WindowWidth;
				num11 = mirrorConfig.WindowHeight;
				borderless = false;
			}
			else
			{
				x = tuple2.Item3;
				y = tuple2.Item4;
				num10 = tuple2.Item5 - tuple2.Item3;
				num11 = tuple2.Item6 - tuple2.Item4;
				borderless = true;
			}
			Log("步骤：创建窗口…");
			win32Window = new Win32Window("RitschyMirrorZHCN", x, y, num10, num11, borderless, mirrorConfig.HideTaskbarIcon);
			Log("步骤：创建渲染器/交换链…");
			int num12 = mirrorConfig.ResolveRenderScale();
			int num13 = Math.Max(1, (int)Math.Round((double)(num10 * num12) / 100.0, MidpointRounding.AwayFromZero));
			int num14 = Math.Max(1, (int)Math.Round((double)(num11 * num12) / 100.0, MidpointRounding.AwayFromZero));
			renderer = new Renderer(iDXGIFactory, device, immediateContext, win32Window.Hwnd, num13, num14, mirrorConfig.OutputBitDepth);
			Log($"采集 {captureSource.Width}x{captureSource.Height} HDR={captureSource.InputIsHdr} → 输出 {num10}x{num11}（{((mirrorConfig.OutputBitDepth >= 10) ? "10 位" : "8 位")}；镜像渲染 {num13}x{num14}，{num12}%；帧率上限 {((mirrorConfig.ResolveMaxFps() > 0) ? (mirrorConfig.ResolveMaxFps() + " FPS") : "跟随 VSync")}；优先级 {mirrorConfig.ResolvePriorityMode()}）。");
			Log(captureSource.InputIsHdr ? $"来源为 HDR → 色调映射{(mirrorConfig.TonemapEnabled ? "已开启" : "已关闭")}（峰值 {mirrorConfig.SourcePeakNits:F0} nits，白点 {mirrorConfig.TargetPaperwhite:F0} nits）。" : "来源为 SDR → 原样直通，不进行色调映射（source_peak_nits/target_paperwhite 在此模式下不起作用）。");
			if (!num9 && text3 == "fullscreen_block")
			{
				win32Window.EnableCursorBlock(tuple2.Item3, tuple2.Item4, tuple2.Item5, tuple2.Item6);
				Log("已启用鼠标锁定（fullscreen_block）。");
			}
			if (mirrorConfig.KeepAwake)
			{
				KeepAwakeBegin();
				flag = true;
			}
			try
			{
				boost = PerformanceBoost.Apply(device, mirrorConfig.ResolvePriorityMode(), mirrorConfig.GpuRealtimeExperiment, Log);
			}
			catch (Exception ex)
			{
				Log("性能：优先级设置失败（继续正常运行）：" + ex.Message);
			}
			num = CreateWaitableTimerExW(IntPtr.Zero, null, 2u, 2031619u);
			bool inputIsHdr = captureSource.InputIsHdr;
			int num15 = 0;
			long num16 = 0L;
			SessionResult sessionResult = SessionResult.Stopped;
			Stopwatch stopwatch = Stopwatch.StartNew();
			long statWindowStart = Stopwatch.GetTimestamp();
			long statAcquireTicks = 0L;
			long statRenderTicks = 0L;
			long statPresentTicks = 0L;
			long statMaxAcquire = 0L;
			long statMaxPresent = 0L;
			long statMaxGap = 0L;
			long num17 = 0L;
			long statSlowTicks = 0L;
			long statObservedTicks = 0L;
			long num18 = 0L;
			long num19 = 0L;
			int statFrames = 0;
			int statNewFrames = 0;
			int statRepeats = 0;
			int statEmpty = 0;
			int statStutters = 0;
			int num20 = 0;
			int statPresentSkips = 0;
			int num21 = 0;
			long statSlow30Ticks = 0L;
			long num22 = 0L;
			bool flag4 = false;
			int pacingFps;
			int num23 = (pacingFps = mirrorConfig.ResolveMaxFps());
			int num24 = 0;
			double num25 = -1.0;
			bool flag5 = false;
			bool flag6 = false;
			while (win32Window.Running && !_stop)
			{
				win32Window.PumpMessages();
				try
				{
					boost?.PulseGpuRealtime(Log);
				}
				catch
				{
				}
				if ((num15 & 0xFF) == 0)
				{
					captureSource.RefreshSourceState();
					if (captureSource.InputIsHdr != inputIsHdr)
					{
						inputIsHdr = captureSource.InputIsHdr;
						Log(inputIsHdr ? "来源已切换为 HDR → 启用色调映射。" : "来源已切换为 SDR → 原样直通，不进行色调映射。");
					}
				}
				long timestamp = Stopwatch.GetTimestamp();
				if (flag6)
				{
					long num26 = timestamp;
					bool num27 = renderer.Present(mirrorConfig.Vsync, nonBlocking: true);
					long timestamp2 = Stopwatch.GetTimestamp();
					long num28 = timestamp2 - num26;
					statPresentTicks += num28;
					if (num28 > statMaxPresent)
					{
						statMaxPresent = num28;
					}
					if (num27)
					{
						flag6 = false;
						num16++;
						statFrames++;
						double num29 = (double)num28 * 1000.0 / (double)Stopwatch.Frequency;
						num25 = ((num25 < 0.0) ? num29 : (num25 * 0.75 + num29 * 0.25));
						if (num17 != 0L)
						{
							long num30 = timestamp2 - num17;
							if (num30 > statMaxGap)
							{
								statMaxGap = num30;
							}
							statObservedTicks += num30;
							num19 += num30;
							double num31 = (double)num30 * 1000.0 / (double)Stopwatch.Frequency;
							CheckGpuRealtimeStall(num31);
							if (num31 > 20.833333333333332)
							{
								statSlowTicks += num30;
								num18 += num30;
							}
							if (num31 > 33.333333333333336)
							{
								statStutters++;
								num20++;
								statSlow30Ticks += num30;
								num22 += num30;
							}
						}
						num17 = timestamp2;
					}
					else
					{
						statPresentSkips++;
						num21++;
						CheckGpuRealtimeSkipPressure();
						if (mirrorConfig.NonBlockingPresent && mirrorConfig.AdaptivePacing && num23 > 40 && !flag5)
						{
							num24 += 4;
							if (num24 >= 8)
							{
								flag5 = true;
								pacingFps = 40;
								num24 = 0;
								Log($"性能：非阻塞Present连续暂未接收（DO_NOT_WAIT跳过，GPU压力），自动把输出目标从 {num23} 降到 40 FPS；本次会话保持，重启镜像恢复。");
							}
						}
					}
					PaceFrame(pacingFps, timestamp, num);
					LogPerfWindow(force: false);
					continue;
				}
				bool flag7;
				try
				{
					flag7 = captureSource.TryAcquire(immediateContext, 0);
				}
				catch (Exception ex2)
				{
					Log("画面来源丢失（" + ex2.Message + "），正在重建。");
					if (!TryRecoverCapture(captureSource))
					{
						Log("桌面复制恢复失败 → 完整重建渲染链。");
						sessionResult = SessionResult.Lost;
						break;
					}
					continue;
				}
				long timestamp3 = Stopwatch.GetTimestamp();
				if ((object)captureSource.Srv == null)
				{
					statEmpty++;
					if (flag7)
					{
						statNewFrames++;
					}
					Thread.Sleep(1);
					LogPerfWindow(force: false);
					continue;
				}
				if (flag7)
				{
					statNewFrames++;
					long num32 = timestamp3 - timestamp;
					statAcquireTicks += num32;
					if (num32 > statMaxAcquire)
					{
						statMaxAcquire = num32;
					}
				}
				else
				{
					statRepeats++;
				}
				long timestamp4 = Stopwatch.GetTimestamp();
				renderer.Render(captureSource, mirrorConfig);
				long timestamp5 = Stopwatch.GetTimestamp();
				bool num33 = renderer.Present(mirrorConfig.Vsync, mirrorConfig.NonBlockingPresent);
				long timestamp6 = Stopwatch.GetTimestamp();
				if (!flag4)
				{
					flag4 = true;
					Log($"性能：采集路径=安全拷贝快照（独立纹理，立即释放源帧；已回退曾引起白闪的零拷贝试验）；输出采用固定节拍，来源缺帧时重复上一张；使用DXGI默认呈现队列；非阻塞Present={mirrorConfig.NonBlockingPresent}（DO_NOT_WAIT）。");
				}
				statRenderTicks += timestamp5 - timestamp4;
				statPresentTicks += timestamp6 - timestamp5;
				if (timestamp6 - timestamp5 > statMaxPresent)
				{
					statMaxPresent = timestamp6 - timestamp5;
				}
				if (num33)
				{
					num16++;
					statFrames++;
					double num34 = (double)(timestamp6 - timestamp5) * 1000.0 / (double)Stopwatch.Frequency;
					num25 = ((num25 < 0.0) ? num34 : (num25 * 0.75 + num34 * 0.25));
					if (mirrorConfig.AdaptivePacing && num23 > 40 && !flag5)
					{
						num24 = ((!(num25 > 5.5)) ? Math.Max(0, num24 - 2) : (num24 + 1));
						if (num24 >= 8)
						{
							flag5 = true;
							pacingFps = 40;
							num24 = 0;
							Log($"性能：检测到持续GPU压力（Present平滑耗时 {num25:F1} ms），自动把输出目标从 {num23} 降到 40 FPS 以保持平滑；本次会话保持，重启镜像恢复。");
						}
					}
					if (num17 != 0L)
					{
						long num35 = timestamp6 - num17;
						if (num35 > statMaxGap)
						{
							statMaxGap = num35;
						}
						statObservedTicks += num35;
						num19 += num35;
						double num36 = (double)num35 * 1000.0 / (double)Stopwatch.Frequency;
						CheckGpuRealtimeStall(num36);
						if (num36 > 20.833333333333332)
						{
							statSlowTicks += num35;
							num18 += num35;
						}
						if (num36 > 33.333333333333336)
						{
							statStutters++;
							num20++;
							statSlow30Ticks += num35;
							num22 += num35;
						}
					}
					num17 = timestamp6;
				}
				else
				{
					flag6 = true;
					statPresentSkips++;
					num21++;
					CheckGpuRealtimeSkipPressure();
					if (mirrorConfig.NonBlockingPresent && mirrorConfig.AdaptivePacing && num23 > 40 && !flag5)
					{
						num24 += 4;
						if (num24 >= 8)
						{
							flag5 = true;
							pacingFps = 40;
							num24 = 0;
							Log($"性能：非阻塞Present暂未接收（DO_NOT_WAIT跳过，GPU压力），自动把输出目标从 {num23} 降到 40 FPS；本次会话保持，重启镜像恢复。");
						}
					}
				}
				PaceFrame(pacingFps, timestamp, num);
				LogPerfWindow(force: false);
			}
			LogPerfWindow(force: true);
			double num37 = Math.Max(0.001, stopwatch.Elapsed.TotalSeconds);
			double num38 = ((num19 > 0) ? ((double)num18 * 100.0 / (double)num19) : 0.0);
			double num39 = ((num19 > 0) ? ((double)num22 * 100.0 / (double)num19) : 0.0);
			Log($"本次渲染 {num16} 帧，用时 {num37:F1} 秒，平均 {(double)num16 / num37:F1} FPS；≥48FPS时间 {100.0 - num38:F1}%、≥30FPS时间 {100.0 - num39:F1}%，卡顿(间隔>33.3ms) {num20} 次 = {(double)num20 * 60.0 / num37:F2} 次/分钟；非阻塞Present跳过 {num21} 次。");
			Log((sessionResult == SessionResult.Lost) ? "渲染会话已丢失，正在清理资源以重新初始化。" : "渲染已结束，正在清理资源。");
			return (result: sessionResult, frames: num16);
			void CheckGpuRealtimeSkipPressure()
			{
				if (boost != null && boost.GpuRealtimeExperimentActive && statPresentSkips >= 20)
				{
					boost.AbortGpuRealtime("RealTime实验下Present连续被跳过20次，未能稳定呈现", Log);
				}
			}
			void LogPerfWindow(bool force)
			{
				long timestamp7 = Stopwatch.GetTimestamp();
				double num40 = (double)(timestamp7 - statWindowStart) / (double)Stopwatch.Frequency;
				if (force || !(num40 < 5.0))
				{
					if (statFrames == 0)
					{
						statWindowStart = timestamp7;
					}
					else
					{
						double num41 = 1000.0 / (double)Stopwatch.Frequency;
						double value2 = ((statNewFrames > 0) ? ((double)statAcquireTicks * num41 / (double)statNewFrames) : 0.0);
						double value3 = ((statFrames > 0) ? ((double)statRenderTicks * num41 / (double)statFrames) : 0.0);
						double value4 = ((statFrames > 0) ? ((double)statPresentTicks * num41 / (double)statFrames) : 0.0);
						double num42 = ((statObservedTicks > 0) ? ((double)statSlowTicks * 100.0 / (double)statObservedTicks) : 0.0);
						double num43 = ((statObservedTicks > 0) ? ((double)statSlow30Ticks * 100.0 / (double)statObservedTicks) : 0.0);
						double num44 = (double)statStutters * 60.0 / Math.Max(0.001, num40);
						string value5 = ((pacingFps > 0 && pacingFps <= 40) ? ((100.0 - num43 >= 95.0 && (double)statFrames / Math.Max(0.001, num40) >= 30.0) ? "高负载达标" : "未达标") : ((num42 <= 5.0 && num44 < 1.0) ? "达标" : "未达标"));
						Log($"性能指标（{num40:F1} 秒，{value5}，当前目标 {((pacingFps > 0) ? (pacingFps + "FPS") : "跟随VSync")}）：输出 {statFrames} 帧 = {(double)statFrames / Math.Max(0.001, num40):F1} FPS；新画面 {statNewFrames} 帧、重复上一画面 {statRepeats} 帧、尚无新画面 {statEmpty} 次；非阻塞Present暂未接收而跳过 {statPresentSkips} 次；≥48FPS时间 {100.0 - num42:F1}%、≥30FPS时间 {100.0 - num43:F1}%；卡顿(间隔>33.3ms) {statStutters} 次 = {num44:F1} 次/分钟；最大间隔 {(double)statMaxGap * num41:F1} ms；平均 获取 {value2:F2} / 渲染提交 {value3:F2} / Present {value4:F2} ms，最大 获取 {(double)statMaxAcquire * num41:F1} / Present {(double)statMaxPresent * num41:F1} ms；" + "采集 安全拷贝快照（源帧已立即释放）。");
						statWindowStart = timestamp7;
						statAcquireTicks = (statRenderTicks = (statPresentTicks = 0L));
						statMaxAcquire = (statMaxPresent = (statMaxGap = 0L));
						statSlowTicks = (statObservedTicks = 0L);
						statSlow30Ticks = 0L;
						statFrames = (statNewFrames = (statRepeats = (statEmpty = (statStutters = (statPresentSkips = 0)))));
					}
				}
			}
		}
		finally
		{
			try
			{
				boost?.Dispose();
			}
			catch
			{
			}
			if (num != IntPtr.Zero)
			{
				try
				{
					CloseHandle(num);
				}
				catch
				{
				}
				num = IntPtr.Zero;
			}
			if (flag)
			{
				try
				{
					KeepAwakeEnd();
				}
				catch
				{
				}
			}
			if (win32Window != null)
			{
				try
				{
					win32Window.DisableCursorBlock();
				}
				catch
				{
				}
			}
			try
			{
				captureSource?.Dispose();
			}
			catch
			{
			}
			try
			{
				renderer?.Dispose();
			}
			catch
			{
			}
			try
			{
				win32Window?.Destroy();
			}
			catch
			{
			}
			try
			{
				immediateContext?.Dispose();
			}
			catch
			{
			}
			try
			{
				device?.Dispose();
			}
			catch
			{
			}
			foreach (var item3 in list2)
			{
				try
				{
					item3.Item2.Dispose();
				}
				catch
				{
				}
			}
			foreach (IDXGIAdapter1 item4 in list)
			{
				try
				{
					item4.Dispose();
				}
				catch
				{
				}
			}
			try
			{
				iDXGIFactory.Dispose();
			}
			catch
			{
			}
		}
		void CheckGpuRealtimeStall(double gapMs)
		{
			if (boost != null && boost.GpuRealtimeExperimentActive && gapMs > 750.0)
			{
				boost.AbortGpuRealtime($"RealTime实验仍出现 {gapMs:F0}ms 输出停顿", Log);
			}
		}
	}

	private void PaceFrame(int maxFps, long frameStartTicks, nint highResTimer)
	{
		if (maxFps <= 0)
		{
			return;
		}
		double num = 1000.0 / (double)maxFps;
		while (!_stop)
		{
			double num2 = (double)(Stopwatch.GetTimestamp() - frameStartTicks) * 1000.0 / (double)Stopwatch.Frequency;
			double num3 = num - num2;
			if (num3 <= 0.0)
			{
				break;
			}
			if (num3 > 0.08 && highResTimer != IntPtr.Zero)
			{
				long dueTime = -Math.Max(1L, (long)(num3 * 10000.0));
				if (SetWaitableTimer(highResTimer, ref dueTime, 0, IntPtr.Zero, IntPtr.Zero, resume: false))
				{
					WaitForSingleObject(highResTimer, (uint)Math.Min(250.0, Math.Ceiling(num3) + 10.0));
					continue;
				}
			}
			if (num3 > 2.0)
			{
				Thread.Sleep((int)Math.Min(num3 - 1.0, 10.0));
			}
			else if (num3 > 0.25)
			{
				Thread.Yield();
			}
			else
			{
				Thread.SpinWait(32);
			}
		}
	}

	private DateTime SafeWriteTime()
	{
		try
		{
			return File.GetLastWriteTimeUtc(ConfigPath);
		}
		catch
		{
			return DateTime.MinValue;
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern ExecutionState SetThreadExecutionState(ExecutionState esFlags);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern nint CreateWaitableTimerExW(nint attrs, string? name, uint flags, uint access);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetWaitableTimer(nint timer, ref long dueTime, int periodMs, nint completion, nint arg, bool resume);

	[DllImport("kernel32.dll")]
	private static extern uint WaitForSingleObject(nint handle, uint milliseconds);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint handle);

	[DllImport("user32.dll")]
	private static extern bool GetWindowRect(nint hWnd, out RECT lpRect);

	private void KeepAwakeBegin()
	{
		ExecutionState executionState = SetThreadExecutionState(ExecutionState.Continuous | ExecutionState.SystemRequired | ExecutionState.DisplayRequired);
		Log((executionState == (ExecutionState)0u) ? "警告：阻止睡眠/熄屏失败（SetThreadExecutionState）。" : "已阻止睡眠和关闭显示器（镜像运行中）。");
	}

	private void KeepAwakeEnd()
	{
		SetThreadExecutionState(ExecutionState.Continuous);
		Log("已恢复系统正常的睡眠/熄屏策略。");
	}

	public static List<DisplayInfo> EnumerateDisplays()
	{
		List<DisplayInfo> list = new List<DisplayInfo>();
		Dictionary<string, MonitorMeta> monitorMeta = MonitorNames.GetMonitorMeta();
		IDXGIFactory2 iDXGIFactory = null;
		try
		{
			iDXGIFactory = DXGI.CreateDXGIFactory2<IDXGIFactory2>(debug: false);
			IDXGIAdapter1 adapterOut;
			for (uint num = 0u; !iDXGIFactory.EnumAdapters1(num, out adapterOut).Failure; num++)
			{
				if ((object)adapterOut == null)
				{
					break;
				}
				string description = adapterOut.Description1.Description;
				IDXGIOutput outputOut;
				for (uint num2 = 0u; !adapterOut.EnumOutputs(num2, out outputOut).Failure; num2++)
				{
					if ((object)outputOut == null)
					{
						break;
					}
					IDXGIOutput6 iDXGIOutput = outputOut.QueryInterface<IDXGIOutput6>();
					OutputDescription1 description2 = iDXGIOutput.Description1;
					bool hdr = description2.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020 || description2.ColorSpace == ColorSpaceType.RgbFullG10NoneP709;
					RawRect desktopCoordinates = description2.DesktopCoordinates;
					monitorMeta.TryGetValue(description2.DeviceName, out var value);
					string friendly = value.Friendly ?? "";
					list.Add(new DisplayInfo
					{
						Index = list.Count,
						Name = description2.DeviceName,
						Friendly = friendly,
						Key = MakeKey(value.DevicePath ?? "", friendly, description2.DeviceName),
						Resolution = $"{desktopCoordinates.Right - desktopCoordinates.Left}x{desktopCoordinates.Bottom - desktopCoordinates.Top}",
						Hdr = hdr,
						Adapter = description,
						Left = desktopCoordinates.Left,
						Top = desktopCoordinates.Top,
						Right = desktopCoordinates.Right,
						Bottom = desktopCoordinates.Bottom
					});
					iDXGIOutput.Dispose();
					outputOut.Dispose();
				}
				adapterOut.Dispose();
			}
		}
		catch
		{
		}
		finally
		{
			iDXGIFactory?.Dispose();
		}
		return list;
	}
}
