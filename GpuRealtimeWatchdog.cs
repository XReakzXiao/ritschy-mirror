using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace RitschyMirror;

internal static class GpuRealtimeWatchdog
{
	private const int ProcessSetInformation = 512;

	private const int ProcessTerminate = 1;

	private const int ProcessSynchronize = 1048576;

	private const int GpuHigh = 4;

	private const int GpuRealtime = 5;

	public static int Run(string[] args)
	{
		if (args.Length < 7 || !int.TryParse(args[1], out var result) || !int.TryParse(args[2], out var result2))
		{
			return 2;
		}
		result2 = Math.Clamp(result2, 1000, 10000);
		string name = args[3];
		string name2 = args[4];
		string name3 = args[5];
		string path = args[6];
		Process process = null;
		try
		{
			process = Process.GetProcessById(result);
		}
		catch
		{
			return 0;
		}
		try
		{
			using (process)
			{
				using EventWaitHandle eventWaitHandle = EventWaitHandle.OpenExisting(name);
				using EventWaitHandle eventWaitHandle2 = EventWaitHandle.OpenExisting(name2);
				using EventWaitHandle eventWaitHandle3 = EventWaitHandle.OpenExisting(name3);
				Write(path, $"watchdog started pid={Environment.ProcessId} parent={result} timeout={result2}ms");
				while (!process.HasExited)
				{
					int num = WaitHandle.WaitAny(new WaitHandle[2] { eventWaitHandle3, eventWaitHandle }, result2);
					if (num == 0)
					{
						Write(path, "normal stop");
						return 0;
					}
					if (process.HasExited)
					{
						return 0;
					}
					if (num == 258)
					{
						break;
					}
				}
				if (process.HasExited)
				{
					return 0;
				}
				int value = -1;
				nint num2 = OpenProcess(1049089, inherit: false, result);
				if (num2 != IntPtr.Zero)
				{
					try
					{
						value = D3DKMTSetProcessSchedulingPriorityClass(num2, 4);
					}
					finally
					{
						CloseHandle(num2);
					}
				}
				try
				{
					eventWaitHandle2.Set();
				}
				catch
				{
				}
				Write(path, $"heartbeat timeout {result2}ms: downgraded parent GPU scheduler to High, NTSTATUS=0x{value:X8}");
				int num3 = WaitHandle.WaitAny(new WaitHandle[2] { eventWaitHandle3, eventWaitHandle }, 1500);
				if (num3 == 258 && !process.HasExited)
				{
					try
					{
						process.Kill();
						Write(path, "no heartbeat after downgrade: terminated hung mirror process only");
					}
					catch (Exception ex)
					{
						Write(path, "terminate failed: " + ex.GetType().Name);
					}
				}
				else if (num3 == 1)
				{
					Write(path, "heartbeat recovered after downgrade; parent will keep experiment off");
				}
				return 0;
			}
		}
		catch (Exception ex2)
		{
			Write(path, "watchdog error " + ex2.GetType().Name + ": " + ex2.Message);
			return 3;
		}
	}

	private static void Write(string path, string line)
	{
		try
		{
			File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {line}{Environment.NewLine}");
		}
		catch
		{
		}
	}

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(int access, bool inherit, int pid);

	[DllImport("kernel32.dll")]
	private static extern bool CloseHandle(nint h);

	[DllImport("gdi32.dll")]
	private static extern int D3DKMTSetProcessSchedulingPriorityClass(nint hProcess, int priorityClass);
}
