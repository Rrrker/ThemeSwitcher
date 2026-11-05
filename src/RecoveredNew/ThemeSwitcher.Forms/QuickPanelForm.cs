using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Models;
using ThemeSwitcher.Native;
using ThemeSwitcher.UI;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Forms;

/// <summary>
/// 托盘快捷面板：把设置窗口合并进来的一屏。
///
/// 版式（自上而下）：
///   标题栏 → 时刻 / 下次切换 → 24 小时弧线 → 分段控件 → 亮度 → 两个开关 → 底栏
///
/// 交互要点：
///   1. 弧线两端可拖，改浅色时段的起止，松手吸附 15 分钟；
///   2. 拖动弧线时，顶部状态文字和标题图标实时跟着变；
///   3. 拖完松手才写配置，拖动过程中不落盘；
///   4. 无边框、置顶、失焦延迟关闭（不是立刻关，方便微调）。
/// </summary>
public sealed class QuickPanelForm : Form, IBackdropProvider
{
    private readonly Config _config;

    private readonly ThemeTokens _tokens;

    private readonly ArcControl _arc;
    private readonly SegmentedControl _segmented;
    private readonly SliderControl _brightness;
    private readonly ToggleSwitch _startupSwitch;
    private readonly ToggleSwitch _linkSwitch;

    private readonly Label _timeLabel;
    private readonly Label _dateLabel;
    private readonly Label _nextCaption;
    private readonly Label _nextValue;
    private readonly Label _stateBadge;
    private readonly Label _stateSub;
    private readonly Label _brightValue;
    private readonly Label _footHint;
    private readonly Label _exitLabel;

    private readonly System.Windows.Forms.Timer _closeTimer;
    private readonly System.Windows.Forms.Timer _clockTimer;

    private bool _suppressEvents;
    private bool _brightnessCapable;

    public event EventHandler? SettingsChanged;

    public event EventHandler? ExitRequested;

    public QuickPanelForm(Config config) : this(config, null)
    {
    }

    /// <summary>
    /// <paramref name="forceDark"/> 为 null 时按系统当前主题取色；
    /// 给 true/false 则强制指定，只用于自检渲染出深色 / 浅色两版对照图。
    /// </summary>
    public QuickPanelForm(Config config, bool? forceDark)
    {
        _config = config;

        // 面板自身跟随当前系统主题，和设计稿一致。
        bool dark = forceDark ?? (ThemeService.GetCurrentTheme() == AppTheme.Dark);
        _tokens = ThemeTokens.For(dark);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = _tokens.Surface;
        ClientSize = new Size(ThemeTokens.PanelWidth, 640);
        KeyPreview = true;

        _closeTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();
            if (!IsMouseInside() && !ContainsFocus)
            {
                Hide();
            }
        };

        _clockTimer = new System.Windows.Forms.Timer { Interval = 20000 };
        _clockTimer.Tick += (_, _) => RefreshNow();

        // ---- 控件 ----
        _timeLabel = MakeLabel();
        _dateLabel = MakeLabel();
        _nextCaption = MakeLabel();
        _nextValue = MakeLabel();
        _stateSub = MakeLabel();
        _footHint = MakeLabel();
        _exitLabel = MakeLabel();

