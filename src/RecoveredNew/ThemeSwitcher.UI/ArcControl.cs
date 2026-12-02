using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace ThemeSwitcher.UI;

/// <summary>
/// 24 小时弧线：浅色时段是暖色光带，两端是可拖的端头，光带上有一枚"现在"的点。
///
/// 这一屏的**唯一亮点**就是它，所以它承担的语义也最多：
///   - 暖色光带 = 浅色时段（读作"白天那一段光"）；
///   - 两端的空心圈 = 可以拖，对应时段起止；
///   - 那枚实心点 = 现在。它和左上角的时钟是同一个值（同一份 NowMinute）。
///
/// 为什么"现在"必须画在弧上（设计稿曾刻意去掉它）：
///   去掉之后，"此刻在这一天的哪个位置"只能靠 40px 外的一个数字表达，
///   而弧线本身只说了"有一个时段"，没说"你在哪"。现在点把两件事系在一起 ——
///   而且它不带文字、不带三角，只占 6px，不违和"弧上只留两种东西"的初衷。
///
/// 交互约定：
///   - 拖端头改起止，松手吸附 15 分钟，并用 120ms 缓动滑到位（不是硬跳）；
///   - 键盘方向键 ±15 分钟、按住 Shift ±60、按住 Ctrl 改左端（默认右端）；
///   - 拖动时浮出时间气泡：336px 宽对应 1440 分钟，一格 ≈ 4 分钟，不靠气泡读不准。
/// </summary>
public sealed class ArcControl : Control
{
    private const int SnapStep = 15;
    private const int MinGap = 60;          // 浅色时段至少 1 小时

    // 设计像素（96 DPI），运行时过 UiScale。
    private const float HandleRadiusDesign = 5f;
    private const float HandleGrabDesign = 14f;
    private const float TrackWidthDesign = 10f;
    private const float NowDotRadiusDesign = 3.5f;
    private const float NowDotGrabDesign = 10f;

    private int _startMinute = 480;         // 08:00
    private int _endMinute = 1080;          // 18:00
    private int _nowMinute = 0;
    private ThemeTokens _tokens;

    private bool _dragging;
    private bool _draggingStart;
    private int _minuteBeforeDrag;          // 按下时该端的时间：只有真的变了才写配置
    private bool _focusStart;               // 焦点环画在哪一端（键盘编辑端）
    private float _dragRaw;                 // 拖动中的未吸附值：先跟手，松手才吸附
    private string _tipText = "";
    private PointF _tipAt;
    private bool _hoverStart;
    private bool _hoverEnd;
    private bool _hoverNow;

    /// <summary>
    /// 仅测试用：当前**画出来**的起止值。
    ///
    /// 为什么要暴露绘制值：拖动缺陷（两端都跟手）不改模型，
    /// 只改画面 —— 只断言 StartMinute/EndMinute 的测试对它完全免疫。
    /// </summary>
    internal (float Start, float End) DrawnRangeForTesting => (DrawStart, DrawEnd);

    /// <summary>用户改了时段（拖动结束或按键）。</summary>
    public event EventHandler? RangeChanged;

    /// <summary>
    /// 拖动**过程中**的值变化（不落盘）。
    ///
    /// 面板靠它实时更新徽章、"下次切换"和底栏时段：
    /// 类注释一直承诺"拖动时状态文字实时跟随"，但以前只有松开鼠标才刷新，
    /// 中途徽章可能还写着「浅色」而配色已经变成暖色 —— 自相矛盾。
    /// </summary>
    public event EventHandler? RangeChanging;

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
        BackColor = Color.Transparent;
        Height = UiScale.S(92);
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

