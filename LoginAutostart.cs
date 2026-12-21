using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Xml.Linq;
using Microsoft.Win32;

namespace RitschyMirror;

/// <summary>
/// 登录自启动：使用 Windows 任务计划程序（InteractiveToken + HighestAvailable），
/// 在用户登录后的桌面会话中以管理员令牌静默启动，不再写入 Run 注册表。
/// 旧版 1.3.3 写入的 HKCU Run 值只在迁移/关闭时删除。
/// </summary>
internal static class LoginAutostart
{
	internal const string TaskName = "RitschyMirrorZHCN";

	internal const string AutostartArgument = "--autostart";

	private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";

	private const string LegacyRunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	private const string LegacyRunValue = "RitschyMirrorZHCN";

	// Older builds/manual installs used a second, argument-less logon task. At logon it
	// races the official task, appears as a second non-task instance and asks the first
	// instance to open Settings. It must not coexist with the --autostart task.
	private const string LegacyTaskName = "RitschyMirrorZHCN-AutoStart";

	public static bool IsEnabled()
	{
		try
		{
			if (!QueryTask(TaskName, out bool enabled))
			{
				return false;
			}
			return enabled;
		}
		catch
		{
			return false;
		}
	}

	/// <summary>创建或刷新最高权限的登录任务，成功后清理旧版注册表项。</summary>
	public static bool TryEnable(Action<string>? log)
	{
		try
		{
			string path = Environment.ProcessPath ?? Application.ExecutablePath;
			if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
			{
				log?.Invoke("登录自启动：找不到当前程序路径，无法注册任务计划。");
				return false;
			}
			string directory = Path.GetDirectoryName(path) ?? AppContext.BaseDirectory;
			string user = WindowsIdentity.GetCurrent().Name;
			string xml = BuildTaskXml(path, directory, user);
			// The elevated logon-task process may be denied writes to the user's Temp folder
			// (the same restriction handled around EnableVisualStyles). Its own program
			// folder is writable and is only used transiently for the task-definition XML.
			string temp = Path.Combine(directory, ".autostart-task-" + Guid.NewGuid().ToString("N") + ".xml");
			try
			{
				File.WriteAllText(temp, xml, Encoding.Unicode);
				var result = RunSchtasks("/Create", "/TN", TaskName, "/XML", temp, "/F");
				if (result.ExitCode != 0)
				{
					log?.Invoke("登录自启动：注册任务计划失败（退出码 " + result.ExitCode + "）：" + Shorten(result.Output + " " + result.Error));
					return false;
				}
			}
			finally
			{
				try
				{
					File.Delete(temp);
				}
				catch
				{
				}
			}
			if (!IsEnabled())
			{
				log?.Invoke("登录自启动：任务计划已提交，但查询不到已启用的 RitschyMirrorZHCN 任务。");
				return false;
			}
			DeleteLegacyRunValue();
			TryRemoveLegacyTask(log);
			log?.Invoke("登录自启动：已注册任务计划“" + TaskName + "”（当前用户登录时以最高权限运行，动作参数 " + AutostartArgument + "；未使用注册表 Run）。");
			return true;
		}
		catch (Exception ex)
		{
			log?.Invoke("登录自启动：注册任务计划异常：" + ex.Message);
			return false;
		}
	}

	/// <summary>删除登录任务（不存在也视为成功），并清理旧版注册表项。</summary>
	public static bool TryDisable(Action<string>? log)
	{
		try
		{
			var result = RunSchtasks("/Delete", "/TN", TaskName, "/F");
			if (IsEnabled())
			{
				log?.Invoke("登录自启动：删除任务计划失败（退出码 " + result.ExitCode + "）：" + Shorten(result.Output + " " + result.Error));
				return false;
			}
			DeleteLegacyRunValue();
			if (!TryRemoveLegacyTask(log))
			{
				return false;
			}
			log?.Invoke("登录自启动：任务计划“" + TaskName + "”已关闭或原本不存在；旧版注册表启动项已清理。");
			return true;
		}
		catch (Exception ex)
		{
			log?.Invoke("登录自启动：删除任务计划异常：" + ex.Message);
			return false;
		}
	}

