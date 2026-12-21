using System;
using System.Diagnostics;
using System.IO;

namespace RitschyMirror;

internal static class AppRestartHelper
{
	public static int Run(string[] args)
	{
		if (args.Length < 3 || !int.TryParse(args[1], out var result))
		{
			return 2;
		}
		string text = args[2];
		try
		{
			using Process process = Process.GetProcessById(result);
			process.WaitForExit(15000);
		}
		catch
		{
		}
		try
		{
			try
			{
				Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.Normal;
			}
			catch
			{
			}
			ProcessStartInfo startInfo = new ProcessStartInfo
			{
				FileName = text,
				WorkingDirectory = (Path.GetDirectoryName(text) ?? AppContext.BaseDirectory),
				UseShellExecute = false
			};
			// Optional arguments after the executable are used only by internal restart
			// flows (the login autostart restart-once marker); normal Settings restarts
			// pass none and keep their original no-argument launch.
			for (int i = 3; i < args.Length; i++)
			{
				startInfo.ArgumentList.Add(args[i]);
			}
			Process.Start(startInfo);
			return 0;
		}
		catch (Exception ex)
		{
			try
			{
				File.AppendAllText(Path.Combine(Path.GetDirectoryName(text) ?? AppContext.BaseDirectory, "app_restart_error.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 重启新进程失败：{ex.Message}{Environment.NewLine}");
			}
			catch
			{
			}
			return 3;
		}
	}
}