    /// <summary>
    /// 原子地设置浅色时段。
    ///
    /// 为什么不能分别赋 Start / End：两个 setter 都会拿对方的**当前值**做夹取。
    /// 面板构造时 _endMinute 还是默认 1080，于是任何 LightStart &gt; 1080 的配置
    /// （比如 22:00–24:00）会被静默压成 17:00 —— 界面显示的和配置里的不一样，
    /// 用户再拖一次弧线就把错值写回磁盘。这里先按目标值互夹、再一起生效。
    /// </summary>
    public void SetRange(int start, int end)
    {
        int s = Math.Clamp(start, 0, 1440 - MinGap);
        int e = Math.Clamp(end, MinGap, 1440);
        if (e - s < MinGap)
        {
            // 配置本身不合法（例如只给了 30 分钟）：把结束往后推，
            // 保证不出现零长度时段；夹不住时再反过来推开始。
            e = Math.Min(1440, s + MinGap);
            s = Math.Min(s, e - MinGap);
        }
        _startMinute = Math.Max(0, s);
        _endMinute = Math.Max(_startMinute + MinGap, e);

        // 外部改写（重新读配置）时把还没跑完的缓动丢掉，
        // 否则画面会先把值拉回旧目标、再跳回来。
        Anim.Cancel(this, "start");
        Anim.Cancel(this, "end");
        Invalidate();
    }

    /// <summary>当前时刻（当天第几分钟）。和面板左上角的时钟同源。</summary>
    public int NowMinute
    {
        get => _nowMinute;
        set { _nowMinute = value; Invalidate(); }
    }

    public bool IsNowLight => _nowMinute >= _startMinute && _nowMinute < _endMinute;

    /// <summary>
    /// 画的时候用的起止值：正在拖的那一端跟手，另一端保持原值；
    /// 松手后各自缓动到吸附值。
    ///
    /// 这里必须区分"拖的是哪一端"：早先两端都返回同一个 _dragRaw，
    /// 结果拖左端时右端也跳到鼠标位置 —— 光带塌成 0 长度、
    /// 整条弧变灰、另一个手柄跑到鼠标底下，等于两端都拖不动。
    /// </summary>
    private float DrawStart =>
        _dragging && _draggingStart ? _dragRaw : Anim.Get(this, "start", _startMinute);

    private float DrawEnd =>
        _dragging && !_draggingStart ? _dragRaw : Anim.Get(this, "end", _endMinute);

    /// <summary>弧线的绘制区域：上方留给浮动气泡，下方留给刻度文字。</summary>
    private RectangleF ArcBounds
    {
        get
        {
            // 宽度决定缩放比（min(sx,sy)），所以左右不留白 —— 让弧线尽量撑满，
            // 它的两端刚好落在正文的左右边线上。
            int top = UiScale.S(6);
            return new RectangleF(0, top, Width, Math.Max(1, Height - top * 2));
        }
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

        // 固定模式（Enabled=false）整块降到 45%：它此刻不参与任何决定，
        // 用"变淡"表达，而不是再补一句"时段不生效"的说明文字。
        float alpha = Enabled ? 1f : 0.45f;

        RectangleF box = ArcBounds;
        float trackW = UiScale.S(TrackWidthDesign);

        // ---- 整条 24 小时的底轨 ----
        using (GraphicsPath full = ArcGeometry.ScaledPath(box, 0f, 1f, 80))
        using (var pen = new Pen(Fade(_tokens.ArcTrack, alpha), trackW)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(pen, full);
        }

        // ---- 浅色时段（唯一允许出现的大片暖色）----
        float t0 = DrawStart / 1440f;
        float t1 = DrawEnd / 1440f;
        using (GraphicsPath band = ArcGeometry.ScaledPath(box, t0, t1, 48))
        using (var pen = new Pen(Fade(_tokens.Warm, alpha), trackW)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round,
            LineJoin = LineJoin.Round
        })
        {
            g.DrawPath(pen, band);
        }

        DrawTicks(g, box, alpha);

