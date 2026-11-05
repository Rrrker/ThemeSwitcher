using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

/// <summary>
/// Run 启动项的存取边界。
///
/// 为什么单独抽出来：启动项逻辑必须在**隔离的注册表替身**上验证
/// （同名覆盖、路径更新、关闭自启、只清本程序产生的陈旧项），
/// 否则测试要么不敢跑、要么会改用户真实的开机启动设置。
/// 生产实现仍然走原来的 HKCU\...\Run。
/// </summary>
internal interface IRunKeyStore
{
    IReadOnlyList<string> GetValueNames();

    string? GetValue(string name);

    void SetValue(string name, string value);

    void DeleteValue(string name);
}

/// <summary>生产实现：真实的 HKCU\Software\Microsoft\Windows\CurrentVersion\Run。</summary>
internal sealed class RegistryRunKeyStore : IRunKeyStore
{
    public IReadOnlyList<string> GetValueNames()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Native.Win32.RunKey);
        return key?.GetValueNames() ?? Array.Empty<string>();
    }

    public string? GetValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Native.Win32.RunKey);
        return key?.GetValue(name)?.ToString();
    }

    public void SetValue(string name, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(Native.Win32.RunKey, writable: true);
        key.SetValue(name, value, RegistryValueKind.String);
    }

    public void DeleteValue(string name)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Native.Win32.RunKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }
}

/// <summary>维护当前用户唯一一条开机启动记录。</summary>
public static class StartupService
{
    public const string ValueName = "ThemeSwitcher";

    /// <summary>仅测试用：替换底层存储，避免触碰真实 Run 项。生产代码从不设置。</summary>
    internal static IRunKeyStore? StoreOverrideForTesting { get; set; }

    private static IRunKeyStore Store => StoreOverrideForTesting ?? new RegistryRunKeyStore();

    public static bool IsEnabled() => Store.GetValue(ValueName) != null;

    public static void SetEnabled(bool enabled) =>
        SetEnabled(enabled, Environment.ProcessPath ?? string.Empty);

    /// <summary>带显式 exe 路径的重载，便于测试不同安装位置。</summary>
    internal static void SetEnabled(bool enabled, string executablePath)
    {
        IRunKeyStore store = Store;
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                // 拿不到自身路径时宁可什么都不写：写一条指向空的启动项
                // 只会在每次开机时静默失败，比没有更难查。
                Logger.Warn("无法确定程序路径，跳过写入开机启动项。");
                return;
            }

            // 同名值覆盖更新，不会追加多条；每次都刷新路径，
            // 解决换目录后仍指向旧 exe 的问题。
            store.SetValue(ValueName, $"\"{executablePath}\" --minimized");
        }
        else
        {
            store.DeleteValue(ValueName);
        }

        // 无论开启还是关闭，都清理历史遗留的重复项。
        RemoveStaleEntries(store, executablePath);
    }

    /// <summary>
    /// 清理旧版本/手动复制遗留的重复启动项。
    ///
    /// 安全边界：只删「名字里带 ThemeSwitcher **且** 值指向 ThemeSwitcher.exe」
    /// 的条目。两个条件缺一不可 —— 只看名字会误删别人的启动项，
    /// 只看值会误删恰好同目录的无关项。
    /// </summary>
    internal static void RemoveStaleEntries(IRunKeyStore store, string? executablePath)
    {
        _ = executablePath;

        foreach (string name in store.GetValueNames().ToList())
        {
            if (string.Equals(name, ValueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!name.Contains("ThemeSwitcher", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string value = store.GetValue(name) ?? string.Empty;
            if (!value.Contains("ThemeSwitcher.exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Logger.Info("清理陈旧的启动项: " + name);
            store.DeleteValue(name);
        }
    }

    /// <summary>统计指向本程序的启动项条数，用于断言「只有一个正式值」。</summary>
    internal static int CountEntriesFor(IRunKeyStore store, string executablePath)
    {
        string quoted = "\"" + executablePath + "\"";
        return store.GetValueNames()
            .Count(n =>
            {
                string v = store.GetValue(n) ?? string.Empty;
                return v.Contains(quoted, StringComparison.OrdinalIgnoreCase);
            });
    }
}
