using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace RitschyMirror;

internal static class Program
{
	internal const string ShowSettingsEvent = "RitschyMirrorZHCN.Offline.ShowSettings.Event";

	private const string MutexName = "RitschyMirrorZHCN.Offline.SingleInstance.Mutex";

	[DllImport("user32.dll")]
	private static extern bool SetProcessDpiAwarenessContext(nint value);

	private static bool HasArgument(string[] args, string value)
	{
		return Array.Exists(args, (string a) => string.Equals(a, value, StringComparison.OrdinalIgnoreCase));
	}

	[STAThread]
	private static int Main(string[] args)
	{
		// Internal helpers never create a window and run before the single-instance mutex.
		if (args.Length >= 2 && args[0] == "--gpu-realtime-watchdog")
		{
			return GpuRealtimeWatchdog.Run(args);
		}
		if (args.Length >= 3 && args[0] == "--restart-after-exit")
		{
			return AppRestartHelper.Run(args);
		}
		if (args.Length >= 2 && args[0] == "--launch-after-install")
		{
			return InstallerLaunchHelper.Run(args);
		}
		if (args.Length >= 2 && args[0] == "--update-login-autostart")
		{
			return LoginAutostart.RunInstallerCommand(args[1] == "1");
		}
		if (args.Length >= 1 && args[0] == "--unregister-login-autostart")
		{
			return LoginAutostart.RunUninstallCommand();
		}

		bool launchedByLogonTask = HasArgument(args, LoginAutostart.AutostartArgument);
		using Mutex mutex = new Mutex(initiallyOwned: false, MutexName, out _);
		bool ownsMutex = false;
		try
		{
			ownsMutex = mutex.WaitOne(0);
		}
		catch (AbandonedMutexException)
		{
			ownsMutex = true;
		}
		if (!ownsMutex)
		{
			// A manual second launch asks the running instance to show Settings.
			// The logon task must stay silent if the user already opened the app.
			if (!launchedByLogonTask)
			{
				try
				{
					EventWaitHandle.OpenExisting(ShowSettingsEvent).Set();
				}
				catch
				{
				}
			}
			return 0;
		}
		try
		{
			SetProcessDpiAwarenessContext(new IntPtr(-4));
		}
		catch
		{
		}
		// Visual styles are optional. On a logon Task Scheduler launch the elevated
		// process can be denied write access to the user's Temp folder while Windows
		// Forms creates its activation-context manifest. Do not let that optional
		// styling step abort the login autostart with an unhandled exception.
		try
		{
			Application.EnableVisualStyles();
		}
		catch (Exception)
		{
		}
		Application.SetCompatibleTextRenderingDefault(defaultValue: false);
		try
		{
			Application.Run(new TrayContext(Environment.GetCommandLineArgs()));
		}
		finally
		{
			try
			{
				mutex.ReleaseMutex();
			}
			catch
			{
			}
		}
		return 0;
	}
}
