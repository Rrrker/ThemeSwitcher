using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ThemeSwitcher.Utils;

/// <summary>
/// 托盘（通知区域）诊断。
///
/// 用途：当「进程在跑但看不到托盘图标」时，判断图标到底有没有注册进系统。
/// 系统托盘里每个图标对应工具栏上的一个按钮，数一下按钮数量就能确定。
/// </summary>
internal static class TrayProbe
{
    private const uint TB_BUTTONCOUNT = 0x0418;
    private const uint WM_USER = 0x0400;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? win);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? cls, string? win);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);

    private delegate bool EnumProc(IntPtr h, IntPtr l);

    /// <summary>统计系统托盘里当前的图标数量。</summary>
    public static int CountTrayIcons()
    {
        try
        {
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray == IntPtr.Zero)
            {
                return -1;
            }

            IntPtr notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
            if (notify == IntPtr.Zero)
            {
                return -1;
            }

            int total = 0;
            EnumChildWindows(notify, (h, l) =>
            {
                var sb = new StringBuilder(256);
                GetClassNameW(h, sb, 256);
                // 托盘图标的载体是 ToolbarWindow32
                if (sb.ToString().Contains("ToolbarWindow32", StringComparison.OrdinalIgnoreCase))
                {
                    IntPtr r = SendMessage(h, TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero);
                    int n = r.ToInt32();
                    if (n > 0)
                    {
                        total += n;
                    }
                }
                return true;
            }, IntPtr.Zero);

            return total;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>把托盘结构打印出来，用于排障。</summary>
    public static void Dump()
    {
        Console.WriteLine("=== 托盘结构 ===");

        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        Console.WriteLine("Shell_TrayWnd   = " + tray);
        if (tray == IntPtr.Zero)
        {
            Console.WriteLine("找不到任务栏，可能不是常规桌面会话。");
            return;
        }

        IntPtr notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        Console.WriteLine("TrayNotifyWnd   = " + notify);

        // Win11 的溢出区是独立窗口
        IntPtr overflow = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
        Console.WriteLine("溢出区窗口      = " + overflow);

        Console.WriteLine("可见图标数      = " + CountTrayIcons());

        if (notify != IntPtr.Zero)
        {
            Console.WriteLine("=== TrayNotifyWnd 的子窗口 ===");
            EnumChildWindows(notify, (h, l) =>
            {
                var sb = new StringBuilder(256);
                GetClassNameW(h, sb, 256);
                IntPtr r = SendMessage(h, TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero);
                Console.WriteLine($"  hwnd={h} class='{sb}' 按钮数={r.ToInt32()}");
                return true;
            }, IntPtr.Zero);
        }
    }
}
