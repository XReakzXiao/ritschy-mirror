using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.DXGI;
using Vortice.Direct3D11;

namespace RitschyMirror;

internal sealed class PerformanceBoost : IDisposable
{
	private enum GpuSchedulingClass
	{
		Normal = 2,
		AboveNormal,
		High,
		Realtime
	}

	private struct PROCESS_POWER_THROTTLING_STATE
	{
		public uint Version;

		public uint ControlMask;

		public uint StateMask;
	}

	private ProcessPriorityClass _oldProcess = ProcessPriorityClass.Normal;

	private int _oldThreadPriority;

	private bool _threadChanged;

	private GpuSchedulingClass _targetGpuClass = GpuSchedulingClass.Normal;

	private int _oldGpuClass = 2;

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
		PerformanceBoost performanceBoost = new PerformanceBoost();
		int num = ((mode == "high") ? 2 : ((mode == "above_normal") ? 1 : 0));
		ProcessPriorityClass processPriorityClass = num switch
		{
			1 => ProcessPriorityClass.AboveNormal, 
			2 => ProcessPriorityClass.High, 
			_ => ProcessPriorityClass.Normal, 
		};
		int num2 = num switch
		{
			1 => 2, 
			2 => 15, 
			_ => 0, 
		};
		int num3 = num switch
		{
			1 => 4, 
			2 => 7, 
			_ => 0, 
		};
		performanceBoost._targetGpuClass = num switch
		{
			1 => GpuSchedulingClass.AboveNormal, 
			2 => GpuSchedulingClass.High, 
			_ => GpuSchedulingClass.Normal, 
		};
		bool flag = gpuRealtimeExperiment && num == 2;
		if (flag)
		{
			performanceBoost._targetGpuClass = GpuSchedulingClass.Realtime;
		}
		bool flag2 = true;
		bool flag3 = false;
		bool flag4 = false;
		try
		{
			Process currentProcess = Process.GetCurrentProcess();
			performanceBoost._oldProcess = currentProcess.PriorityClass;
			performanceBoost._oldThreadPriority = GetThreadPriority(GetCurrentThread());
			int oldThreadPriority = performanceBoost._oldThreadPriority;
			if ((oldThreadPriority > 15 || oldThreadPriority < -15) ? true : false)
			{
				performanceBoost._oldThreadPriority = 0;
			}
			if (num2 > performanceBoost._oldThreadPriority)
			{
				performanceBoost._threadChanged = SetThreadPriority(GetCurrentThread(), num2);
				if (!performanceBoost._threadChanged)
				{
					flag2 = false;
					log("性能：设置渲染线程优先级被拒绝（继续正常运行）。");
				}
			}
			num2 = (performanceBoost._threadChanged ? num2 : performanceBoost._oldThreadPriority);
			if (PriorityRank(processPriorityClass) > PriorityRank(performanceBoost._oldProcess))
			{
				currentProcess.PriorityClass = processPriorityClass;
			}
			processPriorityClass = currentProcess.PriorityClass;
		}
		catch (Exception ex)
		{
			flag2 = false;
			log("性能：调整 CPU 优先级失败（继续正常运行）：" + ex.Message);
		}
		if (num > 0)
		{
			try
			{
				nint currentProcess2 = GetCurrentProcess();
				uint size = (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>();
				if (GetProcessInformation(currentProcess2, 4, out var info, size))
				{
					performanceBoost._oldPowerState = info;
					info.Version = 1u;
					info.ControlMask |= 1u;
					info.StateMask &= 4294967294u;
					performanceBoost._powerStateChanged = SetProcessInformation(currentProcess2, 4, ref info, size);
				}
			}
			catch
			{
			}
		}
		try
		{
			performanceBoost._dxgiDevice = device.QueryInterface<IDXGIDevice>();
			if (performanceBoost._dxgiDevice.GetGPUThreadPriority(out performanceBoost._oldGpuThreadPriority).Success)
			{
				if (performanceBoost._dxgiDevice.SetGPUThreadPriority(num3).Success)
				{
					performanceBoost._gpuThreadChanged = true;
				}
				else
				{
					log("性能：GPU 线程优先级被驱动拒绝（继续正常运行）。");
				}
			}
			flag3 = performanceBoost._gpuThreadChanged;
		}
		catch (Exception ex2)
		{
			log("性能：GPU 线程优先级不可用（继续正常运行）：" + ex2.Message);
		}
		try
		{
			nint currentProcess3 = GetCurrentProcess();
			if (GetProcessGpuPriority(currentProcess3, out performanceBoost._oldGpuClass) == 0)
			{
				performanceBoost._oldGpuClassValid = true;
			}
			int num4 = SetProcessGpuPriority(currentProcess3, (int)performanceBoost._targetGpuClass);
			flag4 = (performanceBoost._gpuClassChanged = num4 == 0);
			if (!flag4)
			{
				log($"性能：GPU 调度优先级设置被系统拒绝（NTSTATUS 0x{num4:X8}，继续正常运行）。");
			}
		}
		catch (Exception ex3)
		{
			log("性能：GPU 调度优先级接口不可用（继续正常运行）：" + ex3.Message);
		}
		log($"性能设置已应用：CPU/进程 {Describe(processPriorityClass)}{(flag2 ? "" : "（失败）")}，渲染线程 {DescribeThread(num2)}，GPU 线程优先级 {num3}{(flag3 ? "" : "（未生效）")}，GPU 调度类 {performanceBoost._targetGpuClass}{(flag4 ? "" : "（未生效）")}{(performanceBoost._powerStateChanged ? "，EcoQoS 速度节流已关闭" : "")}。");
		if (flag && flag4)
		{
			performanceBoost._gpuRealtimeExperimentActive = true;
			try
			{
				performanceBoost._gpuRealtimeGuard = GpuRealtimeGuard.Start(3000, log);
				log($"GPU RealTime实验：已启用，仅GPU调度类=Realtime；CPU保持{Describe(processPriorityClass)}/渲染线程{DescribeThread(num2)}，未设为CPU Realtime。外部看门狗PID={performanceBoost._gpuRealtimeGuard.ChildPid}，心跳超时3000ms自动降回GPU High，再1500ms无心跳只结束镜像进程。本次镜像会话结束自动恢复。");
			}
			catch (Exception ex4)
			{
				performanceBoost.AbortGpuRealtime("外部看门狗启动失败：" + ex4.Message, log);
			}
		}
		else if (flag)
		{
			log("GPU RealTime实验：系统/驱动未接受Realtime类，保持实际GPU调度类并继续正常运行。");
		}
		else if (gpuRealtimeExperiment)
		{
			log("GPU RealTime实验：仅priority_mode=high时允许；当前模式未启用该实验。");
		}
		return performanceBoost;
	}

