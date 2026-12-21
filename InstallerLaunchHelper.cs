using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace RitschyMirror;

/// <summary>
/// 安装向导“安装结束后启动软件”的内部助手。
/// 以管理员令牌随安装包启动后不创建任何界面，只等待本次 Setup 进程完全退出，
/// 再由已提升的令牌启动主程序，避免在安装过程中弹出软件或继承受限令牌导致权限错误。
/// </summary>
internal static class InstallerLaunchHelper
{
	private const int MaxSetupWaitMs = 300000;

	public static int Run(string[] args)
	{
		if (args.Length < 2 || !int.TryParse(args[1], out int setupPid) || setupPid <= 0)
		{
			Log("忽略：安装后启动助手缺少有效的 Setup 进程号。");
			return 2;
		}
		try
		{
			bool exited = true;
			try
			{
				using Process setup = Process.GetProcessById(setupPid);
				// PID 由本次安装包（[Run] 的 GetSetupPid）直接传入。不依赖安装包文件名，
				// 即使用户重命名了 Setup EXE，也仍然等待真正的安装进程退出。
				Log("已接管安装后启动：等待安装包进程 " + setupPid + "（" + setup.ProcessName + "）完全退出…");
				exited = setup.WaitForExit(MaxSetupWaitMs);
			}
			catch (ArgumentException)
			{
				// 进程已经不存在：说明安装包在助手检查前已彻底关闭。
			}
			catch (InvalidOperationException)
			{
				// 同上，进程对象已失去关联。
			}
			if (!exited)
			{
				Log("不启动：安装包在 " + (MaxSetupWaitMs / 1000) + " 秒内仍未关闭，软件未在安装过程中启动。");
				return 4;
			}

			// 进程退出后留出短暂收尾时间，确保不会与正在退出的安装向导重叠。
			Thread.Sleep(600);
			string? executable = Environment.ProcessPath;
			if (string.IsNullOrWhiteSpace(executable) || !File.Exists(executable))
			{
				Log("启动失败：找不到当前安装后的主程序路径。");
				return 5;
			}
			string directory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory;
			Process.Start(new ProcessStartInfo
			{
				FileName = executable,
				WorkingDirectory = directory,
				UseShellExecute = false
			});
			Log("安装包已彻底退出；已以当前管理员令牌启动主程序 " + executable + "。");
			return 0;
		}
		catch (Exception ex)
		{
			Log("启动失败：" + ex.GetType().Name + ": " + ex.Message);
			return 6;
		}
	}

	private static void Log(string message)
	{
		try
		{
			File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "installer_launch.log"), "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "] " + message + Environment.NewLine);
		}
		catch
		{
		}
	}
}
