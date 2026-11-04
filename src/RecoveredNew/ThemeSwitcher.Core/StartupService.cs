using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ThemeSwitcher.Core;

/// <summary>维护当前用户唯一一条开机启动记录。</summary>
public static class StartupService
{
    public const string ValueName = "ThemeSwitcher";

    public static bool IsEnabled()
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(Native.Win32.RunKey);
        return key?.GetValue(ValueName) != null;
    }

    public static void SetEnabled(bool enabled)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(Native.Win32.RunKey, writable: true);
        if (enabled)
        {
            // SetValue 对同名值执行覆盖更新，不会追加多个 ThemeSwitcher。
            // 每次保存都更新路径，解决换目录后仍指向旧 exe 的问题。
            string executablePath = Application.ExecutablePath;
            key.SetValue(ValueName, $"\"{executablePath}\" --minimized", RegistryValueKind.String);
            RemoveStaleEntries(key, executablePath);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            RemoveStaleEntries(key, executablePath: null);
        }
    }

    /// <summary>
    /// 清理旧版本/手动复制遗留的重复启动项。
    /// 只删除“名字像 ThemeSwitcher 且值指向 ThemeSwitcher.exe”的条目，
    /// 不碰其他软件的启动项，也不动当前正式值。
    /// </summary>
    private static void RemoveStaleEntries(RegistryKey key, string? executablePath)
    {
        foreach (string name in key.GetValueNames())
        {
            if (string.Equals(name, ValueName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!name.Contains("ThemeSwitcher", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            string value = key.GetValue(name)?.ToString() ?? string.Empty;
            if (!value.Contains("ThemeSwitcher.exe", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            // 指向当前 exe 的条目也算重复，应合并为唯一值。
            _ = executablePath;
            key.DeleteValue(name, throwOnMissingValue: false);
        }
    }
}
