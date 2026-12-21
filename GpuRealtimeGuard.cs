using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace RitschyMirror;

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
		_heartbeat = heartbeat;
		_downgraded = downgraded;
		_stop = stop;
		_child = child;
		ChildPid = child.Id;
	}

	public static GpuRealtimeGuard Start(int timeoutMs, Action<string> log)
	{
		string text = Environment.ProcessPath ?? throw new InvalidOperationException("无法解析当前exe路径");
		string text2 = Environment.ProcessId + "." + Guid.NewGuid().ToString("N");
		string text3 = "RitschyMirrorZHCN.GpuRT." + text2 + ".Heartbeat";
		string text4 = "RitschyMirrorZHCN.GpuRT." + text2 + ".Downgraded";
		string text5 = "RitschyMirrorZHCN.GpuRT." + text2 + ".Stop";
		EventWaitHandle eventWaitHandle = null;
		EventWaitHandle eventWaitHandle2 = null;
		EventWaitHandle eventWaitHandle3 = null;
		Process process = null;
		try
		{
			eventWaitHandle = new EventWaitHandle(initialState: false, EventResetMode.AutoReset, text3);
			eventWaitHandle2 = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, text4);
			eventWaitHandle3 = new EventWaitHandle(initialState: false, EventResetMode.ManualReset, text5);
			string item = Path.Combine(Path.GetDirectoryName(text) ?? AppContext.BaseDirectory, "gpu_realtime_watchdog.log");
			process = Process.Start(new ProcessStartInfo
			{
				FileName = text,
				UseShellExecute = false,
				CreateNoWindow = true,
				WorkingDirectory = (Path.GetDirectoryName(text) ?? AppContext.BaseDirectory),
				ArgumentList = 
				{
					"--gpu-realtime-watchdog",
					Environment.ProcessId.ToString(),
					timeoutMs.ToString(),
					text3,
					text4,
					text5,
					item
				}
			}) ?? throw new InvalidOperationException("无法启动看门狗进程");
			try
			{
				process.PriorityClass = ProcessPriorityClass.BelowNormal;
			}
			catch
			{
			}
			return new GpuRealtimeGuard(eventWaitHandle, eventWaitHandle2, eventWaitHandle3, process);
		}
		catch
		{
			try
			{
				process?.Kill();
			}
			catch
			{
			}
			try
			{
				process?.Dispose();
			}
			catch
			{
			}
			try
			{
				eventWaitHandle?.Dispose();
			}
			catch
			{
			}
			try
			{
				eventWaitHandle2?.Dispose();
			}
			catch
			{
			}
			try
			{
				eventWaitHandle3?.Dispose();
			}
			catch
			{
			}
			throw;
		}
	}

	public void Pulse()
	{
		if (_disposed)
		{
			return;
		}
		try
		{
			_heartbeat.Set();
		}
		catch
		{
		}
		try
		{
			if (_downgraded.WaitOne(0))
			{
				_seenDowngraded = true;
			}
		}
		catch
		{
		}
	}

	public void Dispose()
	{
		if (_disposed)
		{
			return;
		}
		_disposed = true;
		try
		{
			_stop.Set();
		}
		catch
		{
		}
		try
		{
			if (!_child.WaitForExit(600))
			{
				_child.Kill();
			}
		}
		catch
		{
		}
		try
		{
			_child.Dispose();
		}
		catch
		{
		}
		try
		{
			_heartbeat.Dispose();
		}
		catch
		{
		}
		try
		{
			_downgraded.Dispose();
		}
		catch
		{
		}
		try
		{
			_stop.Dispose();
		}
		catch
		{
		}
	}
}
