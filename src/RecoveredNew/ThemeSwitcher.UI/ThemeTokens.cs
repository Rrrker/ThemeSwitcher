using System.Drawing;

namespace ThemeSwitcher.UI;

/// <summary>
/// 设计变量：深色 / 浅色两套配色。
///
/// 这一版把颜色按“角色”而不是“色相”定义，和 mockups/tokens.css 一一对应：
/// 改这里的值，浮层和所有自绘控件一起变。
///
/// 关键原则（来自设计稿）：
///   1. 强调色 = 一切“可交互”的东西（现在时刻、滑条、开关、选中态）；
///   2. 暖色 = 只表示“浅色时段”，不参与交互，两者永不混用，避免误读；
///   3. 深色下强调色要亮、浅色下要深，保证对背景对比度 ≥ 4.5:1。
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

    // ---- 文字 ----
    public Color Text { get; init; }
    public Color Text2 { get; init; }
    public Color TextMuted { get; init; }

    // ---- 强调色（可交互） ----
    public Color Accent { get; init; }
    public Color AccentHover { get; init; }
    public Color AccentInk { get; init; }
    /// <summary>小字号用，浅色主题下比 Accent 更深，保证对比度。</summary>
    public Color AccentStrong { get; init; }
    public Color AccentSoft { get; init; }
    public Color AccentLine { get; init; }

    // ---- 暖色（只表示浅色时段） ----
    public Color Warm { get; init; }
    public Color WarmHover { get; init; }
    public Color WarmStrong { get; init; }
    public Color WarmSoft { get; init; }
    public Color WarmLine { get; init; }

    // ---- 弧线与控件 ----
    public Color ArcTrack { get; init; }
    public Color ArcTick { get; init; }
    public Color SegActiveBg { get; init; }
    public Color SegActiveFg { get; init; }
    public Color Track { get; init; }
    public Color SwitchOff { get; init; }
    public Color SwitchKnob { get; init; }
    public Color SwitchOnKnob { get; init; }

    public bool IsDark { get; init; }

    // ---- 尺寸（两套主题共用，不随明暗变化） ----
    public const int PanelWidth = 372;
    public const int RadiusWindow = 14;
    public const int RadiusControl = 8;
    public const int RadiusChip = 6;

    public const int FontXl = 40;
    public const int FontLg = 20;
    public const int FontMd = 16;
    public const int FontSm = 14;
    public const int FontXs = 12;

    private static readonly FontFamily? UiFamily = ResolveFamily("Segoe UI Variable Text", "Segoe UI");
    private static readonly FontFamily? NumFamily = ResolveFamily("Segoe UI Variable Display", "Segoe UI");

    /// <summary>深色：Windows 11 语言 + 亮天蓝强调色。</summary>
    public static ThemeTokens Dark { get; } = new ThemeTokens
    {
        IsDark = true,

        Bg = Rgb(0x21, 0x24, 0x2B),
        Surface = Rgb(0x27, 0x2A, 0x32),
        Surface2 = Rgb(0x2E, 0x31, 0x3A),
        SurfaceHover = Rgba(255, 255, 255, 15),
        SurfaceSunk = Rgba(0, 0, 0, 66),

        Line = Rgba(255, 255, 255, 23),
        LineStrong = Rgba(255, 255, 255, 41),

        Text = Rgb(0xF2, 0xF4, 0xF7),
        Text2 = Rgb(0xC3, 0xCA, 0xD4),
        TextMuted = Rgb(0x9A, 0xA3, 0xB0),

        Accent = Rgb(0x60, 0xCD, 0xFF),
        AccentHover = Rgb(0x8B, 0xDC, 0xFF),
        AccentInk = Rgb(0x04, 0x21, 0x2E),
        AccentStrong = Rgb(0x60, 0xCD, 0xFF),
        AccentSoft = Rgba(0x60, 0xCD, 0xFF, 36),
        AccentLine = Rgba(0x60, 0xCD, 0xFF, 92),

        Warm = Rgb(0xF0, 0xB4, 0x3C),
        WarmHover = Rgb(0xF7, 0xC7, 0x66),
        WarmStrong = Rgb(0xF0, 0xB4, 0x3C),
        WarmSoft = Rgba(0xF0, 0xB4, 0x3C, 36),
        WarmLine = Rgba(0xF0, 0xB4, 0x3C, 77),

        ArcTrack = Rgba(255, 255, 255, 33),
        ArcTick = Rgba(255, 255, 255, 56),
        SegActiveBg = Rgba(255, 255, 255, 38),
        SegActiveFg = Color.White,
        Track = Rgb(0x4D, 0x53, 0x5F),
        SwitchOff = Rgb(0x4B, 0x51, 0x5D),
        SwitchKnob = Rgb(0xE9, 0xED, 0xF1),
        SwitchOnKnob = Rgb(0x04, 0x21, 0x2E)
    };

    /// <summary>浅色：同样的骨架，但颜色全部重新定过，不是简单反转。</summary>
    public static ThemeTokens Light { get; } = new ThemeTokens
    {
        IsDark = false,

        Bg = Rgb(0xEC, 0xED, 0xF1),
        Surface = Rgb(0xFB, 0xFB, 0xFD),
        Surface2 = Rgb(0xF2, 0xF4, 0xF7),
        SurfaceHover = Rgba(0, 0, 0, 13),
        SurfaceSunk = Rgba(0, 0, 0, 14),

        Line = Rgba(20, 26, 36, 26),
        LineStrong = Rgba(20, 26, 36, 38),

        Text = Rgb(0x1B, 0x1E, 0x23),
        Text2 = Rgb(0x41, 0x47, 0x51),
        TextMuted = Rgb(0x5C, 0x61, 0x69),

        Accent = Rgb(0x00, 0x78, 0xD4),
        AccentHover = Rgb(0x0A, 0x86, 0xE8),
        AccentInk = Color.White,
        AccentStrong = Rgb(0x00, 0x5A, 0x9E),
        AccentSoft = Rgba(0x00, 0x78, 0xD4, 26),
        AccentLine = Rgba(0x00, 0x78, 0xD4, 66),

        Warm = Rgb(0xC2, 0x71, 0x0C),
        WarmHover = Rgb(0xA3, 0x5F, 0x08),
        WarmStrong = Rgb(0x8A, 0x50, 0x00),
        WarmSoft = Rgba(0xC2, 0x71, 0x0C, 31),
        WarmLine = Rgba(0xC2, 0x71, 0x0C, 71),

        ArcTrack = Rgba(20, 26, 36, 33),
        ArcTick = Rgba(20, 26, 36, 56),
        SegActiveBg = Color.White,
        SegActiveFg = Rgb(0x1B, 0x1E, 0x23),
        Track = Rgb(0xD6, 0xDB, 0xE3),
        SwitchOff = Rgb(0xC3, 0xC9, 0xD2),
        SwitchKnob = Color.White,
        SwitchOnKnob = Color.White
    };

    public static ThemeTokens For(bool dark) => dark ? Dark : Light;

    // ---- 字体：一次建好，全局复用，避免每帧新建导致句柄泄漏 ----
    public Font FontXlPt { get; } = Make(UiFamily, FontXl, FontStyle.Bold, semiBold: true);
    public Font FontLgPt { get; } = Make(UiFamily, FontLg, FontStyle.Regular, semiBold: true);
    public Font FontMdPt { get; } = Make(UiFamily, FontMd, FontStyle.Bold);
    public Font FontSmPt { get; } = Make(UiFamily, FontSm, FontStyle.Regular);
    public Font FontSmBoldPt { get; } = Make(UiFamily, FontSm, FontStyle.Bold);
    public Font FontXsPt { get; } = Make(UiFamily, FontXs, FontStyle.Regular);
    public Font FontXsBoldPt { get; } = Make(UiFamily, FontXs, FontStyle.Bold);

    private static Font Make(FontFamily? family, int pixelSize, FontStyle style, bool semiBold = false)
    {
        // 用像素尺寸对齐设计稿：GDI+ 的 emSize 是磅，换算成像素需要乘 96/72。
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

    private static Color Rgb(int r, int g, int b) => Color.FromArgb(255, r, g, b);

    private static Color Rgba(int r, int g, int b, int a) => Color.FromArgb(a, r, g, b);
}
