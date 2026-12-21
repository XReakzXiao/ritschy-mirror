using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RitschyMirror;

internal static class MonitorNames
{
	private struct LUID
	{
		public uint LowPart;

		public int HighPart;
	}

	private struct DISPLAYCONFIG_RATIONAL
	{
		public uint Numerator;

		public uint Denominator;
	}

	private struct DISPLAYCONFIG_PATH_SOURCE_INFO
	{
		public LUID adapterId;

		public uint id;

		public uint modeInfoIdx;

		public uint statusFlags;
	}

	private struct DISPLAYCONFIG_PATH_TARGET_INFO
	{
		public LUID adapterId;

		public uint id;

		public uint modeInfoIdx;

		public uint outputTechnology;

		public uint rotation;

		public uint scaling;

		public DISPLAYCONFIG_RATIONAL refreshRate;

		public uint scanLineOrdering;

		public int targetAvailable;

		public uint statusFlags;
	}

	private struct DISPLAYCONFIG_PATH_INFO
	{
		public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;

		public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;

		public uint flags;
	}

	[StructLayout(LayoutKind.Sequential, Size = 64)]
	private struct DISPLAYCONFIG_MODE_INFO
	{
		public uint infoType;

		public uint id;

		public LUID adapterId;
	}

	private struct DISPLAYCONFIG_DEVICE_INFO_HEADER
	{
		public uint type;

		public uint size;

		public LUID adapterId;

		public uint id;
	}

	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct DISPLAYCONFIG_SOURCE_DEVICE_NAME
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
		public string viewGdiDeviceName;
	}

	private struct DISPLAYCONFIG_TARGET_DEVICE_NAME
	{
		public DISPLAYCONFIG_DEVICE_INFO_HEADER header;

		public uint flags;

		public uint outputTechnology;

		public ushort edidManufactureId;

		public ushort edidProductCodeId;

		public uint connectorInstance;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 64)]
		public ushort[] monitorFriendlyDeviceName;

		[MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
		public ushort[] monitorDevicePath;
	}

	private const uint QDC_ONLY_ACTIVE_PATHS = 2u;

	private const uint GET_SOURCE_NAME = 1u;

	private const uint GET_TARGET_NAME = 2u;

	public static Dictionary<string, string> GetFriendlyNames()
	{
		Dictionary<string, string> dictionary = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, MonitorMeta> monitorMetum in GetMonitorMeta())
		{
			if (!string.IsNullOrWhiteSpace(monitorMetum.Value.Friendly))
			{
				dictionary[monitorMetum.Key] = monitorMetum.Value.Friendly;
			}
		}
		return dictionary;
	}

	public static Dictionary<string, MonitorMeta> GetMonitorMeta()
	{
		Dictionary<string, MonitorMeta> dictionary = new Dictionary<string, MonitorMeta>(StringComparer.OrdinalIgnoreCase);
		try
		{
			if (GetDisplayConfigBufferSizes(2u, out var numPathArrayElements, out var numModeInfoArrayElements) != 0)
			{
				return dictionary;
			}
			DISPLAYCONFIG_PATH_INFO[] array = new DISPLAYCONFIG_PATH_INFO[numPathArrayElements];
			DISPLAYCONFIG_MODE_INFO[] modeInfoArray = new DISPLAYCONFIG_MODE_INFO[numModeInfoArrayElements];
			if (QueryDisplayConfig(2u, ref numPathArrayElements, array, ref numModeInfoArrayElements, modeInfoArray, IntPtr.Zero) != 0)
			{
				return dictionary;
			}
			for (int i = 0; i < numPathArrayElements; i++)
			{
				DISPLAYCONFIG_SOURCE_DEVICE_NAME deviceName = new DISPLAYCONFIG_SOURCE_DEVICE_NAME
				{
					header = 
					{
						type = 1u,
						size = (uint)Marshal.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
						adapterId = array[i].sourceInfo.adapterId,
						id = array[i].sourceInfo.id
					}
				};
				if (DisplayConfigGetDeviceInfo(ref deviceName) != 0)
				{
					continue;
				}
				string viewGdiDeviceName = deviceName.viewGdiDeviceName;
				if (!string.IsNullOrEmpty(viewGdiDeviceName))
				{
					DISPLAYCONFIG_TARGET_DEVICE_NAME deviceName2 = new DISPLAYCONFIG_TARGET_DEVICE_NAME
					{
						header = 
						{
							type = 2u,
							size = (uint)Marshal.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
							adapterId = array[i].targetInfo.adapterId,
							id = array[i].targetInfo.id
						}
					};
					if (DisplayConfigGetDeviceInfo(ref deviceName2) == 0)
					{
						string friendly = ToStr(deviceName2.monitorFriendlyDeviceName);
						string devicePath = ToStr(deviceName2.monitorDevicePath);
						dictionary[viewGdiDeviceName] = new MonitorMeta(friendly, devicePath);
					}
				}
			}
		}
		catch
		{
		}
		return dictionary;
	}

	private static string ToStr(ushort[] arr)
	{
		char[] array = new char[arr.Length];
		int length = 0;
		foreach (ushort num in arr)
		{
			if (num == 0)
			{
				break;
			}
			array[length++] = (char)num;
		}
		return new string(array, 0, length);
	}

	[DllImport("user32.dll")]
	private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPathArrayElements, out uint numModeInfoArrayElements);

	[DllImport("user32.dll")]
	private static extern int QueryDisplayConfig(uint flags, ref uint numPathArrayElements, [Out] DISPLAYCONFIG_PATH_INFO[] pathArray, ref uint numModeInfoArrayElements, [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray, nint currentTopologyId);

	[DllImport("user32.dll")]
	private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_SOURCE_DEVICE_NAME deviceName);

	[DllImport("user32.dll")]
	private static extern int DisplayConfigGetDeviceInfo(ref DISPLAYCONFIG_TARGET_DEVICE_NAME deviceName);
}
