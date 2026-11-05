using System.Text.Json.Serialization;

namespace ThemeSwitcher.Models;

/// <summary>主题模式。区别于“此刻实际是什么主题”，后者由 <see cref="Core.ThemeService"/> 读注册表得出。</summary>
public enum ThemeMode
{
    /// <summary>固定浅色，不随时间变化。</summary>
    Light = 0,

    /// <summary>按浅色时段自动切换。</summary>
    Auto = 1,

    /// <summary>固定深色。</summary>
    Dark = 2
}

public class Config
{
    // ---------------- 时段 ----------------

    /// <summary>浅色时段的开始时刻（当天第几分钟）。默认 08:00。</summary>
    public int LightStartMinutes { get; set; } = 480;

    /// <summary>浅色时段的结束时刻（当天第几分钟）。默认 18:00。</summary>
    public int LightEndMinutes { get; set; } = 1080;

    // ---------------- 模式 ----------------

    /// <summary>主题模式：浅色 / 自动 / 深色。</summary>
    public ThemeMode Mode
    {
        get => _mode;
        set
        {
            _mode = value;
            // 记录「配置文件里确实写了 mode」。
            // 用于决定旧字段 autoSwitchEnabled 还能不能覆盖它。
            ModeWasExplicit = true;
        }
    }

    private ThemeMode _mode = ThemeMode.Auto;

    /// <summary>
    /// 反序列化时是否真的见到过 <c>mode</c> 字段。
    ///
    /// 有这个标记才能实现「新字段优先」：配置文件里两个字段同时存在时，
    /// 必须让 mode 说了算，而不是取决于 JSON 里字段的先后顺序
    /// （System.Text.Json 按出现顺序赋值，顺序不同结论就不同）。
    /// </summary>
    [JsonIgnore]
    public bool ModeWasExplicit { get; private set; }

    /// <summary>
    /// 兼容旧配置的**写入端**视图：旧版只有「是否自动」这一个开关。
    ///
    /// 保留它，是为了让 v1.1 的 config.json（只有 autoSwitchEnabled 字段）
    /// 能被直接读进来，用户不用重新设置。
    ///
    /// 但**不能把它写回磁盘**：
    ///   1. 它是派生值，写出去会和 Mode 形成两个事实来源；
    ///   2. 反序列化时它的 setter 会改 Mode，导致「旧字段」悄悄覆盖新字段。
    ///
    /// 所以标记 [JsonIgnore]：读旧配置时由 LegacyAutoSwitchEnabled 承接，
    /// 写新配置时只有 Mode。这样旧配置仍能迁移，新配置只有一个真相。
    /// </summary>
    [JsonIgnore]
    public bool AutoSwitchEnabled
    {
        get => Mode == ThemeMode.Auto;
        set
        {
            if (value)
            {
                Mode = ThemeMode.Auto;
            }
            else if (Mode == ThemeMode.Auto)
            {
                // 从“自动”关掉时落到深色，与旧版的默认行为一致。
                Mode = ThemeMode.Dark;
            }
        }
    }

    /// <summary>
    /// 只用于反序列化的旧字段入口：接住 v1.1 的 <c>autoSwitchEnabled</c>。
    ///
    /// 与 <see cref="AutoSwitchEnabled"/> 的区别：这个属性**只在读**时生效，
    /// 序列化时不会写出（getter 返回 null 且带 JsonIgnore 条件）。
    /// 用「仅 set 可见」的写法让 System.Text.Json 能赋值、但不参与写出。
    /// </summary>
    [JsonPropertyName("autoSwitchEnabled")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? LegacyAutoSwitchEnabled
    {
        get => null;   // 永不写出
        set
        {
            // 新字段优先：配置里已经有 mode 时，旧字段不得再改它。
            // 否则「两个字段同时存在」的结果会取决于 JSON 里的字段顺序，
            // 同一个文件改个顺序就换了主题模式，属于不可接受的歧义。
            if (value.HasValue && !ModeWasExplicit)
            {
                AutoSwitchEnabled = value.Value;
            }
        }
    }

    // ---------------- 亮度 ----------------

    /// <summary>切换主题时是否联动调节亮度。</summary>
    public bool LinkBrightnessToTheme { get; set; }

    /// <summary>深色模式下的目标亮度，由用户拖动亮度条时自动记录。</summary>
    public int DarkBrightness { get; set; } = 60;

    /// <summary>浅色模式下的目标亮度，由用户拖动亮度条时自动记录。</summary>
    public int LightBrightness { get; set; } = 100;

    // ---------------- 启动 ----------------

    /// <summary>开机自启动（实际状态以注册表为准，这里是缓存值）。</summary>
    public bool StartWithWindows { get; set; } = true;

    // ---------------- 查询 ----------------

    /// <summary>
    /// 给定当天的分钟数，返回此刻应处在哪个主题。
    ///
    /// 注意：固定浅色 / 固定深色模式下不看时段；只有自动模式才按 <see cref="LightStartMinutes"/>
    /// 到 <see cref="LightEndMinutes"/> 判断。夜里跨零点的时段（如 22:00–06:00）不支持，
    /// 因为界面上的弧线也是按“开始 &lt; 结束”画的。
    /// </summary>
    public AppTheme GetThemeAt(int minutesOfDay)
    {
        switch (Mode)
        {
            case ThemeMode.Light:
                return AppTheme.Light;
            case ThemeMode.Dark:
                return AppTheme.Dark;
            default:
                if (minutesOfDay < LightStartMinutes || minutesOfDay >= LightEndMinutes)
                {
                    return AppTheme.Dark;
                }
                return AppTheme.Light;
        }
    }

    /// <summary>
    /// 某个主题下应该用的亮度值。
    /// 用户在深色主题下把亮度拖到 60%，这一步就是“记住深色=60%”；
    /// 下次切回深色时从这里取回。
    /// </summary>
    public int GetBrightnessFor(AppTheme theme) =>
        theme == AppTheme.Dark ? DarkBrightness : LightBrightness;

    /// <summary>
    /// 记录用户在某个主题下调到的亮度。
    /// 只在手动拖动亮度条时调用，避免自动联动时把自己写回去造成死循环。
    /// </summary>
    public void RememberBrightness(AppTheme theme, int percent)
    {
        int v = percent < 0 ? 0 : (percent > 100 ? 100 : percent);
        if (theme == AppTheme.Dark)
        {
            DarkBrightness = v;
        }
        else
        {
            LightBrightness = v;
        }
    }

    /// <summary>把时段规整到合法范围：至少 1 小时，且不跨零点。</summary>
    public void NormalizeRange()
    {
        LightStartMinutes = Clamp(LightStartMinutes, 0, 1380);
        LightEndMinutes = Clamp(LightEndMinutes, 60, 1440);
        if (LightEndMinutes <= LightStartMinutes)
        {
            LightStartMinutes = 480;
            LightEndMinutes = 1080;
        }
    }

    private static int Clamp(int v, int lo, int hi) =>
        v < lo ? lo : (v > hi ? hi : v);
}
