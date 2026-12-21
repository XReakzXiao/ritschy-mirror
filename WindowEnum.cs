using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace RitschyMirror;

public static class WindowEnum
{
	private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

	private const uint GA_ROOT = 2u;

	private const int GWL_EXSTYLE = -20;

	private const long WS_EX_TOOLWINDOW = 128L;

	private const int DWMWA_CLOAKED = 14;

	private const uint PROCESS_QUERY_LIMITED_INFORMATION = 4096u;

	public static List<WindowInfo> List()
	{
		List<WindowInfo> result = new List<WindowInfo>();
		uint ownPid = (uint)Environment.ProcessId;
		EnumWindows(delegate(nint hWnd, nint _)
		{
			if (!IsCapturable(hWnd, ownPid, out string title, out int pid, out string exe))
			{
				return true;
			}
			result.Add(new WindowInfo
			{
				Hwnd = hWnd,
				Title = title,
				Pid = pid,
				Exe = exe
			});
			return true;
		}, IntPtr.Zero);
		result.Sort((WindowInfo a, WindowInfo b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
		return result;
	}

	public static (nint hwnd, string error) Resolve(string exe, string title)
	{
		List<WindowInfo> list = List();
		if (list.Count == 0)
		{
			return (hwnd: IntPtr.Zero, error: "未找到可采集的窗口");
		}
		bool flag = !string.IsNullOrWhiteSpace(exe);
		bool hasTitle = !string.IsNullOrWhiteSpace(title);
		if (!flag && !hasTitle)
		{
			return (hwnd: IntPtr.Zero, error: "未选择窗口");
		}
		if (flag)
		{
			List<WindowInfo> list2 = list.Where((WindowInfo w) => string.Equals(w.Exe, exe, StringComparison.OrdinalIgnoreCase)).ToList();
			if (list2.Count == 1)
			{
				return (hwnd: list2[0].Hwnd, error: "");
			}
			if (list2.Count > 1)
			{
				WindowInfo windowInfo = list2.FirstOrDefault((WindowInfo w) => string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase));
				if (windowInfo != null)
				{
					return (hwnd: windowInfo.Hwnd, error: "");
				}
				WindowInfo windowInfo2 = list2.FirstOrDefault((WindowInfo w) => hasTitle && w.Title.StartsWith(title, StringComparison.OrdinalIgnoreCase));
				if (windowInfo2 != null)
				{
					return (hwnd: windowInfo2.Hwnd, error: "");
				}
				return (hwnd: list2[0].Hwnd, error: "");
			}
		}
		if (hasTitle)
		{
			WindowInfo windowInfo3 = list.FirstOrDefault((WindowInfo w) => string.Equals(w.Title, title, StringComparison.OrdinalIgnoreCase));
			if (windowInfo3 != null)
			{
				return (hwnd: windowInfo3.Hwnd, error: "");
			}
		}
		string text = (hasTitle ? title : exe);
		return (hwnd: IntPtr.Zero, error: "未找到窗口“" + text + "”（应用是否正在运行？）");
	}

	private static bool IsCapturable(nint hWnd, uint ownPid, out string title, out int pid, out string exe)
	{
		title = "";
		pid = 0;
		exe = "";
		if (!IsWindowVisible(hWnd))
		{
			return false;
		}
		if (GetAncestor(hWnd, 2u) != hWnd)
		{
			return false;
		}
		if (((ulong)GetWindowLongPtr(hWnd, -20) & 0x80uL) != 0L)
		{
			return false;
		}
		if (IsCloaked(hWnd))
		{
			return false;
		}
		int windowTextLength = GetWindowTextLength(hWnd);
		if (windowTextLength <= 0)
		{
			return false;
		}
		StringBuilder stringBuilder = new StringBuilder(windowTextLength + 1);
		GetWindowText(hWnd, stringBuilder, stringBuilder.Capacity);
		title = stringBuilder.ToString().Trim();
		if (title.Length == 0)
		{
			return false;
		}
		GetWindowThreadProcessId(hWnd, out var lpdwProcessId);
		if (lpdwProcessId == 0 || lpdwProcessId == ownPid)
		{
			return false;
		}
		pid = (int)lpdwProcessId;
		exe = ProcessExeName(lpdwProcessId);
		return true;
	}

	private static bool IsCloaked(nint hWnd)
	{
		try
		{
			if (DwmGetWindowAttribute(hWnd, 14, out var pvAttribute, 4) == 0)
			{
				return pvAttribute != 0;
			}
		}
		catch
		{
		}
		return false;
	}

	private static string ProcessExeName(uint pid)
	{
		nint num = OpenProcess(4096u, bInheritHandle: false, pid);
		if (num == IntPtr.Zero)
		{
			return "";
		}
		try
		{
			StringBuilder stringBuilder = new StringBuilder(1024);
			int lpdwSize = stringBuilder.Capacity;
			if (QueryFullProcessImageName(num, 0, stringBuilder, ref lpdwSize) && lpdwSize > 0)
			{
				string text = stringBuilder.ToString(0, lpdwSize);
				int num2 = text.LastIndexOfAny(new char[2] { '\\', '/' });
				string result;
				if (num2 < 0)
				{
					result = text;
				}
				else
				{
					string text2 = text;
					int num3 = num2 + 1;
					result = text2.Substring(num3, text2.Length - num3);
				}
				return result;
			}
		}
		catch
		{
		}
		finally
		{
			CloseHandle(num);
		}
		return "";
	}

	[DllImport("user32.dll")]
	private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool IsWindowVisible(nint hWnd);

	[DllImport("user32.dll")]
	private static extern nint GetAncestor(nint hWnd, uint gaFlags);

	[DllImport("user32.dll")]
	private static extern int GetWindowTextLength(nint hWnd);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetWindowText(nint hWnd, StringBuilder lpString, int nMaxCount);

	[DllImport("user32.dll")]
	private static extern uint GetWindowThreadProcessId(nint hWnd, out uint lpdwProcessId);

	[DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
	private static extern nint GetWindowLongPtr(nint hWnd, int nIndex);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetWindowAttribute(nint hWnd, int dwAttribute, out int pvAttribute, int cbAttribute);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern nint OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

	[DllImport("kernel32.dll", SetLastError = true)]
	private static extern bool CloseHandle(nint hObject);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern bool QueryFullProcessImageName(nint hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);
}
