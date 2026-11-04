using System;
using System.Collections.Generic;
using System.Management;
using ThemeSwitcher.Models;
using ThemeSwitcher.Native;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

public static class BrightnessService
{
	private static BrightnessCapability? _cachedCap;

	private static readonly object CapLock = new object();

	public static BrightnessCapability Detect()
	{
		if (_cachedCap.HasValue)
		{
			return _cachedCap.Value;
		}
		lock (CapLock)
		{
			if (_cachedCap.HasValue)
			{
				return _cachedCap.Value;
			}
			_cachedCap = DetectCore();
			return _cachedCap.Value;
		}
	}

	private static BrightnessCapability DetectCore()
	{
		try
		{
			bool ddcOk = false;
			WithPhysicalMonitors(delegate(List<Win32.PhysicalMonitor> monitors)
			{
				foreach (Win32.PhysicalMonitor monitor in monitors)
				{
					if (Win32.GetMonitorBrightness(monitor.hPhysicalMonitor, out var _, out var _, out var _))
					{
						ddcOk = true;
						break;
					}
				}
			});
			if (ddcOk)
			{
				return BrightnessCapability.DdcCi;
			}
		}
		catch (Exception ex)
		{
			Logger.Warn("DDC/CI 探测异常: " + ex.Message);
		}
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
			if (managementObjectSearcher.Get().Count > 0)
			{
				return BrightnessCapability.Wmi;
			}
		}
		catch (Exception ex2)
		{
			Logger.Warn("WMI 亮度探测异常: " + ex2.Message);
		}
		return BrightnessCapability.Unsupported;
	}

	public static bool SetBrightness(int percent)
	{
		percent = Math.Clamp(percent, 0, 100);
		try
		{
			bool anyOk = false;
			WithPhysicalMonitors(delegate(List<Win32.PhysicalMonitor> monitors)
			{
				foreach (Win32.PhysicalMonitor monitor in monitors)
				{
					if (Win32.GetMonitorBrightness(monitor.hPhysicalMonitor, out var pdwMinimumBrightness, out var _, out var pdwMaximumBrightness) && pdwMaximumBrightness > pdwMinimumBrightness)
					{
						uint dwNewBrightness = (uint)((double)pdwMinimumBrightness + (double)(pdwMaximumBrightness - pdwMinimumBrightness) * ((double)percent / 100.0));
						if (Win32.SetMonitorBrightness(monitor.hPhysicalMonitor, dwNewBrightness))
						{
							anyOk = true;
						}
					}
				}
			});
			if (anyOk)
			{
				Logger.Info($"DDC/CI 设置亮度 {percent}%");
				return true;
			}
		}
		catch (Exception ex)
		{
			Logger.Warn("DDC/CI 设置亮度异常: " + ex.Message);
		}
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
			using ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectSearcher.Get().GetEnumerator();
			if (managementObjectEnumerator.MoveNext())
			{
				((ManagementObject)managementObjectEnumerator.Current).InvokeMethod("WmiSetBrightness", new object[2]
				{
					1u,
					(byte)percent
				});
				Logger.Info($"WMI 设置亮度 {percent}%");
				return true;
			}
		}
		catch (Exception ex2)
		{
			Logger.Warn("WMI 设置亮度异常: " + ex2.Message);
		}
		return false;
	}

	public static int? GetBrightness()
	{
		try
		{
			int? result = null;
			WithPhysicalMonitors(delegate(List<Win32.PhysicalMonitor> monitors)
			{
				foreach (Win32.PhysicalMonitor monitor in monitors)
				{
					if (Win32.GetMonitorBrightness(monitor.hPhysicalMonitor, out var pdwMinimumBrightness, out var pdwCurrentBrightness, out var pdwMaximumBrightness) && pdwMaximumBrightness > pdwMinimumBrightness)
					{
						result = (int)Math.Round((double)(pdwCurrentBrightness - pdwMinimumBrightness) * 100.0 / (double)(pdwMaximumBrightness - pdwMinimumBrightness));
						break;
					}
				}
			});
			if (result.HasValue)
			{
				return result;
			}
		}
		catch (Exception ex)
		{
			Logger.Warn("DDC/CI 读取亮度异常: " + ex.Message);
		}
		try
		{
			using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightness");
			foreach (ManagementObject item in managementObjectSearcher.Get())
			{
				object obj = item["CurrentBrightness"];
				if (obj != null)
				{
					return Convert.ToInt32(obj);
				}
			}
		}
		catch (Exception ex2)
		{
			Logger.Warn("WMI 读取亮度异常: " + ex2.Message);
		}
		return null;
	}

	private static void WithPhysicalMonitors(Action<List<Win32.PhysicalMonitor>> action)
	{
		List<Win32.PhysicalMonitor> list = EnumeratePhysicalMonitors();
		if (list.Count == 0)
		{
			return;
		}
		try
		{
			action(list);
		}
		finally
		{
			Win32.DestroyPhysicalMonitors((uint)list.Count, list.ToArray());
		}
	}

	private static List<Win32.PhysicalMonitor> EnumeratePhysicalMonitors()
	{
		List<Win32.PhysicalMonitor> result = new List<Win32.PhysicalMonitor>();
		Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate(nint hMonitor, nint _, nint _, nint _)
		{
			if (Win32.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out var pdwNumberOfPhysicalMonitors) && pdwNumberOfPhysicalMonitors != 0)
			{
				Win32.PhysicalMonitor[] array = new Win32.PhysicalMonitor[pdwNumberOfPhysicalMonitors];
				if (Win32.GetPhysicalMonitorsFromHMONITOR(hMonitor, pdwNumberOfPhysicalMonitors, array))
				{
					result.AddRange(array);
				}
			}
			return true;
		}, IntPtr.Zero);
		return result;
	}
}
