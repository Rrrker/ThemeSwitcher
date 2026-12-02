using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Threading;
using ThemeSwitcher.Models;
using ThemeSwitcher.Native;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

/// <summary>一台显示器的 DDC/CI 亮度范围。Min &lt; Max 才支持调亮度。</summary>
public readonly record struct BrightnessRange(int Min, int Current, int Max)
{
    public bool Adjustable => Max > Min;
}

/// <summary>一轮 DDC/CI 设置没成的原因。分开记是为了让日志说出断在哪一步。</summary>
public enum DdcFailure
{
    /// <summary>系统里枚举不到任何物理显示器。</summary>
    NoMonitor,

    /// <summary>有显示器，但没有一台能读出亮度（刚唤醒、已断连、转接器不透传）。</summary>
    NotReadable,

    /// <summary>读得到亮度范围，但写入被显示器拒绝。</summary>
    SetRejected
}

/// <summary>
/// 一次枚举内的显示器集合。读范围与写入必须在同一个实例上完成：
/// 两次枚举之间显示器可能增减或换序，分开做会让「第 i 台」指向别的屏。
/// </summary>
public interface IPhysicalMonitorSet : IDisposable
{
    /// <summary>逐台读亮度。读不到的那台返回 null（仍占位，保证序号对得上）。</summary>
    IReadOnlyList<BrightnessRange?> ReadAll();

    /// <summary>把第 index 台设为 value（显示器原始刻度）。</summary>
    bool TrySet(int index, uint value);
}

public interface IPhysicalMonitorAccess
{
    /// <summary>枚举显示器。一台都没有时返回 null。</summary>
    IPhysicalMonitorSet? Open();
}

public static class BrightnessService
{
	private static BrightnessCapability? _cachedCap;

	private static readonly object CapLock = new object();

    /// <summary>
    /// 仅测试用：替换 DDC/CI 访问层，让自检不必真的动显示器。
    /// 传 null 恢复 Win32 实现。生产代码从不调用。
    /// </summary>
    internal static IPhysicalMonitorAccess? AccessOverrideForTesting { get; set; }

    /// <summary>
    /// 仅测试用：让重试不真的等待（否则自检要拖好几秒）。
    /// 生产环境为 null，按 <see cref="RetryDelay"/> 实打实地等。
    /// </summary>
    internal static Action? RetryDelayOverrideForTesting { get; set; }

    /// <summary>
    /// 仅测试用：替换 WMI 回退的「设置亮度」，让自检不必真的查 WMI。
    ///
    /// 必须有这个口子：DDC 那条路替身接住之后，「显示器始终不应答」的用例
    /// 会掉进 WMI 回退 —— 如果 WMI 还是真代码，自检就去动了真实的系统接口。
    /// （这个坑踩过一次：DDC 注入了、WMI 没注入，自检真的改了用户屏幕亮度。）
    /// 传 null 恢复真实 WMI。生产代码从不调用。
    /// </summary>
    internal static Func<int, bool>? WmiSetOverrideForTesting { get; set; }

    /// <summary>
    /// DDC/CI 两次尝试之间的间隔。
    ///
    /// 实测失败集中在显示器刚从睡眠醒来的瞬间，DDC 通道要几百毫秒才恢复。
    /// </summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>
    /// 一次调亮度最多尝试几轮 DDC/CI。
    ///
    /// 以前只试 1 次：失败就掉进 WMI 回退，而外接屏普遍不支持 WMI，
    /// 结果是「主题切了、亮度没跟」，并且没有第二次机会。
    /// 日志里 2026-11-20 起每一次自动切换都是这样失败的。
    /// </summary>
    private const int DdcAttempts = 3;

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

    /// <summary>
    /// 作废能力缓存，下次 <see cref="Detect"/> 重新探测。
    ///
    /// 显示器是热插拔的：换线、断电再通电，能力都会变。开机探测一次就缓存到进程结束，
    /// 会让面板的滑条长期停在一个过期的结论上。
    /// </summary>
    public static void InvalidateCapabilityCache()
    {
        lock (CapLock)
        {
            _cachedCap = null;
        }
    }

