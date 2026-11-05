using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 24 小时弧线：浅色时段画成琥珀段，两端是可拖的手柄。
///
/// 交互约定：
///   - 拖动手柄改的是浅色时段的开始 / 结束时刻，松手吸附到 15 分钟；
///   - 键盘方向键 ±15 分钟，按住 Shift ±60 分钟；
///   - 拖动时在上方浮出时间气泡，因为 372px 宽对应 1440 分钟，
///     一个像素接近 5 分钟，只靠看弧线位置根本瞄不准。
/// </summary>
public sealed class ArcControl : Control
{
    private const int SnapStep = 15;
    private const int MinGap = 60;          // 浅色时段至少 1 小时
    private const int HandleRadius = 5;
    private const int HandleGrabRadius = 18;
    private const float TrackWidth = 9f;

    private int _startMinute = 480;         // 08:00
    private int _endMinute = 1080;          // 18:00
    private int _nowMinute = 0;
    private ThemeTokens _tokens;

    private bool _dragging;
    private bool _draggingStart;            // true=拖左端，false=拖右端
    private string _dragText = "";
    private PointF _dragTextAt;
    private bool _hoverStart;
    private bool _hoverEnd;

    /// <summary>用户改了时段（拖动结束或按键）。</summary>
    public event EventHandler? RangeChanged;

