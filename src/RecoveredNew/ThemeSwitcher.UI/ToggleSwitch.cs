using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 开关：视觉 40×20 的胶囊 + 12px 圆点，控件矩形 44×24（多出来的 4/4 是命中区）。
///
/// 这一版修掉三个"说的和做的不一样"：
///   1. **禁用态没有视觉**：`Enabled=false` 只挡了输入，画出来和能点的一模一样。
///      现在整体 40% 透明 + 不画 hover/focus 环；
///   2. **hover 和 focus 画同一个环**：分不清"鼠标在这"还是"键盘在这"。
///      现在 hover = 轨道底色变化，focus = 外面一圈 2px 环；
///   3. **圆点是硬跳的**：现在 120ms 从左边滑到右边，轨道颜色跟着一起过渡。
///
/// 圆点用"绘制偏移"而不是改控件 Location —— 后者会触发父容器重新布局，
/// 每帧一次布局就是卡顿的来源。
/// </summary>
public sealed class ToggleSwitch : Control
{
    private const int TrackW = 40;
    private const int TrackH = 20;
    private const int Knob = 12;
    private const int KnobPad = 3;
    private const int HitPadX = 2;
    private const int HitPadY = 2;

    private bool _checked;
    private bool _hover;
    private ThemeTokens _tokens;

    public event EventHandler? CheckedChanged;

    public ToggleSwitch(ThemeTokens tokens)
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
        Size = new Size(UiScale.S(TrackW + HitPadX * 2), UiScale.S(TrackH + HitPadY * 2));
        Cursor = Cursors.Hand;
    }

    public ThemeTokens Tokens
    {
        get => _tokens;
        set { _tokens = value; Invalidate(); }
    }

    public bool Checked
    {
        get => _checked;
        set
        {
            if (value == _checked)
            {
                return;
            }
            float from = Anim.Get(this, "knob", _checked ? 1f : 0f);
            _checked = value;
            Anim.FromTo(this, "knob", from, value ? 1f : 0f, Anim.Normal);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>设置状态但不触发事件，用于从配置加载。</summary>
    public void SetCheckedSilent(bool value)
    {
        _checked = value;
        Anim.FromTo(this, "knob", _checked ? 1f : 0f, _checked ? 1f : 0f, 1);
        Invalidate();
    }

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

        float alpha = Enabled ? 1f : 0.4f;
        float p = Math.Clamp(Anim.Get(this, "knob", _checked ? 1f : 0f), 0f, 1f);

        int padX = UiScale.S(HitPadX);
        int padY = UiScale.S(HitPadY);
        var track = new Rectangle(
            padX, padY,
            Width - padX * 2 - 1,
            Height - padY * 2 - 1);
        int radius = track.Height / 2;

        // 轨道底色：off → on 的颜色跟着圆点一起过渡。
        Color trackColor = Lerp(_tokens.SwitchOff, _tokens.Accent, p);
        if (Enabled && _hover)
        {
            // hover 只改表面，不加环：与 focus 拉开区别。
            trackColor = Lerp(trackColor, _tokens.Text, 0.10f);
        }

        using (GraphicsPath path = UiGeometry.RoundedRect(track, radius))
        {
            using (var fill = new SolidBrush(ArcControl.Fade(trackColor, alpha)))
            {
                g.FillPath(fill, path);
            }
            if (p < 0.5f)
            {
                // 关态补一道发丝线：否则浅色主题里浅轨几乎融进背景。
                using var line = new Pen(ArcControl.Fade(_tokens.LineStrong, alpha), 1f);
                g.DrawPath(line, path);
            }
        }

        // 圆点：位置由进度决定，不碰控件矩形。
        int knob = UiScale.S(Knob);
        int knobPad = UiScale.S(KnobPad);
        int travel = track.Width - knob - knobPad * 2;
        int knobX = track.X + knobPad + (int)Math.Round(travel * p);
        int knobY = track.Y + (track.Height - knob) / 2;

        using (var knobBrush = new SolidBrush(ArcControl.Fade(
            p > 0.5f ? _tokens.SwitchOnKnob : _tokens.SwitchKnob, alpha)))
        {
            g.FillEllipse(knobBrush, knobX, knobY, knob, knob);
        }

        // 焦点：外侧 2px 环，留 3px 间隙。
        if (Focused && Enabled)
        {
            using var pen = new Pen(ArcControl.Fade(_tokens.Accent, alpha), Math.Max(1f, UiScale.S(1.6f)));
            Rectangle ring = Rectangle.Inflate(track, UiScale.S(3), UiScale.S(3));
            using GraphicsPath path = UiGeometry.RoundedRect(ring, ring.Height / 2);
            g.DrawPath(pen, path);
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
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }
        // 自绘控件不继承 Windows 默认的「Disabled 时丢弃鼠标输入」行为：
        // 不显式判断的话，用户点一个看起来是灰的开关，值却会变。
        if (!Enabled)
        {
            return;
        }
        Focus();
        Checked = !Checked;
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Space || keyData == Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled)
        {
            return;
        }
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
        {
            Checked = !Checked;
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

    /// <summary>线性插值两个颜色（含 alpha 各自保留最高值，避免半透明色被算成灰）。</summary>
    private static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.FromArgb(
            Math.Max(a.A, b.A),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }
}
