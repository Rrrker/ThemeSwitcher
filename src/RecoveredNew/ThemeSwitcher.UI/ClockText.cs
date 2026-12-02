using System.Drawing;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 大号时钟（HH:mm）。自绘的唯一理由：**等宽数字**。
///
/// Label 办不到这件事 —— 比例字形下 "12:19 → 12:20" 宽度会变，整块左右抖。
/// 面板每 20 秒刷新一次时钟，这个抖动会被反复看到。
/// 这里改成每个数字一格、格宽一致，于是分针跳动时数字只换内容不换位置。
/// </summary>
public sealed class ClockText : Control
{
    private ThemeTokens _tokens;

    public ClockText(ThemeTokens tokens)
    {
        _tokens = tokens;
        SetStyle(ControlStyles.UserPaint
               | ControlStyles.ResizeRedraw
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.SupportsTransparentBackColor, true);
        DoubleBuffered = true;
        BackColor = Color.Transparent;
        ForeColor = tokens.Text;
    }

    public ThemeTokens Tokens
    {
        get => _tokens;
        set
        {
            // 必须真的换掉：OnPaint 用它画底色兜底，只改 ForeColor 是半套。
            _tokens = value;
            ForeColor = value.Text;
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        string text = string.IsNullOrEmpty(Text) ? "--:--" : Text;
        Font font = _tokens.FontXlPt;
        Size size = TabularText.Measure(text, font);

        // 左对齐到控件的左边缘，这样时钟的"1"和下面日期文字共用同一条左线。
        // 垂直方向在控件高度里居中，字号变了也不会贴顶。
        TabularText.Draw(
            g,
            text,
            font,
            ForeColor,
            new Rectangle(0, (Height - size.Height) / 2, size.Width, size.Height));
    }
}