        _stateBadge = new TransparentLabel
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleCenter
        };

        _brightValue = new TransparentLabel
        {
            AutoSize = false,
            TextAlign = ContentAlignment.MiddleRight
        };

        _arc = new ArcControl(_tokens);
        _arc.RangeChanged += OnRangeChanged;

        _segmented = new SegmentedControl(_tokens, "浅色", "自动", "深色");
        _segmented.SelectedIndexChanged += OnModeChanged;

        _brightness = new SliderControl(_tokens) { Minimum = 0, Maximum = 100 };
        _brightness.ValueChanged += OnBrightnessDragged;

        _startupSwitch = new ToggleSwitch(_tokens);
        _startupSwitch.CheckedChanged += OnStartupChanged;

        _linkSwitch = new ToggleSwitch(_tokens);
        _linkSwitch.CheckedChanged += OnLinkChanged;

        Controls.AddRange(new Control[]
        {
            _timeLabel, _dateLabel, _nextCaption, _nextValue, _stateBadge, _stateSub,
            _arc, _segmented, _brightness, _brightValue,
            _startupSwitch, _linkSwitch, _footHint, _exitLabel
        });

        ApplyWindowChrome();
        LoadFromConfig();
        RefreshNow();
        LayoutChildren();
    }

    public void ApplyTheme(ThemeTokens tokens)
    {
        Invalidate();
    }

    // ---------------- 尺寸与布局 ----------------

    private const int PadX = 20;
    private const int HeadTop = 12;
    private const int FootHeight = 44;

    /// <summary>
    /// 按设计稿的纵向节奏摆放。全部用计算值而不是绝对坐标，
    /// 这样改字号或文案后不会错位（原版最大的问题就是硬编码 Point）。
    /// </summary>
    private void LayoutChildren()
    {
        int w = ClientSize.Width;
        int innerW = w - PadX * 2;
        int y = HeadTop;

        // 标题栏只有图标和关闭按钮，标题文字与「当前状态徽章」共用一行，
        // 不再单独占一条。「Theme Switcher」与全中文界面不一致，
        // 而它传达的信息（这是哪个程序）在托盘场景里毫无价值 ——
        // 用户刚点的就是这个图标。这里把这一行省下来给内容。
        y += 30;

        // ---- 时刻区 ----
        _timeLabel.Font = _tokens.FontXlPt;
        _timeLabel.ForeColor = _tokens.Text;
        _timeLabel.Location = new Point(PadX, y);
        _timeLabel.Text = DateTime.Now.ToString("HH:mm");
        Size timeSize = TextRenderer.MeasureText(_timeLabel.Text, _tokens.FontXlPt);
        _timeLabel.Size = timeSize;
        y += timeSize.Height - 2;

        _dateLabel.Font = _tokens.FontXsPt;
        _dateLabel.ForeColor = _tokens.TextMuted;
        _dateLabel.Location = new Point(PadX, y);
        _dateLabel.Text = FormatDate(DateTime.Now);
        Size dateSize = TextRenderer.MeasureText(_dateLabel.Text, _tokens.FontXsPt);
        _dateLabel.Size = dateSize;

        // 右上角“下次切换”：说明用小字、时间用大字，位置都从 y 起算，
        // 之前把说明固定在 HeadTop+34 导致和时刻重叠。
        //
        // 固定浅色 / 固定深色下这块没有意义：模式已经锁定，不存在“下次切换”。
        // 原来它照样显示标题、数值是「—」，等于占着版面说一句空话。
        // 这里直接隐掉整块，让右上角只在真正有下次切换时出现。
        const string nextCaption = "下次切换";
        Size capSize = TextRenderer.MeasureText(nextCaption, _tokens.FontXsPt);
        Size valSize = TextRenderer.MeasureText(GetNextSwitchText(), _tokens.FontLgPt);
        int blockW = Math.Max(capSize.Width, valSize.Width);
        int rightX = w - PadX - blockW;

        bool showNext = _config.Mode == ThemeMode.Auto;

        _nextCaption.Text = nextCaption;
        _nextCaption.Font = _tokens.FontXsPt;
        _nextCaption.ForeColor = _tokens.TextMuted;
        _nextCaption.TextAlign = ContentAlignment.TopRight;
        _nextCaption.Location = new Point(rightX, y + 6);
        _nextCaption.Size = new Size(blockW, capSize.Height);
        _nextCaption.Visible = showNext;

        _nextValue.Text = GetNextSwitchText();
        _nextValue.Font = _tokens.FontLgPt;
        _nextValue.ForeColor = _tokens.Text;
        _nextValue.TextAlign = ContentAlignment.TopRight;
        _nextValue.Location = new Point(rightX, y + 6 + capSize.Height + 2);
        _nextValue.Size = new Size(blockW, valSize.Height);
        _nextValue.Visible = showNext;

        y += dateSize.Height + 10;

        // ---- 状态徽章 + 说明 ----
        _stateBadge.Font = _tokens.FontXsBoldPt;
        _stateBadge.Size = new Size(48, 22);
        _stateBadge.Location = new Point(PadX, y);
        _stateBadge.BackColor = Color.Transparent;
        // 必须先解绑再绑。
        //
        // LayoutChildren 会被构造、RefreshFromConfig()、ShowNearAnchor() 反复调用，
        // 裸 `+=` 会让同一个处理器挂上一次又一次：每次重排都多一份订阅，
        // 最终一次重绘会触发 N 次 PaintBadge。这是典型的事件订阅泄漏，
        // 而且因为结果看起来「还是画对了」而极难察觉。
        _stateBadge.Paint -= PaintBadge;
        _stateBadge.Paint += PaintBadge;

        _stateSub.Font = _tokens.FontXsPt;
        _stateSub.ForeColor = _tokens.TextMuted;
        _stateSub.Location = new Point(PadX + 56, y + 3);

        y += 30;

        // ---- 弧线 ----
        _arc.Font = _tokens.FontXsPt;
        _arc.Location = new Point(PadX - 6, y);
        _arc.Size = new Size(innerW + 12, 96);
        _arc.NowMinute = NowMinute();
        y += 96 + 6;

        // ---- 分段控件 ----
        _segmented.Location = new Point(PadX, y);
        _segmented.Size = new Size(innerW, 40);
        y += 40 + 14;

        // ---- 亮度 ----
        // 左侧留 26px 给手绘太阳图标；右侧留 64px 给“100%”这种三位数百分比。
        _brightIconRect = new Rectangle(PadX, y + 6, 18, 18);
        _brightness.Location = new Point(PadX + 26, y);
        _brightness.Size = new Size(innerW - 26 - 64, 28);
        _brightValue.Font = _tokens.FontSmBoldPt;
        _brightValue.ForeColor = _tokens.Text;
        _brightValue.TextAlign = ContentAlignment.MiddleRight;
        _brightValue.Location = new Point(w - PadX - 60, y + 5);
        _brightValue.Size = new Size(60, 18);
        y += 28 + 16;

        // ---- 开关行 ----
        //
        // 「开机自启动」不再带副标题。
        //
        // 原来写的是「登录后自动进入托盘，不弹窗」—— 这是纯操作说明：
        // 开关本身就是「开机自启动」的全部含义，用户不需要被告知
        // 它会进托盘、也不会弹窗。方案要求用布局和控件自解释，
        // 而不是在每个开关下面都垫一句说明文字。
        //
        // 联动亮度那一行保留副标题，因为它在两种情况下承载的是**状态**
        // （支持的数值 / 不支持的原因），不是说明。
        y += LayoutSwitchRow(_startupSwitch, "开机自启动", null, y);
        y += 8;
        y += LayoutSwitchRow(_linkSwitch, "切换主题时联动亮度", GetLinkSubText(), y);

        // ---- 底栏 ----
        int footTop = y + 10;
        _footHint.Font = _tokens.FontXsPt;
        _footHint.ForeColor = _tokens.TextMuted;
        _footHint.TextAlign = ContentAlignment.MiddleLeft;
        // 同样要关掉 AutoSize：左边要留出空间给右侧的「退出」，
        // 否则时段文字一长就会压到按钮上。
        _footHint.AutoSize = false;
        _footHint.Location = new Point(PadX, footTop + 13);
        _footHint.Size = new Size(innerW - 56, 18);

        ClientSize = new Size(w, footTop + FootHeight);

        // 底栏右侧的「退出」必须**有可见文字**。
        //
        // 这里原来只设了位置和尺寸，Text 从没赋过值，于是底栏右侧是一片
        // 看不见但可点击的死区：用户想拖动窗口或点空白，会直接退出程序。
        // 同时 OnMouseDown 的命中判断比控件宽 40px，两者一起把问题放大了。
        _exitLabel.Text = "退出";
        _exitLabel.Font = _tokens.FontSmPt;
        _exitLabel.ForeColor = _tokens.Text2;
        _exitLabel.TextAlign = ContentAlignment.MiddleRight;
        // AutoSize 必须关掉：否则显式给的 Size / TextAlign 会被文字尺寸覆盖，
        // 「退出」就会挤成贴着右边缘的一小团，和后面的命中区对不上。
        _exitLabel.AutoSize = false;
        _exitLabel.Cursor = Cursors.Hand;
        _exitLabel.Location = new Point(w - PadX - 48, footTop + 12);
        _exitLabel.Size = new Size(48, 20);

        _footHint.Text = GetLightWindowText();

        // 标签会自己接收鼠标事件，窗体的 OnMouseDown 收不到。
        // 所以「退出」的点击必须挂在标签上，而不是靠窗体做坐标命中。
        _exitLabel.Click -= OnExitLabelClick;
        _exitLabel.Click += OnExitLabelClick;

        Invalidate();
    }

    private void OnExitLabelClick(object? sender, EventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>
    /// 仅测试用：暴露状态徽章控件。
    ///
    /// 为什么需要：徽章文字是「浅色」/「深色」，而面板里还有别的 Label
    /// 也包含这两个词（时段摘要、固定模式副标题）。按文字递归查找会拿错控件，
    /// 导致断言在错的控件上跑——那比没有断言更糟。
    /// </summary>
    internal Control StateBadgeForTesting => _stateBadge;

    /// <summary>
    /// 底栏左侧文字：浅色时段的确切起止。
    ///
    /// 这里原来是常驻的「拖动弧线两端调整时段」，属于用教学文案去补布局，
    /// 已在体验审计中判定要移除。换成时段本身是有两重理由的状态信息：
    ///   1. 它是用户真正想确认的值，不是操作说明；
    ///   2. 弧线宽 372px 对应 1440 分钟，一个像素接近 4 分钟，光看手柄位置
    ///      根本读不准，这里给出精确时刻才让调整可校验。
    /// </summary>
    private string GetLightWindowText() =>
        $"浅色 {ArcControl.FormatMinute(_arc.StartMinute)} – {ArcControl.FormatMinute(_arc.EndMinute)}";

    /// <summary>
    /// 摆一行「标题 + 可选副标题 + 开关」，返回这一行的高度。
    ///
    /// <paramref name="subtitle"/> 传 null 时只摆标题、不占副标题的高度，
    /// 整行缩短为单行高度；对应副标题控件隐藏而不是留空——
    /// 否则会留下一块看不见的空白，把版面撑松。
    /// </summary>
    private int LayoutSwitchRow(ToggleSwitch sw, string title, string? subtitle, int top)
    {
        Size ts = TextRenderer.MeasureText(title, _tokens.FontSmPt);
        bool hasSub = !string.IsNullOrEmpty(subtitle);
        Size ss = hasSub
            ? TextRenderer.MeasureText(subtitle!, _tokens.FontXsPt)
            : Size.Empty;

        // 行高由内容决定：有副标题就两行，没有就一行。
        int contentH = hasSub ? ts.Height + 2 + ss.Height : ts.Height;
        int rowH = contentH + 14;

        // 标题行在整行里垂直居中；有副标题时说明紧随其后。
        int titleTop = top + (rowH - contentH) / 2;
        int subTop = titleTop + ts.Height + 2;

        var titleLbl = GetOrCreateSubLabel(title);
        titleLbl.Font = _tokens.FontSmPt;
        titleLbl.ForeColor = _tokens.Text2;
        titleLbl.Text = title;
        titleLbl.Location = new Point(PadX, titleTop);
        titleLbl.Size = ts;

        var subLbl = GetOrCreateSubLabel(title + "#sub");
        subLbl.Font = _tokens.FontXsPt;
        subLbl.ForeColor = _tokens.TextMuted;
        subLbl.Text = subtitle ?? string.Empty;
        subLbl.Visible = hasSub;
        if (hasSub)
        {
            subLbl.Location = new Point(PadX, subTop);
            subLbl.Size = ss;
        }

        // 开关靠右，在整行里垂直居中。
        sw.Location = new Point(
            ClientSize.Width - PadX - sw.Width,
            top + (rowH - sw.Height) / 2);

        return rowH;
    }

    private readonly System.Collections.Generic.Dictionary<string, Label> _subLabels = new();

    private Label GetOrCreateSubLabel(string key)
    {
        if (_subLabels.TryGetValue(key, out Label? existing))
        {
            return existing;
        }
        var lbl = MakeLabel();
        _subLabels[key] = lbl;
        Controls.Add(lbl);
        return lbl;
    }

    /// <summary>
    /// 建一个透明背景的 Label。
    ///
    /// 注意：WinForms 里 <c>BackColor = Color.Transparent</c> 必须同时打开
    /// <see cref="ControlStyles.SupportsTransparentBackColor"/>，否则设置时会抛
    /// “控件不支持透明的背景色”。而 SetStyle 是 protected，只能在子类里调，
    /// 所以这里用 <see cref="TransparentLabel"/> 包一层。
    /// 这个坑是自检渲染第一次跑时暴露出来的。
    /// </summary>
    private Label MakeLabel() => new TransparentLabel { AutoSize = true };

    private static void MakeTransparent(Control c)
    {
        if (c is TransparentLabel tl)
        {
            tl.EnableTransparency();
            return;
        }
        // 非 TransparentLabel 的控件（如自绘控件）把父容器底色当背景即可。
        c.BackColor = c.Parent?.BackColor ?? Color.Empty;
    }

    /// <summary>生来就支持透明背景的 Label。</summary>
    private sealed class TransparentLabel : Label
    {
        public TransparentLabel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor
                   | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
        }

        public void EnableTransparency() => BackColor = Color.Transparent;
    }

    /// <summary>
    /// 联动亮度开关下方的副标题。
    ///
    /// 两种情况性质完全不同，不能混为一谈：
    ///   - 显示器不支持 → 这是**状态**，用户必须知道，且要知道为什么开关是灰的；
    ///   - 支持 → 显示两个主题各自记住的亮度。
    ///
    /// 原文案在支持时写成「深色 60% · 浅色 100%，自动记住你调过的值」。
    /// 后半句是教学文案：用户拖一下滑条就会看到数值变化，不需要被告知
    /// 「会自动记住」。方案要求避免这类解释性文字，因此删掉后[半句，
    /// 只保留两个数值本身 —— 它们才是用户看一眼想知道的东西。
    /// </summary>
    private string GetLinkSubText()
    {
        if (!_brightnessCapable)
        {
            return "当前显示器不支持调节亮度";
        }
        return $"深色 {_config.DarkBrightness}% · 浅色 {_config.LightBrightness}%";
    }

    /// <summary>
    /// 给子控件画它所在那一片背景。
    ///
    /// 原理：窗体的背景是从 Surface 到 Bg 的纵向渐变。子控件请求时，
    /// 只把同一份渐变里、恰好覆盖它矩形的那一小块画出来，
    /// 于是控件和周围底色完全连续，看不出“贴片”。
    /// </summary>
    public void PaintBackdrop(Graphics g, Rectangle childBounds)
    {
        if (childBounds.Width <= 0 || childBounds.Height <= 0)
        {
            return;
        }
        using var brush = new LinearGradientBrush(
            new Rectangle(0, 0, Math.Max(1, Width), Math.Max(1, Height)),
            _tokens.Surface,
            _tokens.Bg,
            LinearGradientMode.Vertical);
        g.FillRectangle(brush, childBounds);
    }

    // ---------------- 绘制外壳 ----------------

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        // 背景渐变：上浅下深，模拟 Mica 的层次。
        using (var brush = new LinearGradientBrush(
            ClientRectangle, _tokens.Surface, _tokens.Bg, LinearGradientMode.Vertical))
        {
            g.FillRectangle(brush, ClientRectangle);
        }

        // 外描边
        using (GraphicsPath path = UiGeometry.RoundedRect(
            new Rectangle(0, 0, Width - 1, Height - 1), ThemeTokens.RadiusWindow))
        using (var pen = new Pen(_tokens.LineStrong, 1f))
        {
            g.DrawPath(pen, path);
        }

        // ---- 标题栏 ----
        using (var icon = new Pen(_tokens.Accent, 1.6f))
        {
            // 月亮（深色）/ 太阳（浅色）：直接画路径，不依赖字体图标。
            float cx = PadX + 8;
            float cy = HeadTop + 14;
            if (ResolveLightNow())
            {
                g.DrawEllipse(icon, cx - 4, cy - 4, 8, 8);
                for (int i = 0; i < 8; i++)
                {
                    double ang = Math.PI * i / 4;
                    var p1 = new PointF(cx + (float)Math.Cos(ang) * 5.5f, cy + (float)Math.Sin(ang) * 5.5f);
                    var p2 = new PointF(cx + (float)Math.Cos(ang) * 7.5f, cy + (float)Math.Sin(ang) * 7.5f);
                    g.DrawLine(icon, p1, p2);
                }
            }
            else
            {
                using var moonPath = new GraphicsPath();
                moonPath.AddArc(cx - 7, cy - 7, 14, 14, 60, 250);
                moonPath.AddArc(cx - 3, cy - 9, 14, 16, 200, 120);
                g.DrawPath(icon, moonPath);
            }
        }

        // 标题文字不再绘制。
        //
        // 原来这里写「Theme Switcher」：与全中文界面不一致，且独占一行高度。
        // 托盘面板里用户刚点过这个图标，再写一遍程序名没有信息价值，
        // 属于方案要求避免的「无用微文案」。图标本身就是标识，保留即可。

        // 关闭按钮
        DrawCloseButton(g);

        // 亮度滑条左侧的太阳图标：和滑条同一水平线。
        DrawSunIcon(g);

        // ---- 分隔线与底栏底色 ----
        int footTop = Height - FootHeight;
        using (var linePen = new Pen(_tokens.Line, 1f))
        {
            g.DrawLine(linePen, 0, footTop, Width, footTop);
        }
        using (var footBrush = new SolidBrush(_tokens.SurfaceSunk))
        {
            g.FillRectangle(footBrush, 0, footTop + 1, Width, FootHeight);
        }

        // 底部圆角再盖一次，避免底栏溢出圆角。
        using (GraphicsPath path = UiGeometry.RoundedRect(
            new Rectangle(0, 0, Width - 1, Height - 1), ThemeTokens.RadiusWindow))
        using (var pen = new Pen(_tokens.LineStrong, 1f))
        {
            g.DrawPath(pen, path);
        }
    }

    private void PaintBadge(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 配色必须和徽章文字用同一个判断（见 ResolveLightNow），
        // 否则固定模式下会出现「文字说浅色、配色却是深色的蓝」这种撕裂。
        bool lightNow = ResolveLightNow();
        Color fill = lightNow ? _tokens.WarmSoft : _tokens.AccentSoft;
        Color line = lightNow ? _tokens.WarmLine : _tokens.AccentLine;
        Color fg = lightNow ? _tokens.WarmStrong : _tokens.AccentStrong;

        using (GraphicsPath path = UiGeometry.RoundedRect(
            new Rectangle(0, 0, _stateBadge.Width - 1, _stateBadge.Height - 1), ThemeTokens.RadiusChip))
        using (var b = new SolidBrush(fill))
        using (var p = new Pen(line, 1f))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }
        // 用 TextRenderer（GDI）而不是 Graphics.DrawString（GDI+）画文字。
        // 原因：GDI+ 的小字号中文渲染很差——12px 的「浅色」会糊成一团，
        // 而同一面板里其他文字都是 Label 控件（走 GDI），看着清晰，
        // 于是这个徽标就成了全屏唯一发虚的地方。
        // TextRenderer 用的是和原生控件相同的文字栈，带 ClearType，小字才立得住。
        //
        // 注意：居中标志（HorizontalCenter / VerticalCenter）必须配合矩形边界
        // 才有意义。传 Point 的话它们会被忽略，文字从左上角开始画，
        // 结果就是被徽标边缘裁掉。所以这里传整个徽标矩形，让它自己居中。
        TextRenderer.DrawText(
            g,
            _stateBadge.Text,
            _tokens.FontXsBoldPt,
            new Rectangle(0, 0, _stateBadge.Width, _stateBadge.Height),
            fg,
            BadgeTextFlags);
    }

    /// <summary>徽标文字的统一绘制标志：单行、不留边距、水平垂直都居中。</summary>
    private const TextFormatFlags BadgeTextFlags =
        TextFormatFlags.SingleLine |
        TextFormatFlags.NoPadding |
        TextFormatFlags.NoPrefix |
        TextFormatFlags.HorizontalCenter |
        TextFormatFlags.VerticalCenter;

    private void DrawCloseButton(Graphics g)
    {
        float cx = Width - PadX - 8;
        float cy = HeadTop + 14;
        using var pen = new Pen(_hoverClose ? _tokens.Text : _tokens.TextMuted, 1.6f);
        g.DrawLine(pen, cx - 4.5f, cy - 4.5f, cx + 4.5f, cy + 4.5f);
        g.DrawLine(pen, cx + 4.5f, cy - 4.5f, cx - 4.5f, cy + 4.5f);
    }

    /// <summary>亮度区左侧的太阳图标（8 条光芒 + 中心圆）。</summary>
    private void DrawSunIcon(Graphics g)
    {
        if (_brightIconRect.IsEmpty)
        {
            return;
        }
        float cx = _brightIconRect.X + _brightIconRect.Width / 2f;
        float cy = _brightIconRect.Y + _brightIconRect.Height / 2f;

        using var pen = new Pen(_tokens.Text2, 1.6f)
        {
            StartCap = LineCap.Round,
            EndCap = LineCap.Round
        };

        g.DrawEllipse(pen, cx - 3.5f, cy - 3.5f, 7f, 7f);
        for (int i = 0; i < 8; i++)
        {
            double a = Math.PI * i / 4;
            var p1 = new PointF(cx + (float)Math.Cos(a) * 5.5f, cy + (float)Math.Sin(a) * 5.5f);
            var p2 = new PointF(cx + (float)Math.Cos(a) * 7.5f, cy + (float)Math.Sin(a) * 7.5f);
            g.DrawLine(pen, p1, p2);
        }
    }

    private bool _hoverClose;
    private Rectangle _brightIconRect;

    private Rectangle CloseButtonRect =>
        new(Width - PadX - 20, HeadTop + 3, 24, 22);

    // ---------------- 数据绑定 ----------------

    private void LoadFromConfig()
    {
        _suppressEvents = true;

        _arc.StartMinute = _config.LightStartMinutes;
        _arc.EndMinute = _config.LightEndMinutes;
        _segmented.SelectedIndex = (int)_config.Mode;
        _linkSwitch.SetCheckedSilent(_config.LinkBrightnessToTheme);
        _startupSwitch.SetCheckedSilent(_config.StartWithWindows);

        _brightnessCapable = BrightnessService.Detect() != BrightnessCapability.Unsupported;
        int? current = _brightnessCapable ? BrightnessService.GetBrightness() : null;
        _brightness.SetValueSilent(current ?? _config.GetBrightnessFor(ThemeService.GetCurrentTheme()));

        // 不支持亮度调节时，滑条仍然显示，但禁用并给出说明。
        // 直接隐藏会让面板少一块、版式塌掉，用户也不知道为什么没有这项。
        _brightness.Enabled = _brightnessCapable;
        _linkSwitch.Enabled = _brightnessCapable;
        _brightness.Visible = true;
        _brightValue.Visible = true;

        _suppressEvents = false;

        UpdateBrightnessText();
        UpdateStateText();
    }

    private void RefreshNow()
    {
        _timeLabel.Text = DateTime.Now.ToString("HH:mm");
        _dateLabel.Text = FormatDate(DateTime.Now);
        _arc.NowMinute = NowMinute();
        UpdateStateText();
        Invalidate();
    }

    private static int NowMinute()
    {
        DateTime n = DateTime.Now;
        return n.Hour * 60 + n.Minute;
    }

    private static string FormatDate(DateTime d)
    {
        string[] week =
        {
            "周日", "周一", "周二", "周三", "周四", "周五", "周六"
        };
        return $"{d.Month} 月 {d.Day} 日 · {week[(int)d.DayOfWeek]}";
    }

    private string GetNextSwitchText()
    {
        if (_config.Mode != ThemeMode.Auto)
        {
            return "—";
        }
        bool lightNow = _arc.IsNowLight;
        int next = lightNow ? _arc.EndMinute : _arc.StartMinute;
        return ArcControl.FormatMinute(next);
    }

    /// <summary>
    /// 此刻“生效的”主题是不是浅色。
    ///
    /// 三处都要用它：状态徽章文字、徽章配色、标题栏的太阳/月亮图标。
    /// 早先各处都直接用 <c>_arc.IsNowLight</c>（只看时段），固定模式下就会
    /// 出现「徽章说深色、副标题说已锁定为浅色」这种自相矛盾，而且和
    /// 屏幕上真正的主题相反。
    /// </summary>
    private bool ResolveLightNow() => _config.Mode switch
    {
        ThemeMode.Light => true,
        ThemeMode.Dark => false,
        _ => _arc.IsNowLight
    };

    private void UpdateStateText()
    {
        bool lightNow = ResolveLightNow();

        _stateBadge.Text = lightNow ? "浅色" : "深色";
        _stateBadge.Invalidate();

        if (_config.Mode != ThemeMode.Auto)
        {
            _stateSub.Text = _config.Mode == ThemeMode.Light
                ? "已锁定为浅色，不随时间变化"
                : "已锁定为深色，不随时间变化";
        }
        else
        {
            int last = lightNow ? _arc.StartMinute : _arc.EndMinute;
            int since = NowMinute() - last;
            if (since < 0)
            {
                since += 1440;
            }
            int h = since / 60;
            int m = since % 60;
            _stateSub.Text = h > 0 ? $"已持续 {h} 小时 {m} 分" : $"已持续 {m} 分";
        }

        Size s = TextRenderer.MeasureText(_stateSub.Text, _tokens.FontXsPt);
        _stateSub.Size = s;
        _stateSub.Location = new Point(PadX + 56, _stateBadge.Top + 3);

        // 右上角“下次切换”的数值要跟着时段拖动一起变。
        // 固定模式下这块整体隐藏，这里同步维护可见性，
        // 免得用户在自动 ↔ 固定之间来回切换后，右上角残留旧的切换时刻。
        bool showNext = _config.Mode == ThemeMode.Auto;
        _nextCaption.Visible = showNext;
        _nextValue.Visible = showNext;
        _nextValue.Text = GetNextSwitchText();

        // 底栏的时段摘要同样要跟随拖动实时更新，否则拖完松手前看到的还是旧值。
        _footHint.Text = GetLightWindowText();
    }

    private void UpdateBrightnessText()
    {
        _brightValue.Text = $"{_brightness.Value}%";
    }

    // ---------------- 事件 ----------------

    /// <summary>
    /// 保存配置，并把失败**显示出来**。
    ///
    /// 保存失败时界面以前会照常显示新值，用户以为改好了，重启才发现白改。
    /// 这里在底栏左侧就地显示一行克制的提示（不弹模态框、不打断操作），
    /// 下一次保存成功时自动清除。底栏本来就有位置，不需要新增布局。
    /// </summary>
    private void SaveConfig()
    {
        if (ConfigStore.Save(_config))
        {
            _saveFailed = false;
        }
        else
        {
            _saveFailed = true;
        }
        UpdateFooterText();
    }

    private bool _saveFailed;

    /// <summary>
    /// 底栏左侧文字：保存失败时优先报错，否则显示浅色时段。
    ///
    /// 文案刻意压到最短：底栏宽度只有 372 - 20*2 - 56 ≈ 276px，
    /// 塞进完整路径必然被裁掉，而半截路径比不显示更糟。
    /// 详细信息（完整路径 + 异常）已经写进 app.log，这里只给「失败了」这个
    /// 当前用户唯一需要立刻知道的事实。
    /// </summary>
    private void UpdateFooterText()
    {
        if (_saveFailed)
        {
            _footHint.Text = "设置未能保存，详见 app.log";
            _footHint.ForeColor = _tokens.WarmStrong;
            return;
        }
        _footHint.Text = GetLightWindowText();
        _footHint.ForeColor = _tokens.TextMuted;
    }

    private void OnRangeChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }

        // 两个时段字段必须成对更新，且不能被调度器读到中间态。
        // 调度器在线程池上同样走 ConfigStore.Gate 读这一对值。
        lock (ConfigStore.Gate)
        {
            _config.LightStartMinutes = _arc.StartMinute;
            _config.LightEndMinutes = _arc.EndMinute;
            _config.NormalizeRange();
        }

        SaveConfig();
        UpdateStateText();
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnModeChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }
        _config.Mode = (ThemeMode)_segmented.SelectedIndex;
        SaveConfig();
        UpdateStateText();

        // 固定模式立即生效；自动模式交给调度器按时间校正。
        if (_config.Mode == ThemeMode.Light)
        {
            ThemeService.ApplyTheme(AppTheme.Light, _config);
        }
        else if (_config.Mode == ThemeMode.Dark)
        {
            ThemeService.ApplyTheme(AppTheme.Dark, _config);
        }

        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnBrightnessDragged(object? sender, EventArgs e)
    {
        UpdateBrightnessText();
        if (_suppressEvents || !_brightnessCapable)
        {
            return;
        }

        int percent = _brightness.Value;
        BrightnessService.SetBrightness(percent);

        // 记住“当前主题下用户想要的亮度”。
        // 只在手动拖动时记录，自动联动不写回，避免互相覆盖。
        _config.RememberBrightness(ThemeService.GetCurrentTheme(), percent);
        SaveConfig();
        UpdateLinkSubText();
    }

    private void UpdateLinkSubText()
    {
        if (_subLabels.TryGetValue("切换主题时联动亮度#sub", out Label? lbl))
        {
            lbl.Text = GetLinkSubText();
        }
    }

    private void OnStartupChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }
        StartupService.SetEnabled(_startupSwitch.Checked);
        _config.StartWithWindows = StartupService.IsEnabled();
        SaveConfig();
    }

    private void OnLinkChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }
        _config.LinkBrightnessToTheme = _linkSwitch.Checked;
        SaveConfig();
    }

    // ---------------- 显示位置与关闭 ----------------

    /// <summary>贴着托盘图标显示，并保证不超出工作区。</summary>
    public void ShowNearAnchor(Point anchor)
    {
        Screen screen = Screen.FromPoint(anchor);
        Rectangle work = screen.WorkingArea;

        // 先按最终高度算一次位置：高度会随内容变化，所以要 EnsureLayout。
        LayoutChildren();

        int x = anchor.X - Width / 2;
        x = Math.Max(work.Left + 8, Math.Min(x, work.Right - Width - 8));

        int y = anchor.Y - Height - 8;
        if (y < work.Top + 8)
        {
            y = anchor.Y + 8;
        }
        y = Math.Min(y, work.Bottom - Height - 8);

        Location = new Point(x, y);
    }

    public void RefreshFromConfig()
    {
        LoadFromConfig();
        LayoutChildren();
        RefreshNow();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _clockTimer.Start();
        Activate();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        // 延迟关闭而不是立即关：用户可能只是去拖一下亮度滑块再回来。
        _closeTimer.Stop();
        _closeTimer.Start();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _closeTimer.Stop();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        // 关闭按钮只是隐藏，避免反复创建窗口。
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        _clockTimer.Stop();
        _closeTimer.Stop();
        base.OnFormClosing(e);
    }

    private bool IsMouseInside()
    {
        Point p = PointToClient(Cursor.Position);
        return ClientRectangle.Contains(p);
    }

    // ---------------- 鼠标：标题栏关闭按钮 / 底栏退出 / 拖动窗口 ----------------

    private bool _draggingWindow;
    private Point _dragOffset;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (CloseButtonRect.Contains(e.Location))
        {
            Hide();
            return;
        }

        // 底栏「退出」。
        //
        // 这里曾经是 `e.Y >= Height - FootHeight && e.X > Width - PadX - 40`，
        // 而它对应的标签从来没显示过文字 —— 整条底栏右侧是隐形死区，
        // 用户点空白想拖窗口，程序直接退出。
        // 现在点击交给标签自己的 Click 事件处理，命中区与可见文字严格一致。

        // 标题栏空白处可拖动窗口
        if (e.Y < HeadTop + 32 && e.X < Width - PadX - 24)
        {
            _draggingWindow = true;
            _dragOffset = e.Location;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_draggingWindow)
        {
            Point screen = PointToScreen(e.Location);
            Location = new Point(screen.X - _dragOffset.X, screen.Y - _dragOffset.Y);
            return;
        }

        bool overClose = CloseButtonRect.Contains(e.Location);
        if (overClose != _hoverClose)
        {
            _hoverClose = overClose;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _draggingWindow = false;
    }

    /// <summary>
    /// 窗口外观的 Win32 修整。
    ///
    /// 原名 ApplyDarkTitleBar 名不副实：它只设了圆角，从没设置过深色标题栏。
    /// 这个面板是 FormBorderStyle.None 自绘标题栏，根本没有系统标题栏可着色，
    /// 所以「深色标题栏」对这个窗口没有意义。改成如实的名字，
    /// 免得后面的人以为深色外观依赖这里。
    /// </summary>
    private void ApplyWindowChrome()
    {
        // 无边框窗口也用得上：影响阴影与系统绘制的对话框底色。
        try
        {
            Win32.ApplyRoundedCorners(Handle);
        }
        catch
        {
            // 老版本 Windows 不支持圆角，忽略。
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _clockTimer.Dispose();
            _closeTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