        // ---- 两个端头（固定模式下不画：没有任何东西可拖了）----
        // 绘制顺序：先端头，后"现在"的点。
        // 两者可能重合（把时段起点拖到此刻），这时让点压在手柄上：
        // 手柄本身很醒目，点在它上面仍然读得出来，而且"现在就在边界上"是真实信息。
        if (Enabled)
        {
            PointF ps = ArcGeometry.ToClient(ArcGeometry.PointAt(t0), box);
            PointF pe = ArcGeometry.ToClient(ArcGeometry.PointAt(t1), box);
            DrawHandle(g, ps, _hoverStart || (_dragging && _draggingStart));
            DrawHandle(g, pe, _hoverEnd || (_dragging && !_draggingStart));

            DrawNowDot(g, box, alpha);

            if (Focused)
            {
                // 只标"正在编辑的那一端"。以前两端都套环，看起来像两端同时被选中，
                // 而键盘其实只改一端 —— 那是会误导人的反馈。
                DrawFocusRing(g, _focusStart ? ps : pe);
            }
        }

        // ---- 拖动中的时间气泡 / 悬停"现在"的只读气泡 ----
        // 气泡不做淡出：GDI 画字不支持半透明（alpha 会被忽略，字会硬邦邦地挂着）。
        // 改成"缓动落位后一起消失"，视觉上更干净，也少一个动画轨道。
        if (!string.IsNullOrEmpty(_tipText))
        {
            DrawTip(g, _tipAt, _tipText);
        }
        else if (_hoverNow && Enabled)
        {
            PointF pn = ArcGeometry.ToClient(ArcGeometry.PointAt(_nowMinute / 1440f), box);
            DrawTip(g, pn, FormatMinute(_nowMinute));
        }
    }

    private void DrawTicks(Graphics g, RectangleF box, float alpha)
    {
        int labelGap = UiScale.S(8);
        Font font = _tokens.FontXsPt;
        Color labelColor = Fade(_tokens.TextMuted, alpha);

        // 只画刻度文字，不画刻度线：
        // 刻度线会横穿暖色光带，看起来像划痕；而 6 个整点标签已经够做定位参考了。
        foreach ((float t, PointF viewPt) in ArcGeometry.Ticks(6))
        {
            PointF p = ArcGeometry.ToClient(viewPt, box);

            string label = ((int)Math.Round(t * 24)).ToString("00");
            Size size = TextRenderer.MeasureText(label, font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

            // 刻度文字居中在弧上，但夹在控件内部：否则 "00" 会探出正文左边线、
            // "24" 会贴到窗口边缘，整块看起来比正文宽一圈。
            int x = (int)Math.Round(p.X - size.Width / 2f);
            x = Math.Clamp(x, 0, Math.Max(0, Width - size.Width));
            TextRenderer.DrawText(
                g,
                label,
                font,
                new Rectangle(x, (int)Math.Round(p.Y + labelGap), size.Width, size.Height),
                labelColor,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
    }

    /// <summary>
    /// "现在"的点：实心 + 一圈背景色。
    ///
    /// 为什么用 Accent（而不是"在带内用暖色深阶"）：
    /// 深色主题里暖色的两个阶是同一个值（F0B43C），点画在暖带上等于没画 ——
    /// 试过渲染，就是一个看不见的洞。现在固定用 Accent：
    /// 点在灰轨上是蓝点，在暖带上是"暖光里的一颗蓝"，两种情况下都一眼能看见，
    /// 而且"蓝 = 现在"这条法则第一次真正落在画面上（README 里一直这么写）。
    ///
    /// 那圈背景色负责把点从光带上"挖"出来，两种情况都不用另做配色。
    /// </summary>
    private void DrawNowDot(Graphics g, RectangleF box, float alpha)
    {
        // 固定模式下"现在"不再决定任何事，不画。
        if (!Enabled)
        {
            return;
        }

        PointF p = ArcGeometry.ToClient(ArcGeometry.PointAt(_nowMinute / 1440f), box);
        float r = UiScale.S(NowDotRadiusDesign);
        Color dot = _tokens.Accent;

        using (var ring = new SolidBrush(Fade(_tokens.Surface, alpha)))
        {
            float r2 = r + UiScale.S(2);
            g.FillEllipse(ring, p.X - r2, p.Y - r2, r2 * 2, r2 * 2);
        }
        using (var fill = new SolidBrush(Fade(dot, alpha)))
        {
            g.FillEllipse(fill, p.X - r, p.Y - r, r * 2, r * 2);
        }

        // 悬停时给一圈淡淡的同色光晕，说明"这里有东西"，但它不可拖。
        if (_hoverNow)
        {
            using var pen = new Pen(Fade(Color.FromArgb(130, dot.R, dot.G, dot.B), alpha), Math.Max(1f, UiScale.S(1.5f)));
            float r3 = r + UiScale.S(4.5f);
            g.DrawEllipse(pen, p.X - r3, p.Y - r3, r3 * 2, r3 * 2);
        }
    }

    private void DrawHandle(Graphics g, PointF center, bool active)
    {
        // 空心圈 = 能拖。悬停 / 拖动时填实，反馈明确。
        float r = UiScale.S(HandleRadiusDesign);
        using (var fill = new SolidBrush(active ? _tokens.Warm : _tokens.Surface2))
        {
            g.FillEllipse(fill, center.X - r, center.Y - r, r * 2, r * 2);
        }
        using var stroke = new Pen(active ? _tokens.WarmHover : _tokens.Warm, Math.Max(2f, UiScale.S(2.5f)));
        g.DrawEllipse(stroke, center.X - r, center.Y - r, r * 2, r * 2);
    }

    private void DrawFocusRing(Graphics g, PointF center)
    {
        // 2px 焦点环留 2px 间隙：和 hover 的"填实"区分开，
        // 让"键盘在这"和"鼠标在这"看起来不是一回事。
        float r = UiScale.S(HandleRadiusDesign + 4f);
        using var pen = new Pen(_tokens.Accent, Math.Max(1f, UiScale.S(1.6f)));
        g.DrawEllipse(pen, center.X - r, center.Y - r, r * 2, r * 2);
    }

    private void DrawTip(Graphics g, PointF anchor, string text)
    {
        Font font = _tokens.FontXsBoldPt;
        Size size = TextRenderer.MeasureText(text, font, Size.Empty,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

        int padX = UiScale.S(7);
        int padY = UiScale.S(3);
        var box = new RectangleF(
            anchor.X - size.Width / 2f - padX,
            anchor.Y - size.Height - padY * 2 - UiScale.S(12),
            size.Width + padX * 2,
            size.Height + padY * 2);

        // 气泡不许出界。左右会被窗口边缘切掉；上下会被**控件顶边**切掉 ——
        // 弧线顶部（10:00–14:00 一带）正是最常拖的区域，气泡必然探出去，
        // 所以纵向也要夹：装不下就翻到弧线下方。
        if (box.X < 0)
        {
            box.X = 0;
        }
        if (box.Right > Width)
        {
            box.X = Width - box.Width;
        }
        if (box.Y < 0)
        {
            box.Y = anchor.Y + UiScale.S(12);
        }

        using (GraphicsPath path = UiGeometry.RoundedRect(Rectangle.Round(box), UiScale.S(6)))
        using (var fill = new SolidBrush(_tokens.Text))
        {
            g.FillPath(fill, path);
        }
        TextRenderer.DrawText(
            g,
            text,
            font,
            Rectangle.Round(box),
            _tokens.Surface,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }

    // ---------------- 命中测试 ----------------

    private (bool isStart, bool hit) HitTestHandle(Point p)
    {
        RectangleF box = ArcBounds;
        PointF ps = ArcGeometry.ToClient(ArcGeometry.PointAt(DrawStart / 1440f), box);
        PointF pe = ArcGeometry.ToClient(ArcGeometry.PointAt(DrawEnd / 1440f), box);
        float grab = UiScale.S(HandleGrabDesign);

        if (Dist(p, ps) <= grab)
        {
            return (true, true);
        }
        if (Dist(p, pe) <= grab)
        {
            return (false, true);
        }
        return (false, false);
    }

    private bool HitTestNow(Point p)
    {
        RectangleF box = ArcBounds;
        PointF pn = ArcGeometry.ToClient(ArcGeometry.PointAt(_nowMinute / 1440f), box);
        return Dist(p, pn) <= UiScale.S(NowDotGrabDesign);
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
        if (e.Button != MouseButtons.Left || !Enabled)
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
        _focusStart = isStart;
        _minuteBeforeDrag = isStart ? _startMinute : _endMinute;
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

        (bool isStart, bool hit) = HitTestHandle(e.Location);
        bool hoverNow = !hit && HitTestNow(e.Location);
        bool changed = _hoverStart != (hit && isStart)
                    || _hoverEnd != (hit && !isStart)
                    || _hoverNow != hoverNow;
        _hoverStart = hit && isStart;
        _hoverEnd = hit && !isStart;
        _hoverNow = hoverNow;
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
        Capture = false;

        // 松手后：显示值从"跟手的未吸附值"缓动滑到吸附值（120ms），
        // 气泡等它落位再消失 —— 用户能看到"我拖到的位置被吸到 15 分钟了"。
        bool moved = Math.Abs(_dragRaw - (_draggingStart ? _startMinute : _endMinute)) > 0.5f;
        if (_draggingStart)
        {
            Anim.FromTo(this, "start", _dragRaw, _startMinute, Anim.Normal, done: ClearTip);
        }
        else
        {
            Anim.FromTo(this, "end", _dragRaw, _endMinute, Anim.Normal, done: ClearTip);
        }
        if (!moved)
        {
            ClearTip();
        }

        Invalidate();

        // 松手才写配置：拖动过程中不落盘、不触发调度器重算。
        // 而且**只有真的改动过才写**：只是点一下手柄（按下又松开）不该触发
        // ConfigStore.Save 和调度器重算 —— 那是一次多余的磁盘写。
        int now = _draggingStart ? _startMinute : _endMinute;
        if (now != _minuteBeforeDrag)
        {
            RangeChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ClearTip()
    {
        _tipText = "";
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging)
        {
            _hoverStart = false;
            _hoverEnd = false;
            _hoverNow = false;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    private void UpdateDrag(Point location)
    {
        RectangleF box = ArcBounds;
        PointF viewPt = ArcGeometry.ToView(location, box);
        float t = ArcGeometry.NearestT(viewPt);
        int raw = (int)Math.Round(t * 1440);
        int snapped = ArcGeometry.Snap(raw, SnapStep);

        if (_draggingStart)
        {
            _dragRaw = Math.Clamp(raw, 0, _endMinute - MinGap);
            _startMinute = Math.Clamp(snapped, 0, _endMinute - MinGap);
        }
        else
        {
            _dragRaw = Math.Clamp(raw, _startMinute + MinGap, 1440);
            _endMinute = Math.Clamp(snapped, _startMinute + MinGap, 1440);
        }

        int shown = _draggingStart ? _startMinute : _endMinute;
        _tipText = FormatMinute(shown);
        _tipAt = ArcGeometry.ToClient(ArcGeometry.PointAt(shown / 1440f), box);

        Invalidate();
        RangeChanging?.Invoke(this, EventArgs.Empty);
    }

    // ---------------- 键盘 ----------------

    protected override bool IsInputKey(Keys keyData) =>
        keyData == Keys.Left || keyData == Keys.Right ||
        keyData == Keys.Up || keyData == Keys.Down ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        if (!Enabled)
        {
            return;
        }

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

        // Ctrl = 改左端（开始），否则改右端（结束）。规则固定、写在无障碍描述里。
        // 焦点环跟着**这一下改的端**走：环永远标着"你正在改哪一端"，
        // 不会出现"环在左端、方向键改的却是右端"。
        bool editStart = (ModifierKeys & Keys.Control) == Keys.Control;
        _focusStart = editStart;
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

    /// <summary>按比例降低不透明度（含原有 alpha），用于固定模式的整块降级。</summary>
    internal static Color Fade(Color color, float factor)
    {
        if (factor >= 0.999f)
        {
            return color;
        }
        int a = (int)Math.Round(color.A * Math.Clamp(factor, 0f, 1f));
        return Color.FromArgb(a, color.R, color.G, color.B);
    }

    public static string FormatMinute(int minute)
    {
        int m = ((minute % 1440) + 1440) % 1440;
        return $"{m / 60:00}:{m % 60:00}";
    }
}
