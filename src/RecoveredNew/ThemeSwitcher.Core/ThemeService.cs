using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using ThemeSwitcher.Models;
using ThemeSwitcher.Native;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

public static class ThemeService
{
	public static AppTheme GetCurrentTheme()
	{
		using RegistryKey? registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize");
		if (registryKey?.GetValue("AppsUseLightTheme") is int num)
		{
			return (num != 1) ? AppTheme.Dark : AppTheme.Light;
		}
		return AppTheme.Light;
	}

	public static bool ApplyTheme(AppTheme theme, Config? config = null)
	{
		try
		{
			int num = ((theme == AppTheme.Light) ? 1 : 0);
			using RegistryKey registryKey = Registry.CurrentUser.CreateSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", writable: true);
			int? obj = registryKey.GetValue("AppsUseLightTheme") as int?;
			int? num2 = registryKey.GetValue("SystemUsesLightTheme") as int?;
			if (obj == num && num2 == num)
			{
				Logger.Info($"已是目标主题 {theme}，无需切换。");
				return false;
			}
			registryKey.SetValue("AppsUseLightTheme", num, RegistryValueKind.DWord);
			registryKey.SetValue("SystemUsesLightTheme", num, RegistryValueKind.DWord);
			registryKey.Flush();
			Logger.Info($"已切换主题为 {theme}。");
			Task.Run((Action)BroadcastSettingChange);
			if (config != null && config.LinkBrightnessToTheme)
			{
				int target = ((theme == AppTheme.Dark) ? config.DarkBrightness : config.LightBrightness);
				Task.Run(delegate
				{
					try
					{
						BrightnessService.SetBrightness(target);
					}
					catch (Exception ex)
					{
						Logger.Warn("联动亮度失败: " + ex.Message);
					}
				});
			}
			return true;
		}
		catch (Exception value)
		{
			Logger.Error($"切换主题失败: {value}");
			return false;
		}
	}

	private static void BroadcastSettingChange()
	{
		Win32.SendMessageTimeout(65535, 26u, UIntPtr.Zero, "ImmersiveColorSet\0", 2u, 500u, out var _);
	}
}
