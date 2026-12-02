using System.Drawing;

namespace ThemeSwitcher.UI;

/// <summary>
/// 设计变量：深浅两套颜色、字号、圆角，全部集中在这里。
///
/// 这一版按 unslop 审计重排过，规则只有三条：
///   1. **表面用中性色阶**（带一点冷蓝，贴合 Windows 11 的观感），文字只分三档
///      （Text / Text2 / TextMuted）；
///   2. **一个交互色**：Accent 只画图形（开关、滑条、焦点环），需要小字强调时用
///      AccentText（浅色下更深，保证 4.5:1）；
///   3. **暖色只属于"白天那一段"**：弧线的光带与它的两个端头。暖色从不表示交互。
///
/// 另外：菜单和面板过去各有一套颜色（ThemePalette 是纯灰 + 系统 accent，
/// 这里是蓝灰 + 固定蓝），同一个程序里两副面孔。现在只有这一套。
///
/// 尺寸常量都是 **96 DPI 的设计像素**，运行时统一过 <see cref="UiScale.S(int)"/>。
/// </summary>
public sealed class ThemeTokens
{
    // ---- 表面 ----
    public Color Bg { get; init; }
    public Color Surface { get; init; }
    public Color Surface2 { get; init; }
    public Color SurfaceHover { get; init; }
    public Color SurfaceSunk { get; init; }

    // ---- 描边 ----
    public Color Line { get; init; }
    public Color LineStrong { get; init; }

    // ---- 文字（三档，不再多） ----
    public Color Text { get; init; }
    public Color Text2 { get; init; }
    public Color TextMuted { get; init; }

    // ---- 强调色：只做图形 ----
    public Color Accent { get; init; }
    public Color AccentHover { get; init; }
    public Color AccentInk { get; init; }
    /// <summary>强调色当文字用时的版本（浅色下比 Accent 深，满足 4.5:1）。</summary>
    public Color AccentText { get; init; }
    public Color AccentSoft { get; init; }
    public Color AccentLine { get; init; }

    // ---- 暖色：只表示浅色时段 ----
    public Color Warm { get; init; }
    public Color WarmHover { get; init; }
    public Color WarmStrong { get; init; }
    public Color WarmSoft { get; init; }
    public Color WarmLine { get; init; }

    // ---- 弧线 ----
    public Color ArcTrack { get; init; }

    // ---- 分段控件 ----
    /// <summary>外层凹槽。</summary>
    public Color SegGroove { get; init; }
    public Color SegSelectedBg { get; init; }
    public Color SegSelectedLine { get; init; }
    /// <summary>选中块底部的一条淡影：浅色主题里白块压在浅槽上，只靠阴影才"浮"得起来。</summary>
    public Color SegSelectedShadow { get; init; }
    public Color SegSelectedFg { get; init; }
    public Color SegHover { get; init; }

    // ---- 滑条 / 开关 ----
    public Color Track { get; init; }
    public Color SwitchOff { get; init; }
    public Color SwitchKnob { get; init; }
    public Color SwitchOnKnob { get; init; }

    public bool IsDark { get; init; }

    // ---- 尺寸（96 DPI 设计像素） ----
    public const int PanelWidth = 372;
    public const int PadX = 20;
    public const int RadiusWindow = 14;
    public const int RadiusControl = 8;
    public const int RadiusSegOuter = 10;
    public const int RadiusChip = 6;

    public const int FontXl = 32;
    public const int FontLg = 20;
    public const int FontSm = 14;
    public const int FontXs = 12;

    private static readonly FontFamily? UiFamily = ResolveFamily("Segoe UI Variable Text", "Segoe UI");
    /// <summary>大号数字专用的显示光学尺寸：同样字号下比 Text 更利落。</summary>
    private static readonly FontFamily? NumFamily = ResolveFamily("Segoe UI Variable Display", "Segoe UI");