    /// <summary>
    /// 只读探测：逐台读出显示器的亮度范围，不写任何东西。
    ///
    /// 给 --brightness-check 诊断入口用。以前失败时日志里只有「WMI 不支持」，
    /// 真正的断点（哪台显示器、读到什么、DDC 通不通）一个字都没有，
    /// 排障只能靠猜。这个方法就是为了把那一步的实情摆出来。
    ///
    /// 读不到任何一台时 <see cref="Error"/> 会说明是枚举不到还是不应答。
    /// </summary>
    public sealed record ProbeResult(
        IReadOnlyList<BrightnessRange> Monitors,
        bool EnumeratedAny,
        string? Error)
    {
        /// <summary>第一台支持调亮度的显示器当前亮度（百分比），没有则 null。</summary>
        public int? CurrentPercent
        {
            get
            {
                foreach (BrightnessRange r in Monitors)
                {
                    if (r.Adjustable)
                    {
                        return (int)Math.Round((r.Current - r.Min) * 100.0 / (r.Max - r.Min));
                    }
                }
                return null;
            }
        }
    }

    /// <summary>
    /// 只读探测，绕过一切缓存，直接问硬件。
    /// 任何异常都被收进 <see cref="ProbeResult.Error"/>，不向外抛。
    /// </summary>
    public static ProbeResult Probe()
    {
        try
        {
            IPhysicalMonitorSet? set = Access.Open();
            if (set == null)
            {
                return new ProbeResult(Array.Empty<BrightnessRange>(), false, "枚举不到任何物理显示器");
            }
            using (set)
            {
                List<BrightnessRange> found = new List<BrightnessRange>();
                int unreadable = 0;
                foreach (BrightnessRange? r in set.ReadAll())
                {
                    if (r is BrightnessRange range)
                    {
                        found.Add(range);
                    }
                    else
                    {
                        unreadable++;
                    }
                }
                string? error = unreadable > 0
                    ? $"{unreadable} 台显示器读不到亮度（DDC/CI 不应答）"
                    : (found.Count == 0 ? "枚举不到任何物理显示器" : null);
                return new ProbeResult(found, true, error);
            }
        }
        catch (Exception ex)
        {
            return new ProbeResult(Array.Empty<BrightnessRange>(), false, "探测异常: " + ex.Message);
        }
    }

