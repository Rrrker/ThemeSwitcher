using System;

namespace ThemeSwitcher.UI;

/// <summary>
/// DPI 缩放：设计稿按 96 DPI 画的像素，运行时按屏幕 DPI 等比放大。
///
/// 为什么需要它：面板是 100% 自绘的，窗体又设了
/// <c>AutoScaleMode.None</c>（这个必须保留 —— WinForms 的自动缩放只管控件矩形，
/// 管不了我们在 OnPaint 里手画的弧线、圆角、发丝线，混用会让两者对不齐）。
/// 结果是：字号用 pt 定，会跟着 DPI 自动放大；而间距、控件高度、圆角是硬编码 px，
/// 不会放大。在 150% 的笔记本屏上，字变成 1.5 倍、留白还是原样，
/// 于是内边距相对变窄、控件被文字挤满 —— 这就是"高分屏下变丑"的根因。
///
/// 所以这里把**所有**几何常量统一过一遍 <see cref="S(int)"/>，
/// 字号继续用 pt 交给系统缩放，两边就同步了。
///
/// 用静态而不是给每个控件塞一个 metrics 对象：本程序只有一个窗口 + 一个托盘菜单，
/// 全部在 UI 线程上；多传一层参数只会让 5 个控件的构造函数和自检代码都变脏。
/// </summary>
internal static class UiScale
{
    /// <summary>设计基准 DPI。</summary>
    public const int DesignDpi = 96;

    private static int _dpi = DesignDpi;

    /// <summary>当前屏幕 DPI（每屏可能不同，窗口换屏时由 WM_DPICHANGED 更新）。</summary>
    public static int Dpi => _dpi;

    /// <summary>缩放系数，96 DPI 下为 1。</summary>
    public static float Factor => _dpi / (float)DesignDpi;

    public static void SetDpi(int dpi)
    {
        if (dpi > 0)
        {
            _dpi = dpi;
        }
    }

    /// <summary>把设计稿像素换算成当前 DPI 下的像素。</summary>
    public static int S(int designPixels) => (int)Math.Round(designPixels * Factor);

    /// <summary>同上，浮点版本（弧线笔宽、半径等）。</summary>
    public static float S(float designPixels) => designPixels * Factor;
}
