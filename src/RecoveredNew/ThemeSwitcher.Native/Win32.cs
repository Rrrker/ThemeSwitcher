using System.Runtime.InteropServices;

namespace ThemeSwitcher.Native;

internal static class Win32
{
	public struct PhysicalMonitor
	{
		public nint hPhysicalMonitor;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
		public string szPhysicalMonitorDescription;
	}

	public delegate bool MonitorEnumProc(nint hMonitor, nint hdcMonitor, nint lprcMonitor, nint dwData);

	public struct RECT
	{
		public int Left;

		public int Top;

		public int Right;

		public int Bottom;
	}

	public const string PersonalizeKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize";

	public const string AppsUseLightThemeValue = "AppsUseLightTheme";

	public const string SystemUsesLightThemeValue = "SystemUsesLightTheme";

	public const string RunKey = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";

	public const int HWND_BROADCAST = 65535;

	public const int WM_SETTINGCHANGE = 26;

	/// <summary>
	/// 主题变化通知。与 <see cref="WM_SETTINGCHANGE"/> 配套广播：
	/// 前者让应用重新读取深浅色设置，后者让已经画出来的窗口边框、标题栏重画。
	/// </summary>
	public const int WM_THEMECHANGED = 0x031A;

	public const uint SMTO_NORMAL = 0u;

	public const uint SMTO_ABORTIFHUNG = 2u;

	/// <summary>
	/// 只要接收方还在正常处理消息，就不对它强制超时。
	///
	/// 没有这个标志时，uTimeout 对每个窗口都是硬上限：窗口只是忙了半秒
	/// （在渲染、加载、GC），这条通知就对它作废 —— 而它其实活得好好的。
	/// 这是「切换主题后有的窗口没变」的直接原因。
	/// </summary>
	public const uint SMTO_NOTIMEOUTIFNOTHUNG = 8u;

	public const int WM_POWERBROADCAST = 536;

	public const int PBT_APMRESUMESUSPEND = 6;

	public const int PBT_APMRESUMEAUTOMATIC = 18;

	public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

	public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

	public const int DWMWCP_DEFAULT = 0;

	public const int DWMWCP_DONOTROUND = 1;

	public const int DWMWCP_ROUND = 2;

	public const int DWMWCP_ROUNDSMALL = 3;

	// lParam 可为 null：WM_THEMECHANGED 这类消息不带字符串参数。
	[DllImport("user32.dll", CharSet = CharSet.Auto, SetLastError = true)]
	public static extern nint SendMessageTimeout(nint hWnd, uint Msg, nuint wParam, string? lParam, uint fuFlags, uint uTimeout, out nuint lpdwResult);

	[DllImport("user32.dll")]
	public static extern bool EnumDisplayMonitors(nint hdc, nint lprcClip, MonitorEnumProc lpfnEnum, nint dwData);

	[DllImport("dxva2.dll", SetLastError = true)]
	public static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(nint hMonitor, out uint pdwNumberOfPhysicalMonitors);

	[DllImport("dxva2.dll", SetLastError = true)]
	public static extern bool GetPhysicalMonitorsFromHMONITOR(nint hMonitor, uint dwPhysicalMonitorArraySize, [Out] PhysicalMonitor[] pPhysicalMonitorArray);

	[DllImport("dxva2.dll", SetLastError = true)]
	public static extern bool GetMonitorBrightness(nint hMonitor, out uint pdwMinimumBrightness, out uint pdwCurrentBrightness, out uint pdwMaximumBrightness);

	[DllImport("dxva2.dll", SetLastError = true)]
	public static extern bool SetMonitorBrightness(nint hMonitor, uint dwNewBrightness);

	[DllImport("dxva2.dll", SetLastError = true)]
	public static extern bool DestroyPhysicalMonitors(uint dwPhysicalMonitorArraySize, [In] PhysicalMonitor[] pPhysicalMonitorArray);

	[DllImport("dwmapi.dll")]
	public static extern int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);

	public static void ApplyRoundedCorners(nint hwnd)
	{
		int attrValue = 2;
		DwmSetWindowAttribute(hwnd, 33, ref attrValue, 4);
	}

	public static void ApplyImmersiveDarkMode(nint hwnd, bool dark)
	{
		int attrValue = (dark ? 1 : 0);
		if (DwmSetWindowAttribute(hwnd, 20, ref attrValue, 4) != 0)
		{
			DwmSetWindowAttribute(hwnd, 19, ref attrValue, 4);
		}
	}

	[DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
	public static extern int SetWindowTheme(nint hwnd, string? pszSubAppName, string? pszSubIdList);

	/// <summary>
	/// 销毁由 <c>Bitmap.GetHicon()</c> 等创建的图标句柄。
	///
	/// 必须显式调用：<c>Icon.FromHandle</c> 不接管 HICON 的所有权，
	/// 不销毁就会每次泄漏一个 GDI 对象。
	/// </summary>
	[DllImport("user32.dll", SetLastError = true)]
	public static extern bool DestroyIcon(nint hIcon);

	public static void ApplyControlDarkMode(nint hwnd, bool dark)
	{
		try
		{
			SetWindowTheme(hwnd, dark ? "DarkMode_Explorer" : "", null);
		}
		catch
		{
		}
	}

	/// <summary>SPI_GETCLIENTAREAANIMATION：系统「动画效果」开关。</summary>
	private const int SpiGetClientAreaAnimation = 0x1042;

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool SystemParametersInfo(int uiAction, int uiParam, out int pvParam, int fWinIni);

	/// <summary>
	/// 系统是否开启了「辅助功能 → 视觉效果 → 动画效果」。
	///
	/// 关掉它的用户（晕动症、远程桌面、老机器）不该被我们的淡入和滑块运动打扰。
	/// 读不到时返回 true：宁可动画正常，也不要因为一次 API 调用失败而永久关掉动效。
	/// </summary>
	public static bool ClientAreaAnimationEnabled()
	{
		try
		{
			if (SystemParametersInfo(SpiGetClientAreaAnimation, 0, out int value, 0))
			{
				return value != 0;
			}
		}
		catch
		{
		}
		return true;
	}
}
