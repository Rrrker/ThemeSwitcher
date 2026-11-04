using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 亮度滑条：4px 轨道 + 14px 圆点，悬停时圆点放大到 18px。
///
/// 这里用自绘而不是 <see cref="TrackBar"/>，原因是原生 TrackBar 的
/// 深色模式依赖未公开的 SetWindowTheme("DarkMode_Explorer")，
/// 滑轨和箭头经常仍是白色，跟着主题切不过来。
/// </summary>
public sealed class SliderControl : Control
{
    private const int TrackHeight = 4;
    private const int ThumbRadius = 7;
    private const int ThumbRadiusHover = 9;

    private int _value;
    private bool _hover;
    private bool _dragging;
    private ThemeTokens _tokens;

    public event EventHandler? ValueChanged;

    public SliderControl(ThemeTokens tokens)
    {
        _tokens = tokens;
        SetStyle(ControlStyles.UserPaint
               | ControlStyles.ResizeRedraw
               | ControlStyles.AllPaintingInWmPaint
               | ControlStyles.OptimizedDoubleBuffer
               | ControlStyles.SupportsTransparentBackColor
               | ControlStyles.Selectable, true);
        DoubleBuffered = true;
        TabStop = true;
        BackColor = Color.Transparent;
        Height = 28;
        Minimum = 0;
        Maximum = 100;
        Cursor = Cursors.Hand;
    }

    public ThemeTokens Tokens
    {
        get => _tokens;
        set { _tokens = value; Invalidate(); }
    }

    public int Minimum { get; set; }

    public int Maximum { get; set; }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, Minimum, Maximum);
            if (v == _value)
            {
                return;
            }
            _value = v;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>设置值但不触发 ValueChanged，用于从配置加载。</summary>
    public void SetValueSilent(int value)
    {
        _value = Math.Clamp(value, Minimum, Maximum);
        Invalidate();
    }

    private float Progress => Maximum == Minimum
        ? 0f
        : (_value - Minimum) / (float)(Maximum - Minimum);

    private int TrackLeft => ThumbRadius + 2;
    private int TrackRight => Width - ThumbRadius - 2;
    private int TrackWidthPx => Math.Max(1, TrackRight - TrackLeft);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // 背景交给父容器画同一片渐变。
        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        int cy = Height / 2;
        var trackRect = new Rectangle(TrackLeft, cy - TrackHeight / 2, TrackWidthPx, TrackHeight);
        using (GraphicsPath path = UiGeometry.RoundedRect(trackRect, TrackHeight / 2))
        using (var brush = new SolidBrush(_tokens.Track))
        {
            g.FillPath(brush, path);
        }

        int fillW = (int)Math.Round(TrackWidthPx * Progress);
        if (fillW > 0)
        {
            var fillRect = new Rectangle(TrackLeft, cy - TrackHeight / 2, fillW, TrackHeight);
            using GraphicsPath path = UiGeometry.RoundedRect(fillRect, TrackHeight / 2);
            using var brush = new SolidBrush(_tokens.Accent);
            g.FillPath(brush, path);
        }

        // 圆点
        int r = _hover || _dragging ? ThumbRadiusHover : ThumbRadius;
        int cx = TrackLeft + (int)Math.Round(TrackWidthPx * Progress);
        using (var shadow = new SolidBrush(Color.FromArgb(60, 0, 0, 0)))
        {
            g.FillEllipse(shadow, cx - r, cy - r + 1, r * 2, r * 2);
        }
        using (var white = new SolidBrush(Color.White))
        {
            g.FillEllipse(white, cx - r, cy - r, r * 2, r * 2);
        }
        using (var accent = new SolidBrush(_tokens.Accent))
        {
            int ir = Math.Max(2, r - 4);
            g.FillEllipse(accent, cx - ir, cy - ir, ir * 2, ir * 2);
        }

        if (Focused)
        {
            using var pen = new Pen(Color.FromArgb(140, _tokens.Accent), 1.5f);
            g.DrawEllipse(pen, cx - r - 2, cy - r - 2, (r + 2) * 2, (r + 2) * 2);
        }
    }

    private void SetFromMouse(int x)
    {
        float ratio = (x - TrackLeft) / (float)TrackWidthPx;
        ratio = Math.Clamp(ratio, 0f, 1f);
        Value = Minimum + (int)Math.Round(ratio * (Maximum - Minimum));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }
        _dragging = true;
        Capture = true;
        Focus();
        SetFromMouse(e.X);
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragging)
        {
            SetFromMouse(e.X);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragging)
        {
            _dragging = false;
            Capture = false;
            Invalidate();
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        if (!_dragging)
        {
            Invalidate();
        }
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right ||
        keyData == Keys.Up || keyData == Keys.Down ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int step = e.Shift ? 10 : 5;
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down)
        {
            Value -= step;
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up)
        {
            Value += step;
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
