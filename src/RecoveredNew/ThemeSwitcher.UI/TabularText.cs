using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 等宽数字排版：把 "12:19" 画成「每个数字占同样宽度」的样子。
///
/// 为什么需要：比例字形下 1 比 8 窄，时钟每分钟宽度都不一样，"12:19→12:20"
/// 会整块左右抖一下。桌面小面板里这一抖非常显眼（而托盘面板的时钟每 20 秒刷一次）。
///
/// 实现要点：逐字符调用 TextRenderer（GDI），按"所有数字里最宽的那个"作为格宽，
/// 每格水平居中。**不用** Graphics.DrawString 逐字画 —— 那是 GDI+，小字号中文/数字
/// 会发虚（本项目此前就是因为在徽章上用了 DrawString 而糊过一次）。
/// 只有数字与标点走这里；中文说明文字仍然整串交给 TextRenderer。
/// </summary>
internal static class TabularText
{
    private const TextFormatFlags CellFlags =
        TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.SingleLine |
        TextFormatFlags.HorizontalCenter |
        TextFormatFlags.VerticalCenter;

    private const TextFormatFlags MeasureFlags =
        TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.SingleLine;

    // 字体是 Token 里的静态实例，不会释放，所以按引用缓存是安全的。
    private static readonly Dictionary<Font, int> DigitWidthCache = new();
    private static readonly Dictionary<Font, int> CharWidthCache = new();

    private static int DigitWidth(Font font)
    {
        if (DigitWidthCache.TryGetValue(font, out int w))
        {
            return w;
        }
        w = 0;
        for (char c = '0'; c <= '9'; c++)
        {
            w = Math.Max(w, CharWidth(c, font));
        }
        DigitWidthCache[font] = w;
        return w;
    }

    private static int CharWidth(char c, Font font)
    {
        return TextRenderer.MeasureText(c.ToString(), font, Size.Empty, MeasureFlags).Width;
    }

    /// <summary>按等宽数字规则测量整串的宽高。</summary>
    public static Size Measure(string text, Font font)
    {
        int digit = DigitWidth(font);
        int width = 0;
        int height = 0;
        foreach (char c in text)
        {
            int w = char.IsDigit(c) ? digit : CharWidth(c, font);
            width += w;
            height = Math.Max(height, TextRenderer.MeasureText(c.ToString(), font, Size.Empty, MeasureFlags).Height);
        }
        return new Size(width, Math.Max(1, height));
    }

    /// <summary>
    /// 把整串居中画进 box（水平、垂直都居中，格内各自居中）。
    ///
    /// 例外：**第一个字符靠格子的左边画**。等宽格里数字是居中的，'1' 只占中间一小条，
    /// 于是时钟看着比下面的日期缩进了七八个像素 —— 大号数字一眼就能看出来。
    /// 让首字符靠左，整块就重新对齐到正文左线，而后续数字仍然等宽不乱跳。
    /// </summary>
    public static void Draw(Graphics g, string text, Font font, Color color, Rectangle box)
    {
        Size size = Measure(text, font);
        int x = box.X + (box.Width - size.Width) / 2;
        int digit = DigitWidth(font);
        bool first = true;

        foreach (char c in text)
        {
            int w = char.IsDigit(c) ? digit : CharWidth(c, font);
            if (!char.IsWhiteSpace(c))
            {
                TextFormatFlags flags = first
                    ? (CellFlags | TextFormatFlags.Left) & ~TextFormatFlags.HorizontalCenter
                    : CellFlags;
                TextRenderer.DrawText(
                    g,
                    c.ToString(),
                    font,
                    new Rectangle(x, box.Y, w, box.Height),
                    color,
                    flags);
            }
            x += w;
            first = false;
        }
    }
}
