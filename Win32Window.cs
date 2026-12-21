using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace RitschyMirror;

public sealed class Win32Window
{
	private delegate nint WndProcDelegate(nint hWnd, uint msg, nint wParam, nint lParam);

	private delegate nint LowLevelMouseProc(int nCode, nint wParam, nint lParam);

	private struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	private struct MSLLHOOKSTRUCT
	{
		public int pt_x;

		public int pt_y;

		public uint mouseData;

		public uint flags;

		public uint time;

		public nint dwExtraInfo;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct WNDCLASSEX
	{
		public int cbSize;

		public uint style;

		public nint lpfnWndProc;

		public int cbClsExtra;

		public int cbWndExtra;

		public nint hInstance;

		public nint hIcon;

		public nint hCursor;

		public nint hbrBackground;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? lpszMenuName;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string lpszClassName;

		public nint hIconSm;
	}

	private struct MSG
	{
		public nint hwnd;

		public uint message;

		public nint wParam;

		public nint lParam;

		public uint time;

		public int pt_x;

		public int pt_y;
	}

	private static readonly WndProcDelegate s_wndProc = StaticWndProc;

	private static readonly object s_lock = new object();

	private static readonly Dictionary<nint, Win32Window> s_windows = new Dictionary<nint, Win32Window>();

	private static bool s_classRegistered;

	private const string ClassName = "RitschyMirrorZHCNWindowClass";

	private const uint WS_EX_TOOLWINDOW = 128u;

	private const uint WS_POPUP = 2147483648u;

	private nint _ownerHwnd = IntPtr.Zero;

	private LowLevelMouseProc? _mouseProc;

	private nint _mouseHook = IntPtr.Zero;

	private RECT _blockRect;

	private bool _inReposition;

	private Thread? _hookThread;

	private volatile uint _hookThreadId;

	public nint Hwnd { get; private set; }

	public bool Running { get; private set; } = true;

	public Win32Window(string title, int x, int y, int width, int height, bool borderless, bool hideFromTaskbar = true)
	{
		lock (s_lock)
		{
			if (!s_classRegistered)
			{
				WNDCLASSEX lpwcx = new WNDCLASSEX
				{
					cbSize = Marshal.SizeOf<WNDCLASSEX>(),
					style = 3u,
					lpfnWndProc = Marshal.GetFunctionPointerForDelegate(s_wndProc),
					hInstance = GetModuleHandle(null),
					hCursor = LoadCursor(IntPtr.Zero, 32512),
					hbrBackground = IntPtr.Zero,
					lpszClassName = "RitschyMirrorZHCNWindowClass"
				};
				RegisterClassEx(ref lpwcx);
				s_classRegistered = true;
			}
		}
		uint dwStyle = (borderless ? 2147483648u : 13565952u);
		uint num = (borderless ? 8u : 0u);
		if (hideFromTaskbar)
		{
			num |= 0x80;
			_ownerHwnd = CreateWindowEx(128u, "RitschyMirrorZHCNWindowClass", "", 2147483648u, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
		}
		Hwnd = CreateWindowEx(num, "RitschyMirrorZHCNWindowClass", title, dwStyle, x, y, width, height, _ownerHwnd, IntPtr.Zero, GetModuleHandle(null), IntPtr.Zero);
		if (Hwnd != IntPtr.Zero)
		{
			lock (s_lock)
			{
				s_windows[Hwnd] = this;
			}
		}
		ShowWindow(Hwnd, 5);
		UpdateWindow(Hwnd);
	}

	public void PumpMessages()
	{
		MSG lpMsg;
		while (PeekMessage(out lpMsg, IntPtr.Zero, 0u, 0u, 1u))
		{
			if (lpMsg.message == 18)
			{
				Running = false;
				break;
			}
			TranslateMessage(ref lpMsg);
			DispatchMessage(ref lpMsg);
		}
	}

	public void Destroy()
	{
		DisableCursorBlock();
		nint hwnd = Hwnd;
		nint ownerHwnd = _ownerHwnd;
		Hwnd = IntPtr.Zero;
		_ownerHwnd = IntPtr.Zero;
		if (hwnd != IntPtr.Zero)
		{
			lock (s_lock)
			{
				s_windows.Remove(hwnd);
			}
			DestroyWindow(hwnd);
		}
		if (ownerHwnd != IntPtr.Zero)
		{
			DestroyWindow(ownerHwnd);
		}
		MSG lpMsg;
		while (PeekMessage(out lpMsg, IntPtr.Zero, 0u, 0u, 1u))
		{
		}
		Running = false;
	}

	public void EnableCursorBlock(int l, int t, int r, int b)
	{
		_blockRect = new RECT
		{
			Left = l,
			Top = t,
			Right = r,
			Bottom = b
		};
		if (_hookThread != null)
		{
			return;
		}
		_mouseProc = MouseHookProc;
		ManualResetEventSlim ready = new ManualResetEventSlim(initialState: false);
		try
		{
			_hookThread = new Thread((ThreadStart)delegate
			{
				_hookThreadId = GetCurrentThreadId();
				_mouseHook = SetWindowsHookEx(14, _mouseProc, GetModuleHandle(null), 0u);
				ready.Set();
				MSG lpMsg;
				while (GetMessage(out lpMsg, IntPtr.Zero, 0u, 0u) > 0)
				{
					TranslateMessage(ref lpMsg);
					DispatchMessage(ref lpMsg);
				}
				if (_mouseHook != IntPtr.Zero)
				{
					UnhookWindowsHookEx(_mouseHook);
					_mouseHook = IntPtr.Zero;
				}
			})
			{
				IsBackground = true,
				Name = "MirrorMouseHook"
			};
			_hookThread.Start();
			ready.Wait(2000);
		}
		finally
		{
			if (ready != null)
			{
				((IDisposable)ready).Dispose();
			}
		}
	}

	public void DisableCursorBlock()
	{
		Thread hookThread = _hookThread;
		if (hookThread != null)
		{
			if (_hookThreadId != 0)
			{
				PostThreadMessage(_hookThreadId, 18u, IntPtr.Zero, IntPtr.Zero);
			}
			if (Thread.CurrentThread != hookThread)
			{
				hookThread.Join(2000);
			}
			_hookThread = null;
			_hookThreadId = 0u;
		}
		_mouseProc = null;
	}

	private nint MouseHookProc(int nCode, nint wParam, nint lParam)
	{
		if (nCode >= 0 && !_inReposition && ((IntPtr)wParam).ToInt32() == 512)
		{
			MSLLHOOKSTRUCT mSLLHOOKSTRUCT = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
			int pt_x = mSLLHOOKSTRUCT.pt_x;
			int pt_y = mSLLHOOKSTRUCT.pt_y;
			if (pt_x >= _blockRect.Left && pt_x < _blockRect.Right && pt_y >= _blockRect.Top && pt_y < _blockRect.Bottom)
			{
				int num = pt_x - _blockRect.Left;
				int num2 = _blockRect.Right - pt_x;
				int num3 = pt_y - _blockRect.Top;
				int val = _blockRect.Bottom - pt_y;
				int num4 = Math.Min(Math.Min(num, num2), Math.Min(num3, val));
				int x = pt_x;
				int y = pt_y;
				if (num4 == num)
				{
					x = _blockRect.Left - 1;
				}
				else if (num4 != num2)
				{
					y = ((num4 != num3) ? _blockRect.Bottom : (_blockRect.Top - 1));
				}
				else
				{
					x = _blockRect.Right;
				}
				_inReposition = true;
				SetCursorPos(x, y);
				_inReposition = false;
				return new IntPtr(1);
			}
		}
		return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
	}

	private static nint StaticWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
	{
		Win32Window value;
		lock (s_lock)
		{
			s_windows.TryGetValue(hWnd, out value);
		}
		return value?.InstanceWndProc(hWnd, msg, wParam, lParam) ?? DefWindowProc(hWnd, msg, wParam, lParam);
	}

	private nint InstanceWndProc(nint hWnd, uint msg, nint wParam, nint lParam)
	{
		switch (msg)
		{
		case 16u:
			Running = false;
			DestroyWindow(hWnd);
			return IntPtr.Zero;
		case 2u:
			Running = false;
			lock (s_lock)
			{
				s_windows.Remove(hWnd);
			}
			DisableCursorBlock();
			PostQuitMessage(0);
			return IntPtr.Zero;
		case 256u:
			if (((IntPtr)wParam).ToInt32() == 27)
			{
				Running = false;
				DestroyWindow(hWnd);
			}
			return IntPtr.Zero;
		default:
			return DefWindowProc(hWnd, msg, wParam, lParam);
		}
	}

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, nint hMod, uint dwThreadId);

	[DllImport("user32.dll")]
	private static extern bool UnhookWindowsHookEx(nint hhk);

	[DllImport("user32.dll")]
	private static extern nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

	[DllImport("user32.dll")]
	private static extern bool SetCursorPos(int X, int Y);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint CreateWindowEx(uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle, int X, int Y, int nWidth, int nHeight, nint hWndParent, nint hMenu, nint hInstance, nint lpParam);

	[DllImport("user32.dll")]
	private static extern bool ShowWindow(nint hWnd, int nCmdShow);

	[DllImport("user32.dll")]
	private static extern bool UpdateWindow(nint hWnd);

	[DllImport("user32.dll")]
	private static extern bool DestroyWindow(nint hWnd);

	[DllImport("user32.dll")]
	private static extern void PostQuitMessage(int nExitCode);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint DefWindowProc(nint hWnd, uint msg, nint wParam, nint lParam);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern bool PeekMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax, uint wRemoveMsg);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern int GetMessage(out MSG lpMsg, nint hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

	[DllImport("user32.dll")]
	private static extern bool PostThreadMessage(uint idThread, uint Msg, nint wParam, nint lParam);

	[DllImport("kernel32.dll")]
	private static extern uint GetCurrentThreadId();

	[DllImport("user32.dll")]
	private static extern bool TranslateMessage(ref MSG lpMsg);

	[DllImport("user32.dll", CharSet = CharSet.Unicode)]
	private static extern nint DispatchMessage(ref MSG lpMsg);

	[DllImport("user32.dll")]
	private static extern nint LoadCursor(nint hInstance, int lpCursorName);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
	private static extern nint GetModuleHandle(string? lpModuleName);
}