    private static BrightnessCapability DetectCore()
    {
        try
        {
            if (Access.Open() is IPhysicalMonitorSet set)
            {
                using (set)
                {
                    if (set.ReadAll().Any(r => r is { Adjustable: true }))
                    {
                        return BrightnessCapability.DdcCi;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn("DDC/CI 探测异常: " + ex.Message);
        }
        try
        {
            using ManagementObjectSearcher searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            if (searcher.Get().Count > 0)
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

        // 第一轮没成不代表显示器不支持调亮度，多半只是刚唤醒。隔一会儿再试，
        // 并且每轮重新枚举 —— 断连重连后句柄会变，沿用旧句柄只会一路失败。
        DdcFailure failure = DdcFailure.NoMonitor;
        for (int attempt = 1; attempt <= DdcAttempts; attempt++)
        {
            if (TrySetViaDdc(percent, out failure))
            {
                Logger.Info(attempt == 1
                    ? $"DDC/CI 设置亮度 {percent}%"
                    : $"DDC/CI 设置亮度 {percent}%（第 {attempt} 次才成功）");
                return true;
            }
            if (attempt < DdcAttempts)
            {
                WaitRetry();
            }
        }

        // 三轮都没成。必须留痕：以前这里静默，日志里只剩后面那条「WMI 不支持」，
        // 真正的断点（DDC 读不到）一个字都没有，排障时完全看不出原因。
        Logger.Warn($"DDC/CI 设置亮度失败（{percent}%）：{Describe(failure)}");

        if (TrySetViaWmi(percent))
        {
            return true;
        }

        // 两条路都不通：开机时那次探测的结论已经过期了，让下次重新探测。
        InvalidateCapabilityCache();
        return false;
    }

    /// <summary>一轮 DDC/CI 尝试。整个过程在同一个显示器集合上完成。</summary>
    private static bool TrySetViaDdc(int percent, out DdcFailure failure)
    {
        failure = DdcFailure.NoMonitor;
        try
        {
            IPhysicalMonitorSet? set = Access.Open();
            if (set == null)
            {
                return false;
            }
            using (set)
            {
                IReadOnlyList<BrightnessRange?> ranges = set.ReadAll();
                if (ranges.Count == 0)
                {
                    return false;
                }

                bool anyReadable = false;
                bool anyOk = false;
                for (int i = 0; i < ranges.Count; i++)
                {
                    BrightnessRange? r = ranges[i];
                    if (r is not { Adjustable: true } range)
                    {
                        continue;
                    }
                    anyReadable = true;
                    uint target = (uint)Math.Round(range.Min + (range.Max - range.Min) * (percent / 100.0));
                    if (set.TrySet(i, target))
                    {
                        anyOk = true;
                    }
                }

                if (anyOk)
                {
                    return true;
                }
                failure = anyReadable ? DdcFailure.SetRejected : DdcFailure.NotReadable;
                return false;
            }
        }
        catch (Exception ex)
        {
            // 抛异常也算一次失败，交给外层重试；原因带进日志。
            failure = DdcFailure.SetRejected;
            Logger.Warn($"DDC/CI 设置亮度异常: {ex.Message}");
            return false;
        }
    }

    private static string Describe(DdcFailure f) => f switch
    {
        DdcFailure.NoMonitor => "枚举不到显示器",
        DdcFailure.NotReadable => "显示器不应答（可能刚唤醒或已断连）",
        DdcFailure.SetRejected => "显示器拒绝了设置",
        _ => "未知"
    };

    private static void WaitRetry()
    {
        Action? wait = RetryDelayOverrideForTesting;
        if (wait != null)
        {
            wait();
        }
        else
        {
            Thread.Sleep(RetryDelay);
        }
    }

    private static IPhysicalMonitorAccess Access =>
        AccessOverrideForTesting ?? (_win32Access ??= new Win32PhysicalMonitorAccess());

    private static Win32PhysicalMonitorAccess? _win32Access;

    private static bool TrySetViaWmi(int percent)
    {
        Func<int, bool>? wmiOverride = WmiSetOverrideForTesting;
        if (wmiOverride != null)
        {
            return wmiOverride(percent);
        }
        try
        {
            using ManagementObjectSearcher searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
            using ManagementObjectCollection.ManagementObjectEnumerator e = searcher.Get().GetEnumerator();
            if (e.MoveNext())
            {
                ((ManagementObject)e.Current).InvokeMethod("WmiSetBrightness", new object[2] { 1u, (byte)percent });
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
            IPhysicalMonitorSet? set = Access.Open();
            if (set != null)
            {
                using (set)
                {
                    foreach (BrightnessRange? r in set.ReadAll())
                    {
                        if (r is { Adjustable: true } range)
                        {
                            return (int)Math.Round((range.Current - range.Min) * 100.0 / (range.Max - range.Min));
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn("DDC/CI 读取亮度异常: " + ex.Message);
        }
        try
        {
            using ManagementObjectSearcher searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightness");
            foreach (ManagementObject item in searcher.Get())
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
}

/// <summary>真实的硬件访问：dxva2.dll 的物理显示器 API。</summary>
internal sealed class Win32PhysicalMonitorAccess : IPhysicalMonitorAccess
{
    public IPhysicalMonitorSet? Open()
    {
        List<Win32.PhysicalMonitor> monitors = Enumerate();
        return monitors.Count == 0 ? null : new Win32MonitorSet(monitors);
    }

    private static List<Win32.PhysicalMonitor> Enumerate()
    {
        List<Win32.PhysicalMonitor> result = new List<Win32.PhysicalMonitor>();
        Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, delegate (nint hMonitor, nint _, nint _, nint _)
        {
            if (Win32.GetNumberOfPhysicalMonitorsFromHMONITOR(hMonitor, out uint count) && count != 0)
            {
                Win32.PhysicalMonitor[] array = new Win32.PhysicalMonitor[count];
                if (Win32.GetPhysicalMonitorsFromHMONITOR(hMonitor, count, array))
                {
                    result.AddRange(array);
                }
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    /// <summary>持有一批物理显示器句柄，释放时统一 Destroy。</summary>
    private sealed class Win32MonitorSet : IPhysicalMonitorSet
    {
        private readonly List<Win32.PhysicalMonitor> _monitors;
        private bool _disposed;

        public Win32MonitorSet(List<Win32.PhysicalMonitor> monitors)
        {
            _monitors = monitors;
        }

        public IReadOnlyList<BrightnessRange?> ReadAll()
        {
            List<BrightnessRange?> result = new List<BrightnessRange?>();
            foreach (Win32.PhysicalMonitor monitor in _monitors)
            {
                if (Win32.GetMonitorBrightness(monitor.hPhysicalMonitor, out uint min, out uint cur, out uint max))
                {
                    result.Add(new BrightnessRange((int)min, (int)cur, (int)max));
                }
                else
                {
                    // 这台读不到，但仍要占一个位置，序号才对得上后面的 TrySet。
                    result.Add(null);
                }
            }
            return result;
        }

        public bool TrySet(int index, uint value)
        {
            if (index < 0 || index >= _monitors.Count)
            {
                return false;
            }
            return Win32.SetMonitorBrightness(_monitors[index].hPhysicalMonitor, value);
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;
                Win32.DestroyPhysicalMonitors((uint)_monitors.Count, _monitors.ToArray());
            }
        }
    }
}