	/// <summary>
	/// 兼容旧版本：清理旧 HKCU Run 值及无参数的重复登录任务 RitschyMirrorZHCN-AutoStart。
	/// 若官方任务尚未启用而旧入口存在，则先迁移到官方任务，注册成功后再清理旧入口。
	/// </summary>
	public static void MigrateLegacyIfNeeded(Action<string>? log)
	{
		bool hasLegacyRun = HasLegacyRunValue();
		bool hasLegacyTask = QueryTask(LegacyTaskName, out bool legacyTaskEnabled);
		if (!hasLegacyRun && !hasLegacyTask)
		{
			return;
		}
		if (IsEnabled())
		{
			DeleteLegacyRunValue();
			TryRemoveLegacyTask(log);
			if (hasLegacyRun)
			{
				log?.Invoke("登录自启动：检测到任务计划已启用，已清理旧版注册表启动项。");
			}
			return;
		}
		log?.Invoke("登录自启动：检测到旧版启动入口" + (hasLegacyTask ? "（任务计划 " + LegacyTaskName + (legacyTaskEnabled ? "" : "，已禁用") + "）" : "") + (hasLegacyRun ? "（注册表 Run）" : "") + "，正在迁移到官方任务计划程序…");
		if (TryEnable(log))
		{
			log?.Invoke("登录自启动：已迁移到官方任务计划，旧版入口已清理。");
		}
		else
		{
			log?.Invoke("登录自启动：迁移到任务计划失败，旧启动入口暂未删除。");
		}
	}

	internal static string BuildTaskXml(string executable, string workingDirectory, string userId)
	{
		XNamespace ns = TaskNamespace;
		XElement task = new XElement(ns + "Task", new XAttribute("version", "1.2"),
			new XElement(ns + "RegistrationInfo",
				new XElement(ns + "Author", "RitschyMirrorZHCN"),
				new XElement(ns + "Description", "RitschyMirrorZHCN 登录自启动：在用户桌面会话中以最高权限运行，等待任务栏和显示器就绪后启动镜像。")),
			new XElement(ns + "Triggers",
				new XElement(ns + "LogonTrigger",
					new XElement(ns + "Enabled", "true"),
					new XElement(ns + "UserId", userId))),
			new XElement(ns + "Principals",
				new XElement(ns + "Principal", new XAttribute("id", "Author"),
					new XElement(ns + "UserId", userId),
					new XElement(ns + "LogonType", "InteractiveToken"),
					new XElement(ns + "RunLevel", "HighestAvailable"))),
			new XElement(ns + "Settings",
				new XElement(ns + "MultipleInstancesPolicy", "IgnoreNew"),
				new XElement(ns + "DisallowStartIfOnBatteries", "false"),
				new XElement(ns + "StopIfGoingOnBatteries", "false"),
				new XElement(ns + "AllowHardTerminate", "true"),
				new XElement(ns + "StartWhenAvailable", "true"),
				new XElement(ns + "RunOnlyIfNetworkAvailable", "false"),
				new XElement(ns + "IdleSettings",
					new XElement(ns + "StopOnIdleEnd", "true"),
					new XElement(ns + "RestartOnIdle", "false")),
				new XElement(ns + "AllowStartOnDemand", "true"),
				new XElement(ns + "Enabled", "true"),
				new XElement(ns + "Hidden", "false"),
				new XElement(ns + "RunOnlyIfIdle", "false"),
				new XElement(ns + "WakeToRun", "false"),
				new XElement(ns + "ExecutionTimeLimit", "PT0S"),
				new XElement(ns + "Priority", "7")),
			new XElement(ns + "Actions", new XAttribute("Context", "Author"),
				new XElement(ns + "Exec",
					new XElement(ns + "Command", executable),
					new XElement(ns + "Arguments", AutostartArgument),
					new XElement(ns + "WorkingDirectory", workingDirectory))));
		XDocument document = new XDocument(new XDeclaration("1.0", "UTF-16", null), task);
		return document.Declaration?.ToString() + Environment.NewLine + document.Root?.ToString(SaveOptions.DisableFormatting);
	}

	internal static int RunInstallerCommand(bool enable)
	{
		Action<string> sink = AppendLog;
		bool ok = enable ? TryEnable(sink) : TryDisable(sink);
		return ok ? 0 : 5;
	}

	internal static int RunUninstallCommand()
	{
		return TryDisable(AppendLog) ? 0 : 5;
	}

