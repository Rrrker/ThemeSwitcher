using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 三选一分段控件：浅色 / 自动 / 深色。
///
/// 用它替代原来的“复选框 + 两个菜单项”，好处是一次只表达一个当前状态，
/// 不需要用户自己把复选框那行读成“自动”。键盘左右键可切换。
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
        Height = 40;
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
            _selectedIndex = v;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private const int Pad = 3;

    private Rectangle ItemRect(int index)
    {
        int usable = Width - Pad * 2;
        int gap = 2;
        int itemW = (usable - gap * (_items.Length - 1)) / _items.Length;
        int x = Pad + index * (itemW + gap);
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
        // 背景交给父容器画同一片渐变。
        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        // 外层凹槽
        var outer = new Rectangle(0, 0, Width - 1, Height - 1);
        using (GraphicsPath path = UiGeometry.RoundedRect(outer, ThemeTokens.RadiusWindow - 4))
        using (var fill = new SolidBrush(_tokens.SurfaceSunk))
        using (var line = new Pen(_tokens.Line, 1f))
        {
            g.FillPath(fill, path);
            g.DrawPath(line, path);
        }

        using var selFill = new SolidBrush(_tokens.SegActiveBg);
        using var selFg = new SolidBrush(_tokens.SegActiveFg);
        using var normFg = new SolidBrush(_tokens.Text2);
        using var hoverFill = new SolidBrush(_tokens.SurfaceHover);

        for (int i = 0; i < _items.Length; i++)
        {
            Rectangle r = ItemRect(i);
            bool selected = i == _selectedIndex;

            if (selected)
            {
                using GraphicsPath p = UiGeometry.RoundedRect(r, ThemeTokens.RadiusControl);
                g.FillPath(selFill, p);
            }
            else if (i == _hoverIndex)
            {
                using GraphicsPath p = UiGeometry.RoundedRect(r, ThemeTokens.RadiusControl);
                g.FillPath(hoverFill, p);
            }

            Font font = selected ? _tokens.FontSmBoldPt : _tokens.FontSmPt;
            using var fmt = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };
            g.DrawString(_items[i], font, selected ? selFg : normFg, r, fmt);
        }

        // 焦点框
        if (Focused)
        {
            using GraphicsPath p = UiGeometry.RoundedRect(
                Rectangle.Inflate(ItemRect(_selectedIndex), -1, -1),
                ThemeTokens.RadiusControl - 2);
            using var pen = new Pen(_tokens.Accent, 1.5f);
            g.DrawPath(pen, p);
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
