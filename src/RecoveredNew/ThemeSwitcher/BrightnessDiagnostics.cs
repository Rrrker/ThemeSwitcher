using System;
using System.Diagnostics;
using ThemeSwitcher.Core;
using ThemeSwitcher.Models;

namespace ThemeSwitcher;

/// <summary>
/// 亮度诊断：把亮度调节这条链路的实情打印出来。
///
/// 用来排查「主题切了、亮度没跟着变」。以前这个问题在日志里只有一条
/// 「WMI 设置亮度异常: 不支持」，而真正的断点（DDC 读不到）一个字都没有。
///
/// 行为：
///   - 只读探测逐台显示器的 DDC/CI 亮度范围；
///   - 再做一次「设回当前值」的写入验证（屏幕亮度不变）；
///   - 不读、不写用户的配置；日志写到隔离目录，不碰真实的 app.log。
///
/// 退出码：0 = 亮度可调且写入成功；1 = 读得到但写入失败；2 = 读不到（不支持）。
/// </summary>
internal static class BrightnessDiagnostics
{
    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        Console.WriteLine("=== 逐台探测（只读，绕过缓存） ===");
        BrightnessService.ProbeResult probe = BrightnessService.Probe();
        if (!probe.EnumeratedAny)
        {
            Console.WriteLine("结果: " + (probe.Error ?? "枚举不到任何物理显示器"));
        }
        else if (probe.Monitors.Count == 0)
        {
            Console.WriteLine("结果: " + (probe.Error ?? "有显示器，但都读不到亮度"));
        }
        else
        {
            for (int i = 0; i < probe.Monitors.Count; i++)
            {
                BrightnessRange r = probe.Monitors[i];
                string state = r.Adjustable
                    ? $"可调  当前 {(int)Math.Round((r.Current - r.Min) * 100.0 / (r.Max - r.Min))}%"
                    : "不可调（Min == Max）";
                Console.WriteLine($"显示器 {i}: 范围 {r.Min}–{r.Max}  当前 {r.Current}  {state}");
            }
            if (probe.Error != null)
            {
                Console.WriteLine("注意: " + probe.Error);
            }
        }

        Console.WriteLine();
        Console.WriteLine("=== 程序判定的调节方式 ===");
        // 绕过缓存重新判定，反映的是此刻的真实能力，而不是开机那一次的结论。
        BrightnessService.InvalidateCapabilityCache();
        BrightnessCapability cap = BrightnessService.Detect();
        Console.WriteLine("Detect() = " + cap);

        Console.WriteLine();
        Console.WriteLine("=== 写入验证（设回当前值，屏幕亮度不变） ===");
        int? current = probe.CurrentPercent;
        if (current == null)
        {
            Console.WriteLine("跳过：读不到当前亮度，无可写目标。");
            Console.WriteLine();
            Console.WriteLine("结论: 这台显示器现在不能用 DDC/CI 调亮度。");
            return 2;
        }

        Console.WriteLine($"当前 {current}%，写入 {current}% …");
        Stopwatch sw = Stopwatch.StartNew();
        bool ok = BrightnessService.SetBrightness(current.Value);
        sw.Stop();
        Console.WriteLine($"SetBrightness({current}) -> {ok}   耗时 {sw.ElapsedMilliseconds} ms");

        int? after = BrightnessService.GetBrightness();
        Console.WriteLine($"写回后读到: {(after == null ? "(读不到)" : after + "%")}");

        Console.WriteLine();
        if (ok)
        {
            Console.WriteLine($"结论: 亮度可调（{cap}），写入成功。");
            return 0;
        }
        Console.WriteLine("结论: 读得到亮度，但写入失败。详见下面的日志摘要。");
        return 1;
    }
}