	private static void AppendLog(string message)
	{
		try
		{
			File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "mirror.log"), "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message + Environment.NewLine);
		}
		catch
		{
		}
	}

	private static string Shorten(string? text)
	{
		string value = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
		return value.Length <= 400 ? value : value.Substring(0, 400);
	}

	private static bool QueryTask(string taskName, out bool enabled)
	{
		enabled = false;
		var result = RunSchtasks("/Query", "/TN", taskName, "/XML");
		if (result.ExitCode != 0)
		{
			return false;
		}
		try
		{
			XDocument document = XDocument.Parse(result.Output);
			XNamespace ns = document.Root?.Name.Namespace ?? XNamespace.None;
			string? value = document.Root?.Element(ns + "Settings")?.Element(ns + "Enabled")?.Value;
			enabled = value == null || string.Equals(value.Trim(), "true", StringComparison.OrdinalIgnoreCase);
			return true;
		}
		catch
		{
			// schtasks returned success, so the task exists even if its XML is unexpected.
			enabled = true;
			return true;
		}
	}

	private static bool TryRemoveLegacyTask(Action<string>? log)
	{
		try
		{
			if (!QueryTask(LegacyTaskName, out _))
			{
				return true;
			}
			var result = RunSchtasks("/Delete", "/TN", LegacyTaskName, "/F");
			if (QueryTask(LegacyTaskName, out _))
			{
				log?.Invoke("登录自启动：清理旧版重复任务计划“" + LegacyTaskName + "”失败（退出码 " + result.ExitCode + "）：" + Shorten(result.Output + " " + result.Error));
				return false;
			}
			log?.Invoke("登录自启动：已移除旧版重复任务计划“" + LegacyTaskName + "”，仅保留带 " + AutostartArgument + " 的任务“" + TaskName + "”。");
			return true;
		}
		catch (Exception ex)
		{
			log?.Invoke("登录自启动：清理旧版重复任务计划异常：" + ex.Message);
			return false;
		}
	}

	private static bool HasLegacyRunValue()
	{
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: false);
			return key?.GetValue(LegacyRunValue) != null;
		}
		catch
		{
			return false;
		}
	}

	private static void DeleteLegacyRunValue()
	{
		try
		{
			using RegistryKey? key = Registry.CurrentUser.OpenSubKey(LegacyRunKey, writable: true);
			key?.DeleteValue(LegacyRunValue, throwOnMissingValue: false);
		}
		catch
		{
		}
	}

	private static (int ExitCode, string Output, string Error) RunSchtasks(params string[] arguments)
	{
		string schtasks = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
		ProcessStartInfo startInfo = new ProcessStartInfo
		{
			FileName = schtasks,
			UseShellExecute = false,
			CreateNoWindow = true,
			WindowStyle = ProcessWindowStyle.Hidden,
			RedirectStandardOutput = true,
			RedirectStandardError = true
		};
		foreach (string argument in arguments)
		{
			startInfo.ArgumentList.Add(argument);
		}
		using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 schtasks.exe");
		using MemoryStream output = new MemoryStream();
		using MemoryStream error = new MemoryStream();
		Task outputTask = process.StandardOutput.BaseStream.CopyToAsync(output);
		Task errorTask = process.StandardError.BaseStream.CopyToAsync(error);
		if (!process.WaitForExit(20000))
		{
			try
			{
				process.Kill(entireProcessTree: true);
			}
			catch
			{
			}
			return (-1, "", "schtasks.exe 执行超时");
		}
		Task.WaitAll(outputTask, errorTask);
		return (process.ExitCode, Decode(output.ToArray()), Decode(error.ToArray()));
	}

	private static string Decode(byte[] bytes)
	{
		if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
		{
			return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).Trim('\0', '\uFEFF');
		}
		if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
		{
			return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2).Trim('\0', '\uFEFF');
		}
		if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
		{
			return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
		}
		try
		{
			// schtasks 的成功/XML 输出为 UTF-16LE（上面已处理）；部分系统上的错误文本是 OEM 代码页。
			return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true).GetString(bytes).Trim('\0');
		}
		catch (DecoderFallbackException)
		{
			try
			{
				Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
				return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage).GetString(bytes).Trim('\0');
			}
			catch
			{
				return Encoding.Latin1.GetString(bytes).Trim('\0');
			}
		}
	}
}