	public void PulseGpuRealtime(Action<string> log)
	{
		if (!_gpuRealtimeExperimentActive)
		{
			return;
		}
		GpuRealtimeGuard gpuRealtimeGuard = _gpuRealtimeGuard;
		if (gpuRealtimeGuard == null)
		{
			AbortGpuRealtime("看门狗不可用", log);
			return;
		}
		try
		{
			gpuRealtimeGuard.Pulse();
		}
		catch
		{
		}
		if (gpuRealtimeGuard.WasDowngraded)
		{
			AbortGpuRealtime("看门狗检测到心跳超时，已由外部降回GPU High", log);
		}
	}

	public void AbortGpuRealtime(string reason, Action<string> log)
	{
		if (_gpuRealtimeExperimentActive)
		{
			_gpuRealtimeExperimentActive = false;
			try
			{
				_gpuRealtimeGuard?.Dispose();
			}
			catch
			{
			}
			_gpuRealtimeGuard = null;
			int num = ((_oldGpuClassValid && _oldGpuClass >= 5) ? _oldGpuClass : 4);
			int value = -1;
			try
			{
				value = SetProcessGpuPriority(GetCurrentProcess(), num);
			}
			catch
			{
			}
			log($"GPU RealTime实验：已自动回退到GPU调度类{((num == 5) ? "Realtime(启动前原值)" : "High")}（NTSTATUS 0x{value:X8}）；原因：{reason}。镜像继续运行，本次会话不再重新启用RealTime。");
		}
	}