    /// <summary>深色：Windows 11 蓝灰 + 亮天蓝。</summary>
    public static ThemeTokens Dark { get; } = new ThemeTokens
    {
        IsDark = true,

        Bg = Rgb(0x21, 0x24, 0x2B),
        Surface = Rgb(0x27, 0x2A, 0x32),
        Surface2 = Rgb(0x2E, 0x31, 0x3A),
        SurfaceHover = Rgba(255, 255, 255, 15),
        SurfaceSunk = Rgba(0, 0, 0, 72),

        Line = Rgba(255, 255, 255, 23),
        LineStrong = Rgba(255, 255, 255, 41),

        Text = Rgb(0xF2, 0xF4, 0xF7),
        Text2 = Rgb(0xC3, 0xCA, 0xD4),
        TextMuted = Rgb(0x9A, 0xA3, 0xB0),

        Accent = Rgb(0x60, 0xCD, 0xFF),
        AccentHover = Rgb(0x8B, 0xDC, 0xFF),
        AccentInk = Rgb(0x04, 0x21, 0x2E),
        AccentText = Rgb(0x60, 0xCD, 0xFF),
        AccentSoft = Rgba(0x60, 0xCD, 0xFF, 40),
        AccentLine = Rgba(0x60, 0xCD, 0xFF, 92),

        Warm = Rgb(0xF0, 0xB4, 0x3C),
        WarmHover = Rgb(0xF7, 0xC7, 0x66),
        WarmStrong = Rgb(0xF0, 0xB4, 0x3C),
        WarmSoft = Rgba(0xF0, 0xB4, 0x3C, 40),
        WarmLine = Rgba(0xF0, 0xB4, 0x3C, 92),

        ArcTrack = Rgba(255, 255, 255, 38),

        SegGroove = Rgba(0, 0, 0, 56),
        SegSelectedBg = Rgba(255, 255, 255, 34),
        SegSelectedLine = Rgba(255, 255, 255, 48),
        SegSelectedShadow = Rgba(0, 0, 0, 70),
        SegSelectedFg = Rgb(0xFF, 0xFF, 0xFF),
        SegHover = Rgba(255, 255, 255, 14),

        Track = Rgb(0x5A, 0x61, 0x70),
        SwitchOff = Rgb(0x5A, 0x60, 0x70),
        SwitchKnob = Rgb(0xE9, 0xED, 0xF1),
        SwitchOnKnob = Rgb(0x04, 0x21, 0x2E)
    };

    /// <summary>浅色：同一副骨架重新定色，不是把深色反相。</summary>
    public static ThemeTokens Light { get; } = new ThemeTokens
    {
        IsDark = false,

        Bg = Rgb(0xEC, 0xED, 0xF1),
        Surface = Rgb(0xFB, 0xFB, 0xFD),
        Surface2 = Rgb(0xF2, 0xF4, 0xF7),
        SurfaceHover = Rgba(0, 0, 0, 13),
        SurfaceSunk = Rgba(0, 0, 0, 20),

        Line = Rgba(20, 26, 36, 26),
        LineStrong = Rgba(20, 26, 36, 38),

        Text = Rgb(0x1B, 0x1E, 0x23),
        Text2 = Rgb(0x41, 0x47, 0x51),
        TextMuted = Rgb(0x5C, 0x61, 0x69),

        Accent = Rgb(0x00, 0x78, 0xD4),
        AccentHover = Rgb(0x0A, 0x86, 0xE8),
        AccentInk = Rgb(0xFF, 0xFF, 0xFF),
        AccentText = Rgb(0x00, 0x5A, 0x9E),
        AccentSoft = Rgba(0x00, 0x78, 0xD4, 30),
        AccentLine = Rgba(0x00, 0x78, 0xD4, 66),

        Warm = Rgb(0xC2, 0x71, 0x0C),
        WarmHover = Rgb(0xA3, 0x5F, 0x08),
        WarmStrong = Rgb(0x8A, 0x50, 0x00),
        WarmSoft = Rgba(0xC2, 0x71, 0x0C, 34),
        WarmLine = Rgba(0xC2, 0x71, 0x0C, 77),

        ArcTrack = Rgba(20, 26, 36, 40),

        SegGroove = Rgba(0, 0, 0, 34),
        SegSelectedBg = Rgb(0xFF, 0xFF, 0xFF),
        SegSelectedLine = Rgba(20, 26, 36, 40),
        SegSelectedShadow = Rgba(20, 26, 36, 30),
        SegSelectedFg = Rgb(0x1B, 0x1E, 0x23),
        SegHover = Rgba(0, 0, 0, 16),

        Track = Rgb(0xC4, 0xCB, 0xD6),
        SwitchOff = Rgb(0xB9, 0xC0, 0xCB),
        SwitchKnob = Rgb(0xFF, 0xFF, 0xFF),
        SwitchOnKnob = Rgb(0xFF, 0xFF, 0xFF)
    };

