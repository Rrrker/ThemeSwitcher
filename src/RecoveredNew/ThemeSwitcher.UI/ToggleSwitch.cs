using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 开关：40×20 胶囊，圆点 12px。
///
/// 关于点击区：控件本身是 40×20。原注释写「点击区做成 44px 高（由所在行提供）」，
/// 但没有任何代码实现这件事——那是计划而非事实，属于名不副实的注释。
///
/// 现在改为如实描述：可点击范围就是 40×20 的控件矩形。
/// 桌面鼠标场景下 20px 高度足够（Windows 原生复选框约 13px 也可用），
/// 因此没有为了凑 44px 去扩大命中区——那会改变视觉重心与行高，
/// 属于独立的设计决策，不应混在注释修正里悄悄做掉。
/// </summary>
public sealed class ToggleSwitch : Control
{
    private const int W = 40;
    private const int H = 20;
    private const int Knob = 12;
    private const int KnobPad = 3;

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
        Size = new Size(W, H);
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
            _checked = value;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>设置状态但不触发事件，用于从配置加载。</summary>
    public void SetCheckedSilent(bool value)
    {
        _checked = value;
        Invalidate();
    }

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

        var track = new Rectangle(0, 0, W - 1, H - 1);
        using (GraphicsPath path = UiGeometry.RoundedRect(track, H / 2))
        {
            using (var fill = new SolidBrush(_checked ? _tokens.Accent : _tokens.SwitchOff))
            {
                g.FillPath(fill, path);
            }
            if (!_checked)
            {
                using var line = new Pen(_tokens.LineStrong, 1f);
                g.DrawPath(line, path);
            }
        }

        // 圆点位置：关=左边，开=右边，中间做缓动由 WinForms 重绘驱动。
        int knobX = _checked ? W - Knob - KnobPad : KnobPad;
        int knobY = (H - Knob) / 2;

        using (var knobShadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0)))
        {
            g.FillEllipse(knobShadow, knobX, knobY + 1, Knob, Knob);
        }
        using (var knobBrush = new SolidBrush(_checked ? _tokens.SwitchOnKnob : _tokens.SwitchKnob))
        {
            g.FillEllipse(knobBrush, knobX, knobY, Knob, Knob);
        }

        if (_hover || Focused)
        {
            using var pen = new Pen(Color.FromArgb(120, _tokens.Accent), 1.5f);
            using GraphicsPath path = UiGeometry.RoundedRect(
                Rectangle.Inflate(track, 2, 2), H / 2 + 2);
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
        // 禁用状态必须真的禁用。
        //
        // 自绘控件不继承 Windows 默认的「Disabled 时丢弃鼠标输入」行为：
        // 不显式判断的话，用户点一个看起来是灰的开关，值却会变——
        // 界面上说的和实际行为不一致，这是最糟糕的一类交互问题。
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
}
