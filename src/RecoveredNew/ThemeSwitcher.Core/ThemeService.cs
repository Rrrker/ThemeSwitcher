using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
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

    /// <summary>
    /// 仅测试用：替换「发一条广播」的实现，让自检不必真的向全系统广播，
    /// 同时能断言广播用的是哪些参数（超时、标志、发了几条）。
    /// 传 null 恢复 Win32 实现。生产代码从不调用。
    /// </summary>
    internal static Func<uint, string?, bool>? SendBroadcastOverrideForTesting { get; set; }

    /// <summary>
    /// 广播每条消息的等待上限。
    ///
    /// 系统判定一个线程「没响应」的标准是 5 秒内没有取消息
    /// （SendMessageTimeout 文档）。等待上限取同一个数，配合
    /// SMTO_NOTIMEOUTIFNOTHUNG：正常但在忙的窗口等到它处理完，
    /// 真正卡死的窗口按 5 秒规则跳过。
    ///
    /// 以前是 500 毫秒：窗口只要忙过半秒，通知就对它作废 ——
    /// 这是「切换主题后有的窗口没变」的直接原因。
    /// </summary>
    private const uint BroadcastTimeoutMs = 5000;

    /// <summary>广播用的标志。</summary>
    private const uint BroadcastFlags =
        Native.Win32.SMTO_ABORTIFHUNG | Native.Win32.SMTO_NOTIMEOUTIFNOTHUNG;

    /// <summary>
    /// 切换主题后要向全系统发的通知，按发送顺序。
    ///
    /// WM_SETTINGCHANGE 让应用重新读取深浅色设置；
    /// WM_THEMECHANGED 让已经画出来的窗口边框、标题栏重画。
    /// 只发第一条时，部分窗口的内容变了、边框还是旧颜色。
    /// </summary>
    private static readonly (uint Msg, string? Param)[] ThemeChangeBroadcasts =
    {
        (Native.Win32.WM_SETTINGCHANGE, "ImmersiveColorSet"),
        (Native.Win32.WM_THEMECHANGED, null)
    };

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

            // 注册表已经改了，必须保证通知一定发得出去，所以先安排广播、再做别的。
            StartBroadcast();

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

    /// <summary>
    /// 在专用后台线程上广播主题变化。
    ///
    /// 为什么不用线程池（以前是 Task.Run）：广播最坏要等好几秒
    /// （卡死的窗口各占 5 秒），而线程池的线程是慢慢扩容的。
    /// 程序里另有亮度联动也用线程池，万一广播排在一个被占住的线程后面，
    /// 通知就被推迟 —— 注册表早已是新的，窗口却还按旧主题显示。
    /// 专用线程没有排队问题，并且设为后台线程，不阻止程序退出。
    /// </summary>
    private static void StartBroadcast()
    {
        var thread = new Thread(BroadcastSettingChange)
        {
            IsBackground = true,
            Name = "ThemeChangeBroadcast"
        };
        thread.Start();
    }

    /// <summary>
    /// 逐条向所有顶层窗口发送主题变化通知。
    ///
    /// 逐条而不是一次发完是有意的：一条失败不该带走另一条。
    /// 每条都检查返回值并留痕 —— 广播不提供「哪个窗口没收到」的信息，
    /// 至少要知道「这条消息整体发出去没有」。
    /// </summary>
    private static void BroadcastSettingChange()
    {
        foreach ((uint msg, string? param) in ThemeChangeBroadcasts)
        {
            bool ok = SendBroadcast(msg, param);
            if (ok)
            {
                Logger.Info($"主题变化通知已广播：{DescribeMessage(msg)}");
            }
            else
            {
                int error = Marshal.GetLastWin32Error();
                Logger.Warn($"主题变化通知广播未完成：{DescribeMessage(msg)}"
                    + (error == 0 ? "" : $"（错误 {error}）"));
            }
        }
    }

    private static bool SendBroadcast(uint msg, string? param)
    {
        Func<uint, string?, bool>? send = SendBroadcastOverrideForTesting;
        if (send != null)
        {
            return send(msg, param);
        }

        // 文档：函数不一定设置错误码，调用前先清零，失败时才能区分。
        Marshal.SetLastPInvokeError(0);
        nint result = Win32.SendMessageTimeout(
            Native.Win32.HWND_BROADCAST, msg, UIntPtr.Zero, param,
            BroadcastFlags, BroadcastTimeoutMs, out nuint _);
        return result != 0;
    }

    /// <summary>广播实际使用的标志与超时。给自检断言用，避免测试里再抄一遍常量。</summary>
    internal static (uint Flags, uint TimeoutMs) BroadcastParameters =>
        (BroadcastFlags, BroadcastTimeoutMs);

    /// <summary>一次主题变化会广播的消息列表（按发送顺序）。给自检断言用。</summary>
    internal static IReadOnlyList<(uint Msg, string? Param)> BroadcastMessages => ThemeChangeBroadcasts;

    /// <summary>
    /// 仅测试用：在线程池线程上走一遍「主题变化通知」的广播流程。
    ///
    /// 不经过 ApplyTheme —— 那会真的改注册表、真的切换用户当前的主题。
    /// 这里直接跑广播本身（配合 SendBroadcastOverrideForTesting 截获参数），
    /// 测的是真正会被执行的那段逻辑。
    /// </summary>
    internal static Task RunBroadcastForTesting() => Task.Run(BroadcastSettingChange);

    private static string DescribeMessage(uint msg) => msg switch
    {
        Native.Win32.WM_SETTINGCHANGE => "WM_SETTINGCHANGE",
        Native.Win32.WM_THEMECHANGED => "WM_THEMECHANGED",
        _ => $"0x{msg:X}"
    };
}