    public static ThemeTokens For(bool dark) => dark ? Dark : Light;

    // ---- 字体：一次建好，全局复用，避免每帧新建导致句柄泄漏 ----
    // 层级靠字号和颜色，不靠字重：只有 12px 的小字（徽章、开关标题）用粗体，
    // 大号数字用 Regular —— 32px 的 Regular 比 32px 的 Bold 更容易读，也更安静。
    public Font FontXlPt { get; } = Make(NumFamily, FontXl, FontStyle.Regular);
    public Font FontLgPt { get; } = Make(NumFamily, FontLg, FontStyle.Regular);
    public Font FontSmPt { get; } = Make(UiFamily, FontSm, FontStyle.Regular);
    public Font FontXsPt { get; } = Make(UiFamily, FontXs, FontStyle.Regular);
    public Font FontXsBoldPt { get; } = Make(UiFamily, FontXs, FontStyle.Bold);

    private static Font Make(FontFamily? family, int pixelSize, FontStyle style)
    {
        // 用像素尺寸对齐设计稿：GDI+ 的 emSize 是磅，换算成像素要乘 96/72。
        // 注意这里给的是 pt，所以**字号本身**会跟着 DPI 自动缩放（这是我们要的），
        // 几何尺寸则靠 UiScale 同步 —— 两边都动，比例才不变。
        float em = pixelSize * 72f / 96f;
        try
        {
            return new Font(family ?? FontFamily.GenericSansSerif, em, style, GraphicsUnit.Point);
        }
        catch
        {
            return new Font("Segoe UI", em, style, GraphicsUnit.Point);
        }
    }

    private static FontFamily? ResolveFamily(params string[] candidates)
    {
        foreach (string name in candidates)
        {
            try
            {
                var f = new FontFamily(name);
                if (string.Equals(f.Name, name, System.StringComparison.OrdinalIgnoreCase))
                {
                    return f;
                }
                f.Dispose();
            }
            catch
            {
                // 该字体不存在，试下一个。
            }
        }
        return null;
    }

    /// <summary>
    /// 把带透明度的颜色压到一个实色背景上，得到不透明结果。
    ///
    /// 用途：托盘右键菜单是 Win32 自绘，给它的颜色必须是实色 ——
    /// 半透明色在那里会被当成纯色或直接画错。
    /// </summary>
    public static Color Over(Color foreground, Color background)
    {
        if (foreground.A >= 255)
        {
            return foreground;
        }
        float a = foreground.A / 255f;
        return Color.FromArgb(
            255,
            (int)System.Math.Round(foreground.R * a + background.R * (1 - a)),
            (int)System.Math.Round(foreground.G * a + background.G * (1 - a)),
            (int)System.Math.Round(foreground.B * a + background.B * (1 - a)));
    }

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(255, r, g, b);

    private static Color Rgba(int r, int g, int b, int a) => Color.FromArgb(a, r, g, b);
}
