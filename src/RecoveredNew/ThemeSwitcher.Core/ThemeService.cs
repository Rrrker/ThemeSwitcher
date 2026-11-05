using System;
using System.Threading.Tasks;
using Microsoft.Win32;
using ThemeSwitcher.Models;
using ThemeSwitcher.Native;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

/// <summary>
/// 主题读写。
///
/// 关键约束：写入时同时改 <c>AppsUseLightTheme</c> 和 <c>SystemUsesLightTheme</c>，
/// 因此**判断“已经是目标主题了吗”也必须同时看这两个值**。
///
/// 这里曾经只看 AppsUseLightTheme：一旦某个外部因素（组策略、其他工具、
/// 手动改注册表、半途失败）让两个值不一致，调度器就会认为
/// 「当前已经是目标主题」，于是永远不再纠正 —— 界面看是深色、
/// 开始菜单却是浅色，而且不会自愈。
/// </summary>
public static class ThemeService
{
    /// <summary>
    /// 仅测试用：替换读取实现，让测试不必碰真实注册表。
    /// 传 null 恢复注册表实现。生产代码从不调用。
    /// </summary>
    internal static Func<(int? apps, int? system)>? ReadValuesOverrideForTesting { get; set; }

    /// <summary>读当前提供界面显示的主题（以 App 主题为准）。</summary>
    public static AppTheme GetCurrentTheme()
    {
        (int? apps, int? system) = ReadValues();
        _ = system;
        if (apps is int a)
        {
            return a != 1 ? AppTheme.Dark : AppTheme.Light;
        }
        return AppTheme.Light;
    }

    /// <summary>
    /// 目标主题是否**已经完全到位**（两个值都等于目标）。
    ///
    /// 调度器必须用它来决定是否纠正，而不是用 <see cref="GetCurrentTheme"/>：
    /// 后者只反映 App 主题，两者不一致时会漏掉需要修复的情况。
    /// </summary>
    public static bool IsThemeApplied(AppTheme theme)
    {
        int want = theme == AppTheme.Light ? 1 : 0;
        (int? apps, int? system) = ReadValues();
        // 任一值缺失也算「没到位」：缺失意味着写失败或被外部清掉，应当重写。
        return apps == want && system == want;
    }

    private static (int? apps, int? system) ReadValues()
    {
        Func<(int? apps, int? system)>? overrideReader = ReadValuesOverrideForTesting;
        if (overrideReader != null)
        {
            return overrideReader();
        }
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Native.Win32.PersonalizeKey);
            return (key?.GetValue(Native.Win32.AppsUseLightThemeValue) as int?,
                    key?.GetValue(Native.Win32.SystemUsesLightThemeValue) as int?);
        }
        catch (Exception ex)
        {
            // 读不到就当没有值，让调用方决定覆盖。不能抛：托盘程序不该因为
            // 一次注册表读取失败就退出。
            Logger.Warn("读取主题注册表失败: " + ex.Message);
            return (null, null);
        }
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