	private static string Describe(ProcessPriorityClass p)
	{
		return p switch
		{
			ProcessPriorityClass.High => "高", 
			ProcessPriorityClass.AboveNormal => "高于正常", 
			ProcessPriorityClass.BelowNormal => "低于正常", 
			ProcessPriorityClass.Idle => "空闲", 
			_ => "正常", 
		};
	}

	private static int PriorityRank(ProcessPriorityClass p)
	{
		return p switch
		{
			ProcessPriorityClass.Idle => 0, 
			ProcessPriorityClass.BelowNormal => 1, 
			ProcessPriorityClass.Normal => 2, 
			ProcessPriorityClass.AboveNormal => 3, 
			ProcessPriorityClass.High => 4, 
			ProcessPriorityClass.RealTime => 5, 
			_ => 2, 
		};
	}

	private static string DescribeThread(int p)
	{
		return p switch
		{
			15 => "时间关键(15)", 
			2 => "最高(2)", 
			1 => "高于正常(1)", 
			-1 => "低于正常(-1)", 
			-2 => "最低(-2)", 
			_ => "正常(0)", 
		};
	}

	public void Dispose()
	{
		try
		{
			_gpuRealtimeGuard?.Dispose();
		}
		catch
		{
		}
		_gpuRealtimeGuard = null;
		_gpuRealtimeExperimentActive = false;
		if (_powerStateChanged)
		{
			try
			{
				SetProcessInformation(GetCurrentProcess(), 4, ref _oldPowerState, (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
			}
			catch
			{
			}
		}
		_powerStateChanged = false;
		try
		{
			if (_gpuThreadChanged && _dxgiDevice != null)
			{
				_dxgiDevice.SetGPUThreadPriority(_oldGpuThreadPriority);
			}
		}
		catch
		{
		}
		try
		{
			_dxgiDevice?.Dispose();
		}
		catch
		{
		}
		_dxgiDevice = null;
		try
		{
			if (_gpuClassChanged)
			{
				SetProcessGpuPriority(GetCurrentProcess(), _oldGpuClassValid ? _oldGpuClass : 2);
			}
		}
		catch
		{
		}
		try
		{
			Process.GetCurrentProcess().PriorityClass = _oldProcess;
		}
		catch
		{
		}
		if (_threadChanged)
		{
			try
			{
				SetThreadPriority(GetCurrentThread(), _oldThreadPriority);
			}
			catch
			{
			}
		}
	}

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentProcess();

	[DllImport("kernel32.dll")]
	private static extern nint GetCurrentThread();

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetThreadPriority(nint hThread, int priority);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern int GetThreadPriority(nint hThread);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool GetProcessInformation(nint hProcess, int infoClass, out PROCESS_POWER_THROTTLING_STATE info, uint size);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool SetProcessInformation(nint hProcess, int infoClass, ref PROCESS_POWER_THROTTLING_STATE info, uint size);

	[DllImport("gdi32.dll")]
	private static extern int D3DKMTSetProcessSchedulingPriorityClass(nint hProcess, int priorityClass);

	[DllImport("gdi32.dll")]
	private static extern int D3DKMTGetProcessSchedulingPriorityClass(nint hProcess, out int priorityClass);

	private static int SetProcessGpuPriority(nint process, int priorityClass)
	{
		return D3DKMTSetProcessSchedulingPriorityClass(process, priorityClass);
	}

	private static int GetProcessGpuPriority(nint process, out int priorityClass)
	{
		return D3DKMTGetProcessSchedulingPriorityClass(process, out priorityClass);
	}
}
