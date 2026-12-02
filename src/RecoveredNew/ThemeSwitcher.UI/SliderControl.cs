using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 亮度滑条：4px 轨道 + 14px 圆点。
///
/// 自绘的原因：原生 TrackBar 的深色模式依赖未公开的 SetWindowTheme，
/// 滑轨和箭头经常仍是白色，跟着主题切不过来。
///
/// 这一版重做了圆点：原来画的是"白色圆点 + 黑色阴影"，那是 iOS 的语言，
/// 跟面板里扁平的 Windows 开关不是一套。现在改成
/// **实心 Accent 圆点 + 一圈背景色挖空环**：既有清楚的边界，又不靠阴影。
/// 悬停时圆点从 14 长到 16（100ms），是唯一一个"会动"的反馈。
/// </summary>
public sealed class SliderControl : Control
{
    private const int TrackHeightDesign = 4;
    private const int ThumbRadiusDesign = 7;
    private const int ThumbBarGapDesign = 2;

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
        Height = UiScale.S(28);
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
            // 屏幕阅读器要知道数值变了（无障碍名称在 QuickPanelForm 里给）。
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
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

    private int Radius => UiScale.S(ThumbRadiusDesign);

    private int TrackLeft => Radius + UiScale.S(ThumbBarGapDesign);
    private int TrackRight => Width - Radius - UiScale.S(ThumbBarGapDesign);
    private int TrackWidthPx => Math.Max(1, TrackRight - TrackLeft);

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        // 禁用时整体降透明度：让"现在不能调"一眼可见，
        // 而不是只有鼠标点上去没反应才发现。
        float alpha = Enabled ? 1f : 0.4f;

        int cy = Height / 2;
        int trackH = Math.Max(2, UiScale.S(TrackHeightDesign));
        var trackRect = new Rectangle(TrackLeft, cy - trackH / 2, TrackWidthPx, trackH);

        using (GraphicsPath path = UiGeometry.RoundedRect(trackRect, trackH / 2))
        using (var brush = new SolidBrush(ArcControl.Fade(_tokens.Track, alpha)))
        {
            g.FillPath(brush, path);
        }

        int fillW = (int)Math.Round(TrackWidthPx * Progress);
        if (fillW > 0)
        {
            var fillRect = new Rectangle(TrackLeft, cy - trackH / 2, fillW, trackH);
            using GraphicsPath path = UiGeometry.RoundedRect(fillRect, trackH / 2);
            using var brush = new SolidBrush(ArcControl.Fade(_tokens.Accent, alpha));
            g.FillPath(brush, path);
        }

        // ---- 圆点 ----
        float hoverV = Enabled ? Anim.Get(this, "thumb", _hover || _dragging ? 1f : 0f) : 0f;
        int r = Radius + (int)Math.Round(UiScale.S(1.5f) * hoverV);
        int cx = TrackLeft + (int)Math.Round(TrackWidthPx * Progress);

        // 背景色环：把圆点从轨道上"挖"出来，同时给它一个有厚度的边。
        using (var ring = new SolidBrush(ArcControl.Fade(_tokens.Surface, alpha)))
        {
            g.FillEllipse(ring, cx - r - 2, cy - r - 2, (r + 2) * 2, (r + 2) * 2);
        }
        using (var dot = new SolidBrush(ArcControl.Fade(_tokens.Accent, alpha)))
        {
            g.FillEllipse(dot, cx - r, cy - r, r * 2, r * 2);
        }

        // ---- 焦点：环画在圆点外侧，和 hover 的"变大"区分开 ----
        if (Focused)
        {
            using var pen = new Pen(ArcControl.Fade(_tokens.Accent, alpha), Math.Max(1f, UiScale.S(1.6f)));
            int rr = r + UiScale.S(4);
            g.DrawEllipse(pen, cx - rr, cy - rr, rr * 2, rr * 2);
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
        // 自绘控件不会自动得到"禁用时丢弃鼠标输入"，必须显式挡。
        if (!Enabled)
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
        if (_dragging && Enabled)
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
        Anim.FromTo(this, "thumb", 0f, 1f, Anim.Fast);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        Anim.FromTo(this, "thumb", 1f, 0f, Anim.Fast);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right ||
        keyData == Keys.Up || keyData == Keys.Down ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        // 禁用时同样要挡键盘：否则用 Tab 把焦点移到灰掉的滑条上按方向键，
        // 值仍会变、还会触发 ValueChanged 去改真实亮度并写配置。
        if (!Enabled)
        {
            return;
        }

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