    public ArcControl(ThemeTokens tokens)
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
        // 透明背景必须先在 SetStyle 里打开 SupportsTransparentBackColor，
        // 否则这一行会直接抛“控件不支持透明的背景色”。
        BackColor = Color.Transparent;
        Height = 96;
        Cursor = Cursors.Default;
    }

    public ThemeTokens Tokens
    {
        get => _tokens;
        set { _tokens = value; Invalidate(); }
    }

    public int StartMinute
    {
        get => _startMinute;
        set
        {
            int v = Math.Clamp(value, 0, 1440 - MinGap);
            if (v == _startMinute)
            {
                return;
            }
            _startMinute = Math.Min(v, _endMinute - MinGap);
            Invalidate();
        }
    }

    public int EndMinute
    {
        get => _endMinute;
        set
        {
            int v = Math.Clamp(value, MinGap, 1440);
            if (v == _endMinute)
            {
                return;
            }
            _endMinute = Math.Max(v, _startMinute + MinGap);
            Invalidate();
        }
    }

    /// <summary>当前时刻（当天第几分钟）。只影响状态文字，弧线上不再画标记。</summary>
    public int NowMinute
    {
        get => _nowMinute;
        set { _nowMinute = value; Invalidate(); }
    }

    public bool IsNowLight => _nowMinute >= _startMinute && _nowMinute < _endMinute;

    /// <summary>弧线的绘制区域：扣掉上方留给气泡、下方留给刻度的空间。</summary>
    private RectangleF ArcBounds
    {
        get
        {
            // 左右各留 10px，避免手柄被裁掉。
            return new RectangleF(10, 6, Width - 20, Height - 26);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // 背景交给父容器画同一片渐变，避免在渐变上补出纯色方块。
        if (Parent is IBackdropProvider backdrop)
        {
            backdrop.PaintBackdrop(g, Bounds);
        }
        else
        {
            g.Clear(Parent?.BackColor ?? _tokens.Surface);
        }

        RectangleF box = ArcBounds;

        // ---- 整条 24 小时的底轨 ----
        using (GraphicsPath full = ArcGeometry.ScaledPath(box, 0f, 1f, 80))
        using (var pen = new Pen(_tokens.ArcTrack, TrackWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(pen, full);
        }

        // ---- 浅色时段 ----
        using (GraphicsPath band = ArcGeometry.ScaledPath(box, _startMinute / 1440f, _endMinute / 1440f, 48))
        using (var pen = new Pen(_tokens.Warm, TrackWidth)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(pen, band);
        }

        // ---- 刻度 + 文字 ----
        DrawTicks(g, box);

        // ---- 两个手柄 ----
        PointF ps = ArcGeometry.ToClient(ArcGeometry.PointAt(_startMinute / 1440f), box);
        PointF pe = ArcGeometry.ToClient(ArcGeometry.PointAt(_endMinute / 1440f), box);
        DrawHandle(g, ps, _hoverStart || (_dragging && _draggingStart));
        DrawHandle(g, pe, _hoverEnd || (_dragging && !_draggingStart));

        // ---- 拖动时的浮动时间 ----
        if (_dragging && !string.IsNullOrEmpty(_dragText))
        {
            DrawDragTip(g, _dragTextAt, _dragText);
        }

        // ---- 键盘焦点 ----
        // 弧线是 TabStop 的，而且支持方向键微调，但之前没有任何可见焦点反馈：
        // 用键盘 Tab 到它时，用户完全看不出焦点在哪，等于键盘操作不可发现。
        // 这里给两个手柄各套一圈焦点环，明确“现在可以用方向键调这一段”。
        if (Focused)
        {
            using var focusPen = new Pen(Color.FromArgb(150, _tokens.Accent), 1.5f);
            g.DrawEllipse(focusPen,
                ps.X - HandleRadius - 3, ps.Y - HandleRadius - 3,
                (HandleRadius + 3) * 2, (HandleRadius + 3) * 2);
            g.DrawEllipse(focusPen,
                pe.X - HandleRadius - 3, pe.Y - HandleRadius - 3,
                (HandleRadius + 3) * 2, (HandleRadius + 3) * 2);
        }
    }

    private void DrawTicks(Graphics g, RectangleF box)
    {
        using var tickPen = new Pen(_tokens.ArcTick, 1.2f);
        foreach ((float t, PointF viewPt) in ArcGeometry.Ticks(6))
        {
            PointF p = ArcGeometry.ToClient(viewPt, box);
            // 刻度沿纵向画，长度 15px，中心在弧线上。
            g.DrawLine(tickPen, p.X, p.Y - 7.5f, p.X, p.Y + 7.5f);

            string label = ((int)Math.Round(t * 24)).ToString("00");
            SizeF size = g.MeasureString(label, _tokens.FontXsPt);
            using var brush = new SolidBrush(_tokens.TextMuted);
            g.DrawString(label, _tokens.FontXsPt, brush,
                p.X - size.Width / 2f, p.Y + 12f);
        }
    }

    private void DrawHandle(Graphics g, PointF center, bool active)
    {
        // 空心圈 = 能拖。悬停 / 拖动时填实，反馈明确。
        float r = HandleRadius;
        using var fill = new SolidBrush(active ? _tokens.Warm : _tokens.Surface2);
        using var stroke = new Pen(active ? _tokens.WarmHover : _tokens.Warm, 2.5f);
        g.FillEllipse(fill, center.X - r, center.Y - r, r * 2, r * 2);
        g.DrawEllipse(stroke, center.X - r, center.Y - r, r * 2, r * 2);
    }

    private void DrawDragTip(Graphics g, PointF anchor, string text)
    {
        SizeF size = g.MeasureString(text, _tokens.FontXsBoldPt);
        float padX = 8f;
        float padY = 3f;
        var box = new RectangleF(
            anchor.X - size.Width / 2f - padX,
            anchor.Y - size.Height - padY - 12f,
            size.Width + padX * 2,
            size.Height + padY * 2);

        using (GraphicsPath path = UiGeometry.RoundedRect(Rectangle.Round(box), 6))
        using (var fill = new SolidBrush(_tokens.Text))
        {
            g.FillPath(fill, path);
        }
        using var textBrush = new SolidBrush(_tokens.Surface);
        g.DrawString(text, _tokens.FontXsBoldPt, textBrush,
            box.X + padX, box.Y + padY);
    }

    // ---------------- 命中测试 ----------------

    private (bool isStart, bool hit) HitTestHandle(Point p)
    {
        RectangleF box = ArcBounds;
        PointF ps = ArcGeometry.ToClient(ArcGeometry.PointAt(_startMinute / 1440f), box);
        PointF pe = ArcGeometry.ToClient(ArcGeometry.PointAt(_endMinute / 1440f), box);

        if (Dist(p, ps) <= HandleGrabRadius)
        {
            return (true, true);
        }
        if (Dist(p, pe) <= HandleGrabRadius)
        {
            return (false, true);
        }
        return (false, false);
    }

    private static float Dist(Point a, PointF b)
    {
        float dx = a.X - b.X;
        float dy = a.Y - b.Y;
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        (bool isStart, bool hit) = HitTestHandle(e.Location);
        if (!hit)
        {
            return;
        }

        _dragging = true;
        _draggingStart = isStart;
        Capture = true;
        Focus();
        UpdateDrag(e.Location);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_dragging)
        {
            UpdateDrag(e.Location);
            return;
        }

        // 悬停高亮 + 光标反馈。
        (bool isStart, bool hit) = HitTestHandle(e.Location);
        bool changed = _hoverStart != (hit && isStart) || _hoverEnd != (hit && !isStart);
        _hoverStart = hit && isStart;
        _hoverEnd = hit && !isStart;
        Cursor = hit ? Cursors.Hand : Cursors.Default;
        if (changed)
        {
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_dragging)
        {
            return;
        }
        _dragging = false;
        _dragText = "";
        Capture = false;
        Invalidate();
        // 松手才写配置：拖动过程中不落盘、不触发调度器重算。
        RangeChanged?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging)
        {
            _hoverStart = false;
            _hoverEnd = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    private void UpdateDrag(Point location)
    {
        RectangleF box = ArcBounds;
        PointF viewPt = ArcGeometry.ToView(location, box);
        float t = ArcGeometry.NearestT(viewPt);
        int snapped = ArcGeometry.Snap(t * 1440, SnapStep);

        if (_draggingStart)
        {
            _startMinute = Math.Clamp(snapped, 0, _endMinute - MinGap);
        }
        else
        {
            _endMinute = Math.Clamp(snapped, _startMinute + MinGap, 1440);
        }

        int shown = _draggingStart ? _startMinute : _endMinute;
        _dragText = FormatMinute(shown);

        PointF anchor = ArcGeometry.ToClient(
            ArcGeometry.PointAt(shown / 1440f), box);
        _dragTextAt = anchor;

        Invalidate();
    }

    // ---------------- 键盘 ----------------

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right ||
        keyData == Keys.Up || keyData == Keys.Down ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        int step = e.Shift ? 60 : SnapStep;
        int delta = 0;
        if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down)
        {
            delta = -step;
        }
        else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up)
        {
            delta = step;
        }
        else
        {
            return;
        }

        // 用 Tab 或左右键在两端之间切换焦点：这里默认改“离当前时刻更近的一端”，
        // 但更符合直觉的是：按住 Ctrl 改左端，否则改右端。为了让键盘也能精确操作，
        // 提供 Shift+方向改整段（两端同时平移）会更复杂，先保留单端。
        bool editStart = (ModifierKeys & Keys.Control) == Keys.Control;
        if (editStart)
        {
            _startMinute = Math.Clamp(_startMinute + delta, 0, _endMinute - MinGap);
        }
        else
        {
            _endMinute = Math.Clamp(_endMinute + delta, _startMinute + MinGap, 1440);
        }

        e.Handled = true;
        Invalidate();
        RangeChanged?.Invoke(this, EventArgs.Empty);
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

    public static string FormatMinute(int minute)
    {
        int m = ((minute % 1440) + 1440) % 1440;
        return $"{m / 60:00}:{m % 60:00}";
    }
}
