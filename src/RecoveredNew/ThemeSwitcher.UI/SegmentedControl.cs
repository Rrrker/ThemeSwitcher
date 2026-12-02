using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 三选一分段控件：浅色 / 自动 / 深色。
///
/// 一次只表达一个当前状态，不需要用户把复选框那一行读成"自动"。
///
/// 上一版的两个问题，都在这次修掉：
///   1. **浅色主题下"选中"几乎看不见** —— 白块压在浅槽上只有 1.14:1，
///      而且既没有描边也没有阴影。现在选中块 = 白底 + 1px 发丝线 + 底部一道淡影，
///      靠"边缘"而不是"色差"把块托起来。
///   2. **选中是硬切** —— 现在用 140ms 缓动把一个滑块从旧位置挪到新位置，
///      用户能看出"选择从我点的这里移到了那里"。
///
/// 选中态不再加粗字重：色块 + 文字颜色已经足够说明，粗体会让整行变吵。
/// </summary>
public sealed class SegmentedControl : Control
{
    private readonly string[] _items;
    private int _selectedIndex;
    private int _hoverIndex = -1;
    private ThemeTokens _tokens;

    public event EventHandler? SelectedIndexChanged;

    public SegmentedControl(ThemeTokens tokens, params string[] items)
    {
        _tokens = tokens;
        _items = items.Length > 0 ? items : new[] { "浅色", "自动", "深色" };

        SetStyle(ControlStyles.UserPaint
               | ControlStyles.ResizeRedraw
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.SupportsTransparentBackColor
               | ControlStyles.Selectable, true);
        DoubleBuffered = true;
        TabStop = true;
        BackColor = Color.Transparent;
        Height = UiScale.S(40);
        Cursor = Cursors.Hand;
    }

    public ThemeTokens Tokens
    {
        get => _tokens;
        set { _tokens = value; Invalidate(); }
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int v = Math.Clamp(value, 0, _items.Length - 1);
            if (v == _selectedIndex)
            {
                return;
            }
            float from = Anim.Get(this, "seg", _selectedIndex);
            _selectedIndex = v;
            Anim.FromTo(this, "seg", from, v, Anim.Slow);
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>凹槽内边距：外圆角 10 - 内圆角 8 = 2，正好是"嵌套圆角"该有的差。</summary>
    private int Pad => UiScale.S(2);

    private int Gap => UiScale.S(2);

    private Rectangle ItemRect(int index)
    {
        int usable = Width - Pad * 2;
        int itemW = (usable - Gap * (_items.Length - 1)) / _items.Length;
        int x = Pad + index * (itemW + Gap);
        return new Rectangle(x, Pad, itemW, Height - Pad * 2);
    }

    private int IndexAt(Point p)
    {
        for (int i = 0; i < _items.Length; i++)
        {
            if (ItemRect(i).Contains(p))
            {
                return i;
            }
        }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        float alpha = Enabled ? 1f : 0.4f;

        // ---- 外层凹槽 ----
        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        int outerRadius = UiScale.S(ThemeTokens.RadiusSegOuter);
        using (GraphicsPath path = UiGeometry.RoundedRect(outer, outerRadius))
        using (var fill = new SolidBrush(ArcControl.Fade(_tokens.SegGroove, alpha)))
        using (var line = new Pen(ArcControl.Fade(_tokens.Line, alpha), 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(line, path);
        }

        // ---- 选中滑块（在旧位置与新位置之间缓动）----
        float index = Math.Clamp(Anim.Get(this, "seg", _selectedIndex), 0f, _items.Length - 1);
        int i0 = (int)Math.Floor(index);
        int i1 = Math.Min(i0 + 1, _items.Length - 1);
        float f = index - i0;
        Rectangle r0 = ItemRect(i0);
        Rectangle r1 = ItemRect(i1);
        var pill = new Rectangle(
            (int)Math.Round(r0.X + (r1.X - r0.X) * f),
            r0.Y,
            (int)Math.Round(r0.Width + (r1.Width - r0.Width) * f),
            r0.Height);

        int innerRadius = UiScale.S(ThemeTokens.RadiusControl);
        using (GraphicsPath path = UiGeometry.RoundedRect(pill, innerRadius))
        {
            using (var fill = new SolidBrush(ArcControl.Fade(_tokens.SegSelectedBg, alpha)))
            {
                g.FillPath(fill, path);
            }
            // 底部一道淡影：浅色主题里白块压浅槽，只有它能把块"托"起来。
            using (var shadow = new Pen(ArcControl.Fade(_tokens.SegSelectedShadow, alpha), 1f))
            {
                g.DrawLine(shadow,
                    pill.Left + innerRadius / 2, pill.Bottom,
                    pill.Right - innerRadius / 2, pill.Bottom);
            }
            using (var line = new Pen(ArcControl.Fade(_tokens.SegSelectedLine, alpha), 1f))
            {
                g.DrawPath(line, path);
            }
        }

        // ---- 未选中项的 hover ----
        if (Enabled && _hoverIndex >= 0 && _hoverIndex != _selectedIndex)
        {
            using GraphicsPath path = UiGeometry.RoundedRect(ItemRect(_hoverIndex), innerRadius);
            using var hover = new SolidBrush(ArcControl.Fade(_tokens.SegHover, alpha));
            g.FillPath(hover, path);
        }

        // ---- 文字（GDI 绘制，小字才立得住）----
        for (int i = 0; i < _items.Length; i++)
        {
            bool selected = i == _selectedIndex;
            Color fg = ArcControl.Fade(selected ? _tokens.SegSelectedFg : _tokens.Text2, alpha);
            TextRenderer.DrawText(
                g,
                _items[i],
                _tokens.FontSmPt,
                ItemRect(i),
                fg,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        // ---- 焦点框（只在键盘操作时出现：鼠标点完会拿到焦点，所以用 Focused 判断即可）----
        if (Focused)
        {
            Rectangle ring = Rectangle.Inflate(outer, -UiScale.S(1), -UiScale.S(1));
            using GraphicsPath path = UiGeometry.RoundedRect(ring, outerRadius - UiScale.S(1));
            using var pen = new Pen(ArcControl.Fade(_tokens.Accent, alpha), Math.Max(1f, UiScale.S(1.6f)));
            g.DrawPath(pen, path);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int idx = IndexAt(e.Location);
        if (idx != _hoverIndex)
        {
            _hoverIndex = idx;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverIndex != -1)
        {
            _hoverIndex = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }
        // 先判禁用再抢焦点：禁用的控件不该被点出焦点框。
        if (!Enabled)
        {
            return;
        }
        Focus();
        int idx = IndexAt(e.Location);
        if (idx >= 0)
        {
            SelectedIndex = idx;
        }
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
        {
            return;
        }
        if (e.KeyCode == Keys.Left)
        {
            SelectedIndex = Math.Max(0, _selectedIndex - 1);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right)
        {
            SelectedIndex = Math.Min(_items.Length - 1, _selectedIndex + 1);
            e.Handled = true;
        }
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }
}
