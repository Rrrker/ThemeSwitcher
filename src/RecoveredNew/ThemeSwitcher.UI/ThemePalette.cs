using System.Drawing;
using Microsoft.Win32;
using ThemeSwitcher.Core;
using ThemeSwitcher.Models;

namespace ThemeSwitcher.UI;

public class ThemePalette
{
	public Color Surface { get; set; }

	public Color SurfaceVariant { get; set; }

	public Color SurfaceElevated { get; set; }

	public Color Border { get; set; }

	public Color OnSurface { get; set; }

	public Color OnSurfaceSecondary { get; set; }

	public Color Accent { get; set; }

	public Color AccentText { get; set; }

	public Color AccentHover { get; set; }

	public Color Success { get; set; }

	public Color Warning { get; set; }

	public bool IsDark { get; }

	private ThemePalette(bool isDark)
	{
		IsDark = isDark;
	}

	public static ThemePalette Detect()
	{
		if (ThemeService.GetCurrentTheme() != AppTheme.Dark)
		{
			return Light();
		}
		return Dark();
	}

	public static ThemePalette Light()
	{
		return new ThemePalette(isDark: false)
		{
			Surface = Color.FromArgb(249, 249, 249),
			SurfaceVariant = Color.FromArgb(255, 255, 255),
			SurfaceElevated = Color.FromArgb(243, 243, 243),
			Border = Color.FromArgb(229, 229, 229),
			OnSurface = Color.FromArgb(32, 32, 32),
			OnSurfaceSecondary = Color.FromArgb(102, 102, 102),
			Accent = SystemAccent(),
			AccentText = Color.White,
			AccentHover = Color.FromArgb(30, Color.Black),
			Success = Color.FromArgb(22, 124, 90),
			Warning = Color.FromArgb(196, 120, 24)
		};
	}

	public static ThemePalette Dark()
	{
		return new ThemePalette(isDark: true)
		{
			Surface = Color.FromArgb(32, 32, 32),
			SurfaceVariant = Color.FromArgb(45, 45, 45),
			SurfaceElevated = Color.FromArgb(38, 38, 38),
			Border = Color.FromArgb(64, 64, 64),
			OnSurface = Color.FromArgb(243, 243, 243),
			OnSurfaceSecondary = Color.FromArgb(170, 170, 170),
			Accent = SystemAccent(),
			AccentText = Color.White,
			AccentHover = Color.FromArgb(40, Color.White),
			Success = Color.FromArgb(76, 184, 144),
			Warning = Color.FromArgb(230, 170, 80)
		};
	}

	private static Color SystemAccent()
	{
		try
		{
			using RegistryKey registryKey = Registry.CurrentUser.OpenSubKey("Software\\Microsoft\\Windows\\DWM");
			if (registryKey?.GetValue("ColorizationColor") is int argb)
			{
				return Color.FromArgb(argb);
			}
		}
		catch
		{
		}
		return Color.FromArgb(0, 120, 212);
	}
}
