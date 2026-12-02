using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 一个只有 90 行的补间动画器：给自绘控件做「值从 A 缓动到 B」用。
///
/// 为什么自己写而不是用 WinForms 的 Timer 逐控件各写一份：
///   1. 全屏只允许一条缓动曲线、三档时长（100/120/140ms），散在各处一定会写成五种；
///   2. 每个动画各开一个 Timer，在 60fps 下就是几十个消息源，低端机上会抖；
///   3. 用时长的毫秒数而不是帧数计时 —— 掉帧时动画该多久还是多久，不会变成慢动作。
///
/// 用法：控件在 OnPaint 里读 <see cref="Get"/>，属性变化时 <see cref="FromTo"/>。
/// 动效只改变绘制，不改变控件矩形，所以绝不会触发重新布局（那才是卡顿的来源）。
///
/// 刻意**不**支持：循环、往返、弹性、缩放。这一版只允许"解释性动效"。
/// </summary>
internal static class Anim
{
    /// <summary>全局唯一的缓动曲线：ease-out cubic。前段快、尾段慢，适合界面反馈。</summary>
    public static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1f - t;
        return 1f - u * u * u;
    }

    /// <summary>三档时长：悬停反馈 / 状态切换 / 大块挪动。</summary>
    public const int Fast = 100;
    public const int Normal = 120;
    public const int Slow = 140;

    private sealed class Track
    {
        public float Value;
        public float From;
        public float To;
        public long StartTicks;
        public int DurationMs;
        public Action<float>? Apply;
        public Action? Done;
        public bool Running;
    }

    private static readonly Dictionary<(Control Owner, string Key), Track> Tracks = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    private static Timer? _ticker;
    private static bool? _systemAllowsMotion;

    /// <summary>
    /// 系统是否允许动效。
    ///
    /// 读的是「设置 → 辅助功能 → 视觉效果 → 动画效果」。关掉它的用户
    /// （晕动症、远程桌面、老机器）不该被我们的淡入和滑块运动打扰：
    /// 此时所有补间直接跳到终值，功能一点不少，只是没有过程。
    /// </summary>
    /// <summary>仅测试用：强制"系统允许动效"，避免远程桌面/关闭动画的机器上自检误报。</summary>
    internal static bool? MotionOverrideForTesting;

    public static bool SystemAllowsMotion
    {
        get
        {
            if (MotionOverrideForTesting.HasValue)
            {
                return MotionOverrideForTesting.Value;
            }
            if (_systemAllowsMotion.HasValue)
            {
                return _systemAllowsMotion.Value;
            }
            try
            {
                _systemAllowsMotion = ThemeSwitcher.Native.Win32.ClientAreaAnimationEnabled()
                                      && SystemInformation.UIEffectsEnabled;
            }
            catch
            {
                // 读不到就当允许：宁可动画正常，也不要因为一次 API 失败而永久关掉。
                _systemAllowsMotion = true;
            }
            return _systemAllowsMotion.Value;
        }
    }

    private static Timer Ticker
    {
        get
        {
            if (_ticker == null)
            {
                _ticker = new Timer { Interval = 16 };
                _ticker.Tick += (_, _) => Step();
            }
            return _ticker;
        }
    }

    /// <summary>仅测试用：当前还挂着的轨道数（正常应在动画结束后归零）。</summary>
    internal static int TrackCountForTesting => Tracks.Count;

    /// <summary>仅测试用：计时器是否还在跑。</summary>
    internal static bool IsTickingForTesting => _ticker?.Enabled ?? false;

    /// <summary>
    /// 让"系统是否允许动效"的缓存失效。
    /// 用户在辅助功能里改完设置后，窗口收到 WM_SETTINGCHANGE，由窗体调用这里 ——
    /// 否则要重启程序才生效，对晕动症用户等于"关不掉"。
    /// </summary>
    public static void InvalidateMotionCache() => _systemAllowsMotion = null;

    /// <summary>
    /// 丢掉某个键上的动画。
    ///
    /// 用在"模型被外部直接改写"的场合：比如配置重新加载了时段，
    /// 若还留着上一轮的缓动轨道，画面会先把值拉回旧目标再跳回来。
    /// </summary>
    public static void Cancel(Control owner, string key)
    {
        if (Tracks.Remove((owner, key)) && !owner.IsDisposed)
        {
            owner.Invalidate();
        }
    }

    /// <summary>读当前动画值；没在动就返回 fallback（调用方传自己的真实值）。</summary>
    public static float Get(Control owner, string key, float fallback)
    {
        return Tracks.TryGetValue((owner, key), out Track? t) && t.Running ? t.Value : fallback;
    }

    /// <summary>从 from 缓动到 to。重复调用会以当前显示值作为新起点，动画不会跳。</summary>
    public static void FromTo(
        Control owner,
        string key,
        float from,
        float to,
        int durationMs = Normal,
        Action<float>? apply = null,
        Action? done = null)
    {
        if (owner.IsDisposed)
        {
            return;
        }

        if (Math.Abs(to - from) < 0.001f || !SystemAllowsMotion)
        {
            // 值没变，或系统关了动画效果：不要白开一条轨道，直接落到终值。
            // 必须**删除**已在跑的轨道，而不是只标记 Running=false：
            // 键是 (Control, string) 强引用，留着就是泄漏（同 Step 里的处理）。
            Tracks.Remove((owner, key));
            apply?.Invoke(to);
            done?.Invoke();
            owner.Invalidate();
            return;
        }

        var track = new Track
        {
            Value = from,
            From = from,
            To = to,
            StartTicks = Clock.ElapsedMilliseconds,
            DurationMs = Math.Max(1, durationMs),
            Apply = apply,
            Done = done,
            Running = true
        };
        Tracks[(owner, key)] = track;

        if (!Ticker.Enabled)
        {
            Ticker.Start();
        }
    }

    private static void Step()
    {
        if (Tracks.Count == 0)
        {
            Ticker.Stop();
            return;
        }

        long now = Clock.ElapsedMilliseconds;

        // 先取快照再遍历：Apply 回调里有可能再次调用 Anim（比如动画结束时触发重排），
        // 直接在字典上 foreach 会抛 InvalidOperationException。
        var keys = new List<(Control Owner, string Key)>(Tracks.Keys);
        List<(Control Owner, string Key)>? finished = null;

        foreach ((Control Owner, string Key) key in keys)
        {
            if (!Tracks.TryGetValue(key, out Track? t) || !t.Running)
            {
                continue;
            }

            Control owner = key.Owner;
            if (owner.IsDisposed)
            {
                (finished ??= new()).Add(key);
                continue;
            }

            float raw = (now - t.StartTicks) / (float)t.DurationMs;
            float eased = EaseOut(raw);
            t.Value = t.From + (t.To - t.From) * eased;

            if (raw >= 1f)
            {
                t.Value = t.To;
                t.Running = false;
                (finished ??= new()).Add(key);
            }

            // 有 Apply 的（如窗口透明度）由调用方自己负责画面；没有的重绘控件即可。
            if (t.Apply != null)
            {
                t.Apply(t.Value);
            }
            else
            {
                owner.Invalidate();
            }
        }

        if (finished != null)
        {
            foreach ((Control Owner, string Key) key in finished)
            {
                if (!Tracks.TryGetValue(key, out Track? track))
                {
                    continue;
                }

                // 必须真的删掉：字典的键是 (Control, string)，强引用。
                // 只把 key 记进 finished 不删除有两个后果 ——
                // 静态字典永久攥住已销毁的控件；Running 仍为 true，
                // AnyRunning() 永远为真，16ms 的计时器再也不停（实测确认过）。
                track.Running = false;
                Tracks.Remove(key);
                track.Done?.Invoke();
            }
        }

        // 轨道本身保留（记住最终值），只停表；下一条动画还会用到这张表。
        if (!AnyRunning())
        {
            Ticker.Stop();
        }
    }

    private static bool AnyRunning()
    {
        foreach (Track t in Tracks.Values)
        {
            if (t.Running)
            {
                return true;
            }
        }
        return false;
    }
}
