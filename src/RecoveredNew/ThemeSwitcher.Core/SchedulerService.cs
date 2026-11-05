using System;
using System.Threading;
using System.Windows.Forms;
using ThemeSwitcher.Models;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Core;

/// <summary>
/// 按时间校正主题。
///
/// 关键原则：定时器只是“提醒检查”，真正需要哪个主题永远由当前时间决定。
/// 即使电脑睡眠错过了某个时间点，醒来后也能通过唤醒消息或周期检查恢复。
/// </summary>
public sealed class SchedulerService : IDisposable
{
    private sealed class PowerBroadcastWindow : NativeWindow
    {
        private readonly SchedulerService _owner;

        public PowerBroadcastWindow(SchedulerService owner)
        {
            _owner = owner;
            // 必须在 UI 线程创建，才能进入 WinForms 的消息循环。
            CreateHandle(new CreateParams());
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.Win32.WM_POWERBROADCAST)
            {
                int powerEvent = m.WParam.ToInt32();
                if (powerEvent == Native.Win32.PBT_APMRESUMESUSPEND ||
                    powerEvent == Native.Win32.PBT_APMRESUMEAUTOMATIC)
                {
                    _owner.OnSystemResume();
                }
            }
            base.WndProc(ref m);
        }
    }

    private static readonly TimeSpan CheckPeriod = TimeSpan.FromSeconds(30);
    private readonly Config _config;
    private readonly object _sync = new();
    private System.Threading.Timer? _timer;
    private System.Threading.Timer? _wakeRetryTimer;
    private PowerBroadcastWindow? _powerWindow;
    private bool _disposed;

    public SchedulerService(Config config)
    {
        _config = config;
    }

    // 必须在创建托盘图标之后的 UI 线程调用，唤醒窗口才能收到消息。
    public void Start()
    {
        if (_disposed)
        {
            return;
        }
        if (!_config.AutoSwitchEnabled)
        {
            Logger.Info("自动切换已禁用，调度器不启动。");
            return;
        }

        EnsurePowerWindow();
        CheckNow("启动校正");
        lock (_sync)
        {
            if (_timer == null)
            {
                // 固定周期检查是兜底。它不依赖某次长延时定时器能否跨越睡眠。
                _timer = new System.Threading.Timer(_ => CheckNow("周期校正"), null,
                    CheckPeriod, CheckPeriod);
            }
        }
        Logger.Info("调度器已启动（唤醒校正 + 每 30 秒周期校正）。");
    }

    public void Stop()
    {
        lock (_sync)
        {
            _timer?.Dispose();
            _timer = null;
            _wakeRetryTimer?.Dispose();
            _wakeRetryTimer = null;
        }
    }

    public void OnConfigChanged()
    {
        Stop();
        Start();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        Stop();
        _powerWindow?.DestroyHandle();
        _powerWindow = null;
    }

    private void EnsurePowerWindow()
    {
        if (_powerWindow == null)
        {
            _powerWindow = new PowerBroadcastWindow(this);
        }
    }

    private void OnSystemResume()
    {
        Logger.Info("检测到系统从睡眠唤醒，立即校正主题。");
        // 唤醒时显示器、主题服务可能还没准备好。先检查一次，再延迟重试。
        CheckNow("唤醒校正");
        lock (_sync)
        {
            _wakeRetryTimer?.Dispose();
            _wakeRetryTimer = new System.Threading.Timer(_ => CheckNow("唤醒后复核"), null,
                TimeSpan.FromSeconds(10), Timeout.InfiniteTimeSpan);
        }
    }

    private void CheckNow(string reason)
    {
        if (_disposed || !_config.AutoSwitchEnabled)
        {
            return;
        }

        // Timer 回调在线程池运行。串行化检查，避免旧回调与新回调同时操作。
        lock (_sync)
        {
            if (_disposed || !_config.AutoSwitchEnabled)
            {
                return;
            }
            try
            {
                DateTime now = DateTime.Now;

                // 在配置门上完成「读配置 → 算目标」这一整段。
                //
                // 单独读一个 int 是原子的，但 LightStartMinutes 与
                // LightEndMinutes 是一对：UI 线程拖弧线时两个字段会被依次改写，
                // 不加锁就可能读到「新起点 + 旧终点」这种从未存在过的组合，
                // 进而算出错误的主题。锁定整段读，保证看到的是自洽快照。
                AppTheme target;
                lock (ConfigStore.Gate)
                {
                    target = ResolveTarget(_config, now);
                }

                // 用 IsThemeApplied 而不是 GetCurrentTheme：
                // 写入时同时改 AppsUseLightTheme 和 SystemUsesLightTheme，
                // 判断就必须同时看这两个值。只看 App 主题的话，一旦出现
                // 「App=深色、System=浅色」这种不一致，调度器会认为
                // 已经到位而永远不再纠正，界面与开始菜单长期打架且不自愈。
                if (!ThemeService.IsThemeApplied(target))
                {
                    Logger.Info($"{reason}: -> {target}（当前 {now:HH:mm}）");
                    ThemeService.ApplyTheme(target, _config);
                }
            }
            catch (Exception ex)
            {
                Logger.Error($"{reason}异常: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// 给定时刻与配置，应当处于哪个主题。
    ///
    /// 这是整个调度的**唯一决策点**，故意做成不依赖任何实例状态的纯函数：
    ///
    ///   - 不看「上次成功切到了什么」；
    ///   - 不看「定时器上次在什么时候触发」；
    ///   - 不看「这次是启动、唤醒还是周期检查」。
    ///
    /// 因此无论错过多少个切换点、睡多久、唤醒通知有没有收到，
    /// 下一次调用都只可能得出「按当前时间应当是什么」这个答案。
    /// 这正是方案要求的「定时器只发信号，状态机按当前时间决定目标」。
    ///
    /// 抽成纯函数的另一个理由：它让「跨天/跨切换点/长睡眠」这些场景
    /// 可以被直接断言，而不必真的让电脑睡眠（安全边界明确禁止）。
    /// </summary>
    public static AppTheme ResolveTarget(Config config, DateTime now) =>
        config.GetThemeAt(now.Hour * 60 + now.Minute);
}
