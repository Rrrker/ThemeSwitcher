using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Models;
using ThemeSwitcher.UI;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher.Forms;

/// <summary>
/// 托盘快捷面板：一屏放完全部设置。
///
/// 纵向节奏（96 DPI 设计像素，运行时全部过 UiScale）：
///   16 顶 → 32 标题行 → 8 → 40 时钟 → 16 日期 / 右列"下次切换" → 12
///   → 24 状态徽章 → 12 → 92 弧线 → 16 → 40 分段 → 16 → 28 亮度
///   → 24 → 32 开关一 → 12 → 48 开关二 → 24 → 44 底栏
///
/// 三类间隙，只用三种：组内 8/12、组间 16/24。上一版是 6/13/20/21/25/27/29/34
/// 混在一起，看不出哪里到哪里是一组 —— 这才是"看起来没设计过"的真正原因。
///
/// 交互要点：
///   1. 弧线两端可拖，改浅色时段，松手吸附 15 分钟并缓动落位；
///   2. 拖动时顶部状态文字、弧上的"现在"点、底栏时段全部实时跟随；
///   3. 拖完松手才写配置；
///   4. 无边框、置顶、失焦延迟关闭（不是立刻关，方便微调）；
///   5. **固定模式下弧线整块降级**（变淡 + 不可交互 + 不画"现在"）：
///      此时时段不参与任何决定，留着它亮着就是在骗人。
/// </summary>
public sealed class QuickPanelForm : Form, IBackdropProvider
{
    private readonly Config _config;

    /// <summary>
    /// 面板自己的配色。**不是** readonly：系统主题变了要整体换一套
    /// （见 <see cref="SyncWithSystemTheme"/>）—— 早先只在构造时读一次，
    /// 于是面板里把模式切成深色、系统也跟着变深，面板却还是浅色那一套。
    /// </summary>
    private ThemeTokens _tokens;

    private readonly ArcControl _arc;
    private readonly SegmentedControl _segmented;
    private readonly SliderControl _brightness;
    private readonly ToggleSwitch _startupSwitch;
    private readonly ToggleSwitch _linkSwitch;
    private readonly ClockText _clock;

    private readonly Label _titleLabel;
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

    /// <summary>
    /// 仅测试用：注入"系统当前是否深色"，让自检不去真改注册表。
    /// 与 AppPaths.OverrideRootForTesting 同一套路。
    /// </summary>
    internal static Func<bool>? SystemIsDarkForTesting;

    private static bool SystemIsDark() =>
        SystemIsDarkForTesting?.Invoke() ?? (ThemeService.GetCurrentTheme() == AppTheme.Dark);

    /// <summary>构造时被强制指定了主题（--render-panel --dark/--light）：此时不跟随系统。</summary>
    private readonly bool _forceTheme;

    private bool _suppressEvents;
    private bool _brightnessCapable;
    private bool _animateOnShow;
    private bool _saveFailed;

    private Rectangle _statusIconRect;
    private Rectangle _closeRect;
    private Rectangle _brightIconRect;
    private bool _hoverClose;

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
        bool dark = forceDark ?? SystemIsDark();
        _forceTheme = forceDark.HasValue;
        _tokens = ThemeTokens.For(dark);

        // DPI 在这里取一次：面板是自绘的，几何常量不会自己缩放（见 UiScale）。
        UiScale.SetDpi(DeviceDpi);

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = _tokens.Surface;
        KeyPreview = true;

        // 宽高都按设计像素 × DPI 给初值：LayoutChildren 会算出最终高度，
        // 但**宽度必须是这里定死的**（面板不随内容伸缩），否则会退化成
        // 窗体默认的 300px 宽，所有基于宽度的计算全错。
        ClientSize = new Size(UiScale.S(ThemeTokens.PanelWidth), UiScale.S(528));

        _closeTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _closeTimer.Tick += (_, _) =>
        {
            _closeTimer.Stop();

            // 窗体可能已经被销毁（退出程序、或用 using 释放的测试窗体），
            // 而计时器还排在队列里。此时 IsMouseInside() 会去 PointToClient →
            // 给已销毁的窗体造句柄 → ObjectDisposedException，
            // 被 Application.ThreadException 接住后弹一个模态框，直接把消息泵卡死。
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (!IsMouseInside() && !ContainsFocus)
            {
                Hide();
            }
        };

        _clockTimer = new System.Windows.Forms.Timer { Interval = 20000 };
        _clockTimer.Tick += (_, _) =>
        {
            if (IsDisposed || Disposing)
            {
                _clockTimer.Stop();
                return;
            }
            RefreshNow();
        };

        // ---- 控件 ----
        _clock = new ClockText(_tokens);
        _titleLabel = MakeLabel();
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
        // 拖动过程中实时刷新徽章 / 下次切换 / 底栏（不落盘）。
        _arc.RangeChanging += (_, _) => UpdateStateText();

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
            _clock, _titleLabel, _dateLabel, _nextCaption, _nextValue, _stateBadge, _stateSub,
            _arc, _segmented, _brightness, _brightValue,
            _startupSwitch, _linkSwitch, _footHint, _exitLabel
        });

        ApplyAccessibility();
        ApplyWindowChrome();
        LoadFromConfig();
        RefreshNow();
        LayoutChildren();
    }

    // ---------------- 无障碍 ----------------

    /// <summary>
    /// 给自绘控件补上可访问名与角色。
    ///
    /// 为什么必须手写：这五个控件都是 Control 派生 + UserPaint，WinForms 拿不到
    /// "这是个开关"这类信息，Narrator 读过去就是一片空白。视觉清爽不能拿可访问性换。
    /// </summary>
    private void ApplyAccessibility()
    {
        _segmented.AccessibleName = "主题模式";
        _segmented.AccessibleDescription = "浅色 / 自动 / 深色，左右方向键切换";
        _segmented.AccessibleRole = AccessibleRole.RadioButton;

        _arc.AccessibleName = "浅色时段";
        _arc.AccessibleDescription = "方向键调整结束时刻，按住 Ctrl 调整开始时刻，Shift 加快";
        _arc.AccessibleRole = AccessibleRole.Slider;

        _brightness.AccessibleName = "屏幕亮度";
        _brightness.AccessibleRole = AccessibleRole.Slider;

        _startupSwitch.AccessibleName = "开机自启动";
        _startupSwitch.AccessibleRole = AccessibleRole.CheckButton;

        _linkSwitch.AccessibleName = "切换主题时联动亮度";
        _linkSwitch.AccessibleRole = AccessibleRole.CheckButton;

        // 显式 Tab 顺序：主题模式 → 时段 → 亮度 → 两个开关。
        // 不写的话顺序取决于控件加入集合的先后，改版时很容易变成"Tab 跳得莫名其妙"。
        _segmented.TabIndex = 0;
        _arc.TabIndex = 1;
        _brightness.TabIndex = 2;
        _startupSwitch.TabIndex = 3;
        _linkSwitch.TabIndex = 4;
    }

    // ---------------- 尺寸与布局 ----------------

    private void LayoutChildren()
    {
        // 宽度以设计常量为准（不是读当前 ClientSize）：面板宽度固定，
        // 高度才随内容算，这样反复重排也不会因为上一轮的宽度漂移。
        int w = UiScale.S(ThemeTokens.PanelWidth);
        int pad = UiScale.S(ThemeTokens.PadX);
        int innerW = w - pad * 2;

        // ---- 标题行：状态图标 16 / 关闭 32，共用一条中心线 y=32 ----
        _statusIconRect = new Rectangle(pad, UiScale.S(16), UiScale.S(16), UiScale.S(16));
        _closeRect = new Rectangle(
            w - pad - UiScale.S(32), UiScale.S(8), UiScale.S(32), UiScale.S(32));

        // 标题：和状态图标同一行（不额外占高度），点明"这是哪个工具的面板"。
        _titleLabel.Text = "ThemeSwitcher";
        _titleLabel.Font = _tokens.FontSmPt;
        _titleLabel.ForeColor = _tokens.Text2;
        _titleLabel.AutoSize = true;
        // 禁用后鼠标落到窗体上：标题文字那一段也要能拖窗口
        // （Label 会自己吃掉 WM_LBUTTONDOWN —— 底栏「退出」踩过同一个坑）。
        _titleLabel.Enabled = false;
        _titleLabel.Location = new Point(
            _statusIconRect.Right + UiScale.S(8),
            _statusIconRect.Y + (_statusIconRect.Height - _titleLabel.Height) / 2);

        // ---- 时钟 + 日期（左列）----
        int clockTop = UiScale.S(48);
        _clock.Location = new Point(pad, clockTop);
        // 宽度给足但不与右列相撞；内部左对齐，所以多宽都不影响位置。
        _clock.Size = new Size(Math.Max(UiScale.S(80), innerW - UiScale.S(96)), UiScale.S(40));

        int dateTop = UiScale.S(88);
        _dateLabel.Font = _tokens.FontXsPt;
        _dateLabel.ForeColor = _tokens.TextMuted;
        _dateLabel.Text = FormatDate(DateTime.Now);
        _dateLabel.Location = new Point(pad, dateTop);
        _dateLabel.Size = TextRenderer.MeasureText(_dateLabel.Text, _tokens.FontXsPt);

        // ---- 右列"下次切换"：两行，底边与日期对齐 ----
        // 固定浅色 / 深色下这块没有意义（模式已锁定，不存在"下次切换"），整块隐藏。
        bool showNext = _config.Mode == ThemeMode.Auto;

        _nextCaption.Text = "下次切换";
        _nextCaption.Font = _tokens.FontXsPt;
        _nextCaption.ForeColor = _tokens.TextMuted;
        _nextCaption.TextAlign = ContentAlignment.TopRight;
        _nextCaption.AutoSize = false;

        _nextValue.Text = GetNextSwitchText();
        _nextValue.Font = _tokens.FontLgPt;
        _nextValue.ForeColor = _tokens.Text;
        _nextValue.TextAlign = ContentAlignment.TopRight;
        _nextValue.AutoSize = false;

        Size capSize = TextRenderer.MeasureText(_nextCaption.Text, _tokens.FontXsPt);
        Size valSize = TextRenderer.MeasureText(_nextValue.Text, _tokens.FontLgPt);
        int colW = Math.Max(capSize.Width, valSize.Width);

        int dateBottom = dateTop + _dateLabel.Height;
        int valTop = dateBottom - valSize.Height;
        int capTop = valTop - UiScale.S(4) - capSize.Height;

        _nextCaption.Size = new Size(colW, capSize.Height);
        _nextCaption.Location = new Point(w - pad - colW, capTop);
        _nextCaption.Visible = showNext;

        _nextValue.Size = new Size(colW, valSize.Height);
        _nextValue.Location = new Point(w - pad - colW, valTop);
        _nextValue.Visible = showNext;

        // ---- 状态徽章 + 一行说明 ----
        int badgeTop = UiScale.S(116);
        _stateBadge.Font = _tokens.FontXsBoldPt;
        _stateBadge.Size = new Size(UiScale.S(52), UiScale.S(24));
        _stateBadge.Location = new Point(pad, badgeTop);
        _stateBadge.BackColor = Color.Transparent;

        // 必须先解绑再绑：LayoutChildren 会被构造、RefreshFromConfig()、
        // ShowNearAnchor() 反复调用，裸 `+=` 会累积订阅，一次重绘触发 N 次绘制。
        _stateBadge.Paint -= PaintBadge;
        _stateBadge.Paint += PaintBadge;

        _stateSub.Font = _tokens.FontXsPt;
        _stateSub.ForeColor = _tokens.TextMuted;
        _stateSub.TextAlign = ContentAlignment.MiddleLeft;
        _stateSub.AutoSize = false;
        _stateSub.Location = new Point(
            pad + _stateBadge.Width + UiScale.S(12),
            badgeTop);
        _stateSub.Size = new Size(innerW - _stateBadge.Width - UiScale.S(12), _stateBadge.Height);

        // ---- 弧线 ----
        // 控件比正文宽 12px：弧线两端的刻度文字是"居中在小端点上"的，
        // 这样 00 和 24 刚好落在正文左右边线上，不会探出去。
        _arc.Font = _tokens.FontXsPt;
        _arc.Location = new Point(pad - UiScale.S(6), UiScale.S(152));
        _arc.Size = new Size(innerW + UiScale.S(12), UiScale.S(92));
        _arc.NowMinute = NowMinute();

        // ---- 分段控件 ----
        _segmented.Location = new Point(pad, UiScale.S(260));
        _segmented.Size = new Size(innerW, UiScale.S(40));

        // ---- 亮度 ----
        int brightTop = UiScale.S(316);
        _brightIconRect = new Rectangle(
            pad, brightTop + (UiScale.S(28) - UiScale.S(16)) / 2, UiScale.S(16), UiScale.S(16));
        _brightness.Location = new Point(pad + UiScale.S(26), brightTop);
        _brightness.Size = new Size(innerW - UiScale.S(26) - UiScale.S(56), UiScale.S(28));

        _brightValue.Font = _tokens.FontSmPt;
        _brightValue.ForeColor = _tokens.Text;
        _brightValue.TextAlign = ContentAlignment.MiddleRight;
        _brightValue.Location = new Point(w - pad - UiScale.S(56), brightTop + UiScale.S(5));
        _brightValue.Size = new Size(UiScale.S(56), UiScale.S(18));

        // ---- 开关行 ----
        // 「开机自启动」不带副标题：开关本身就是它的全部含义，
        // 用户不需要被告知"会进托盘、不弹窗"。
        // 联动亮度那一行保留副标题，因为它承载的是**状态**（两个主题各自记住的亮度），
        // 不是操作说明。
        int y = UiScale.S(368);
        y += LayoutSwitchRow(_startupSwitch, "开机自启动", null, y);
        y += UiScale.S(12);
        y += LayoutSwitchRow(_linkSwitch, "切换主题时联动亮度", GetLinkSubText(), y);

        // ---- 底栏 ----
        int footTop = y + UiScale.S(24);
        int footH = UiScale.S(44);

        _footHint.Font = _tokens.FontXsPt;
        _footHint.ForeColor = _tokens.TextMuted;
        _footHint.TextAlign = ContentAlignment.MiddleLeft;
        _footHint.AutoSize = false;          // 关掉 AutoSize，否则文字一长就压到右边「退出」
        _footHint.Location = new Point(pad, footTop + (footH - UiScale.S(16)) / 2);
        _footHint.Size = new Size(innerW - UiScale.S(56), UiScale.S(16));

        _exitLabel.Text = "退出";
        _exitLabel.Font = _tokens.FontSmPt;
        _exitLabel.ForeColor = _tokens.Text2;
        _exitLabel.TextAlign = ContentAlignment.MiddleRight;
        _exitLabel.AutoSize = false;         // 同上：显式尺寸才和命中区一致
        _exitLabel.Cursor = Cursors.Hand;
        _exitLabel.Location = new Point(
            w - pad - UiScale.S(48), footTop + (footH - UiScale.S(20)) / 2);
        _exitLabel.Size = new Size(UiScale.S(48), UiScale.S(20));

        // 底栏文字由 UpdateStateText()/UpdateFooterText() 决定（固定模式下是空的），
        // 这里不要顺手再写一遍时段 —— 否则"固定模式不显示时段"会被下一次布局覆盖掉。

        // 标签会自己接收鼠标事件，窗体的 OnMouseDown 收不到，
        // 所以「退出」的点击必须挂在标签上。
        // 标签自己会接管鼠标消息，窗体的 OnMouseMove 在它上面根本不会触发 ——
        // 所以 hover 必须挂在标签自己的事件上（点击同理）。
        _exitLabel.Click -= OnExitLabelClick;
        _exitLabel.Click += OnExitLabelClick;
        _exitLabel.MouseEnter -= OnExitLabelEnter;
        _exitLabel.MouseEnter += OnExitLabelEnter;
        _exitLabel.MouseLeave -= OnExitLabelLeave;
        _exitLabel.MouseLeave += OnExitLabelLeave;

        // 底栏高度固定，但内容高度随内容变化 —— 这里一次性定最终高度，
        // 不在 Show() 之后再改（改高度会让窗口闪一下）。
        ClientSize = new Size(w, footTop + footH);

        Invalidate();
    }

    private void OnExitLabelClick(object? sender, EventArgs e) =>
        ExitRequested?.Invoke(this, EventArgs.Empty);

    private void OnExitLabelEnter(object? sender, EventArgs e) =>
        Anim.FromTo(this, "exitHover", 0f, 1f, Anim.Fast,
            apply: v => _exitLabel.ForeColor = Blend(_tokens.Text2, _tokens.Text, v));

    private void OnExitLabelLeave(object? sender, EventArgs e) =>
        Anim.FromTo(this, "exitHover", 1f, 0f, Anim.Fast,
            apply: v => _exitLabel.ForeColor = Blend(_tokens.Text2, _tokens.Text, v));

    /// <summary>
    /// 仅测试用：暴露状态徽章控件。
    ///
    /// 为什么需要：徽章文字是「浅色」/「深色」，而面板里还有别的 Label
    /// 也包含这两个词。按文字递归查找会拿错控件，导致断言在错的控件上跑。
    /// </summary>
    internal Control StateBadgeForTesting => _stateBadge;

    /// <summary>底栏左侧文字：浅色时段的确切起止。</summary>
    private string GetLightWindowText() =>
        $"浅色 {ArcControl.FormatMinute(_arc.StartMinute)} – {ArcControl.FormatMinute(_arc.EndMinute)}";

    /// <summary>
    /// 摆一行「标题 + 可选副标题 + 开关」，返回这一行的高度。
    ///
    /// 行高由文本实测高度决定（而不是写死），这样 DPI 变化、文案变长都不会截字。
    /// <paramref name="subtitle"/> 为 null 时只摆标题，副标题控件隐藏而不是留空。
    /// </summary>
    private int LayoutSwitchRow(ToggleSwitch sw, string title, string? subtitle, int top)
    {
        int pad = UiScale.S(ThemeTokens.PadX);
        Size ts = TextRenderer.MeasureText(title, _tokens.FontSmPt);
        bool hasSub = !string.IsNullOrEmpty(subtitle);
        Size ss = hasSub
            ? TextRenderer.MeasureText(subtitle!, _tokens.FontXsPt)
            : Size.Empty;

        int contentH = hasSub ? ts.Height + UiScale.S(2) + ss.Height : ts.Height;
        int rowH = contentH + UiScale.S(12);

        int titleTop = top + (rowH - contentH) / 2;
        int subTop = titleTop + ts.Height + UiScale.S(2);

        var titleLbl = GetOrCreateSubLabel(title);
        titleLbl.Font = _tokens.FontSmPt;
        titleLbl.ForeColor = _tokens.Text2;
        titleLbl.Text = title;
        titleLbl.Location = new Point(pad, titleTop);
        titleLbl.Size = ts;

        var subLbl = GetOrCreateSubLabel(title + "#sub");
        subLbl.Font = _tokens.FontXsPt;
        subLbl.ForeColor = _tokens.TextMuted;
        subLbl.Text = subtitle ?? string.Empty;
        subLbl.Visible = hasSub;
        if (hasSub)
        {
            subLbl.Location = new Point(pad, subTop);
            subLbl.Size = ss;
        }

        // 开关靠右，在整行里垂直居中。
        sw.Location = new Point(
            UiScale.S(ThemeTokens.PanelWidth) - pad - sw.Width,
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
    /// </summary>
    private Label MakeLabel() => new TransparentLabel { AutoSize = true };

    /// <summary>生来就支持透明背景的 Label。</summary>
    private sealed class TransparentLabel : Label
    {
        public TransparentLabel()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor
                   | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
        }
    }

    /// <summary>
    /// 联动亮度开关下方的副标题。
    ///
    /// 两种情况性质完全不同，不能混为一谈：
    ///   - 显示器不支持 → 这是**状态**，用户必须知道，且要知道为什么开关是灰的；
    ///   - 支持 → 显示两个主题各自记住的亮度（也是状态，不是说明）。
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

        // 关键：childBounds 是**父坐标**，而这个 Graphics 的原点已经在子控件左上角。
        // 直接 FillRectangle(g, childBounds) 会画到控件画面之外（实测一个像素都上不去，
        // 只是被 WinForms 的"透明背景让父窗体重绘"兜住了）。这里先把坐标系平移回父坐标，
        // 用父坐标里的矩形填一次，由裁剪把多余部分去掉。
        System.Drawing.Drawing2D.GraphicsState state = g.Save();
        g.TranslateTransform(Bounds.X, Bounds.Y);
        g.FillRectangle(brush, childBounds);
        g.Restore(state);
    }

    // ---------------- 绘制外壳 ----------------

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        // 背景渐变：上浅下深，模拟 Mica 的层次（同一色相内的明度变化，不是彩色渐变）。
        using (var brush = new LinearGradientBrush(
            ClientRectangle, _tokens.Surface, _tokens.Bg, LinearGradientMode.Vertical))
        {
            g.FillRectangle(brush, ClientRectangle);
        }

        // ---- 标题栏：左=状态图标，右=关闭 ----
        DrawStatusIcon(g);
        DrawCloseButton(g);

        // ---- 亮度滑条左侧的太阳图标 ----
        UiIcons.Sun(g, _brightIconRect, _tokens.Text2);

        // ---- 分隔线与底栏底色 ----
        int footTop = Height - UiScale.S(44);
        using (var linePen = new Pen(_tokens.Line, 1f))
        {
            g.DrawLine(linePen, 0, footTop, Width, footTop);
        }
        using (var footBrush = new SolidBrush(_tokens.SurfaceSunk))
        {
            g.FillRectangle(footBrush, 0, footTop + 1, Width, Height - footTop - 1);
        }

        // ---- 外描边（画在最后，压住底栏和圆角）----
        using (GraphicsPath path = UiGeometry.RoundedRect(
            new Rectangle(0, 0, Width - 1, Height - 1), UiScale.S(ThemeTokens.RadiusWindow)))
        using (var pen = new Pen(_tokens.LineStrong, 1f))
        {
            g.DrawPath(pen, path);
        }
    }

    /// <summary>
    /// 左上角状态图标：白天是太阳（暖色），夜里是月亮（次要文字色）。
    ///
    /// 这里刻意**不用** Accent：它不可点击，用交互色会让人以为能点。
    /// 图标本身已经说明了"现在是白天还是夜里"，不需要再补文字。
    /// </summary>
    private void DrawStatusIcon(Graphics g)
    {
        bool lightNow = ResolveLightNow();
        Rectangle r = _statusIconRect;
        // 用中性文字色而不是暖色：这一屏的暖色只属于"白天那一段光"（弧线 + 徽章）。
        // 图标靠"太阳/月亮"的形状说明状态，不需要再借颜色，否则顶上会有三处暖色抢戏。
        if (lightNow)
        {
            UiIcons.Sun(g, r, _tokens.Text2);
        }
        else
        {
            UiIcons.Moon(g, r, _tokens.Text2);
        }
    }

    private void DrawCloseButton(Graphics g)
    {
        float hover = Anim.Get(this, "closeHover", _hoverClose ? 1f : 0f);
        Color c = Blend(_tokens.TextMuted, _tokens.Text, hover);
        int size = UiScale.S(16);
        var box = new Rectangle(
            _closeRect.X + (_closeRect.Width - size) / 2,
            _closeRect.Y + (_closeRect.Height - size) / 2,
            size, size);

        // 悬停时给一个圆形底色，命中区 32×32 才有存在感。
        if (hover > 0.01f)
        {
            using var halo = new SolidBrush(Color.FromArgb((int)(18 * hover), _tokens.Text));
            int d = _closeRect.Height - UiScale.S(4);
            g.FillEllipse(halo,
                _closeRect.X + (_closeRect.Width - d) / 2f,
                _closeRect.Y + (_closeRect.Height - d) / 2f, d, d);
        }

        UiIcons.Close(g, box, c);
    }

    private void PaintBadge(object? sender, PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        // 配色必须和徽章文字用同一个判断（见 ResolveLightNow），
        // 否则固定模式下会出现「文字说浅色、配色却是深色的蓝」这种撕裂。
        // 状态切换时用 140ms 把配色插值过去（文字换得比底色快会像闪一下）。
        float t = Anim.Get(_stateBadge, "badge", ResolveLightNow() ? 1f : 0f);

        Color fill = Blend(_tokens.AccentSoft, _tokens.WarmSoft, t);
        Color line = Blend(_tokens.AccentLine, _tokens.WarmLine, t);
        Color fg = Blend(_tokens.AccentText, _tokens.WarmStrong, t);

        int radius = UiScale.S(ThemeTokens.RadiusChip);
        using (GraphicsPath path = UiGeometry.RoundedRect(
            new Rectangle(0, 0, _stateBadge.Width - 1, _stateBadge.Height - 1), radius))
        using (var b = new SolidBrush(fill))
        using (var p = new Pen(line, 1f))
        {
            g.FillPath(b, path);
            g.DrawPath(p, path);
        }

        // 用 TextRenderer（GDI）而不是 Graphics.DrawString（GDI+）画文字：
        // GDI+ 的小字号中文会糊成一团，而同一面板里其它文字都走 GDI。
        // 居中标志必须配合矩形边界，传 Point 会被忽略并裁掉。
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

    /// <summary>线性插值两个颜色（alpha 取较高者，实色之间插值不透明）。</summary>
    private static Color Blend(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        if (t <= 0.001f)
        {
            return a;
        }
        if (t >= 0.999f)
        {
            return b;
        }
        return Color.FromArgb(
            Math.Max(a.A, b.A),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    // ---------------- 数据绑定 ----------------

    private void LoadFromConfig()
    {
        _suppressEvents = true;

        // 必须一次性设置：分别赋 Start / End 时，两个 setter 会拿对方的
        // **旧**值互相夹取，把 22:00–24:00 这种合法配置压成 17:00。
        _arc.SetRange(_config.LightStartMinutes, _config.LightEndMinutes);
        _segmented.SelectedIndex = (int)_config.Mode;
        _linkSwitch.SetCheckedSilent(_config.LinkBrightnessToTheme);
        _startupSwitch.SetCheckedSilent(_config.StartWithWindows);

        _brightnessCapable = BrightnessService.Detect() != BrightnessCapability.Unsupported;
        int? current = _brightnessCapable ? BrightnessService.GetBrightness() : null;
        // 回退值按"面板自己正在用的主题"取，而不是系统当前主题：
        // 否则 --render-panel --light 在深色机器上会显示深色那份亮度，两版截图对不上。
        _brightness.SetValueSilent(current
            ?? _config.GetBrightnessFor(_tokens.IsDark ? AppTheme.Dark : AppTheme.Light));

        // 不支持亮度调节时，滑条仍然显示，但禁用并给出说明。
        // 直接隐藏会让面板少一块、版式塌掉，用户也不知道为什么没有这项。
        _brightness.Enabled = _brightnessCapable;
        _linkSwitch.Enabled = _brightnessCapable;

        _suppressEvents = false;

        UpdateBrightnessText();
        UpdateStateText();
    }

    private void RefreshNow()
    {
        _clock.Text = DateTime.Now.ToString("HH:mm");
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

    /// <summary>
    /// 日期：「11月7日 · 周六」。
    ///
    /// 中文里数字与单位之间不留空格（那是西文的排版习惯），
    /// 上一版写成「11 月 7 日」，和同一屏的「45%」「18:00」不是一个体系。
    /// </summary>
    private static string FormatDate(DateTime d)
    {
        string[] week =
        {
            "周日", "周一", "周二", "周三", "周四", "周五", "周六"
        };
        return $"{d.Month}月{d.Day}日 · {week[(int)d.DayOfWeek]}";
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
    /// 三处都要用它：状态徽章文字、徽章配色、左上角图标。
    /// 早先各处都直接用 <c>_arc.IsNowLight</c>（只看时段），固定模式下就会
    /// 出现「徽章说深色、副标题说已锁定为浅色」这种自相矛盾。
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

        // 徽章文字与配色一起变：先让底色插值过去，文字随之切换。
        if (_stateBadge.Text != (lightNow ? "浅色" : "深色"))
        {
            float from = Anim.Get(_stateBadge, "badge", lightNow ? 0f : 1f);
            _stateBadge.Text = lightNow ? "浅色" : "深色";
            Anim.FromTo(_stateBadge, "badge", from, lightNow ? 1f : 0f, Anim.Slow);
        }
        _stateBadge.Invalidate();

        if (_config.Mode != ThemeMode.Auto)
        {
            // 固定模式不再多写一句「已锁定为某某，不随时间变化」：
            // 徽章说浅色、分段选中浅色，第三遍是纯噪音。
            // 但这条信息确实影响"下一步点哪里"，所以用**弧线降级**表达：
            // 时段不参与决定时，那段光变淡、不可拖、不画"现在"。
            _stateSub.Text = string.Empty;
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
            _stateSub.Text = h > 0 ? $"已持续 {h}小时{m}分" : $"已持续 {m}分";
        }

        _stateSub.Visible = _stateSub.Text.Length > 0;

        // 固定模式：弧线整块降级（变淡 + 不可交互 + 手柄与"现在"都不画）。
        bool arcActive = _config.Mode == ThemeMode.Auto;
        if (_arc.Enabled != arcActive)
        {
            _arc.Enabled = arcActive;
            _arc.Invalidate();
        }

        // 右上角"下次切换"的数值要跟着时段拖动一起变。
        bool showNext = _config.Mode == ThemeMode.Auto;
        _nextCaption.Visible = showNext;
        _nextValue.Visible = showNext;
        _nextValue.Text = GetNextSwitchText();

        // 底栏左侧统一交给 UpdateFooterText()：那里才知道"上一次保存有没有失败"。
        // 早先这里直接写时段，会把失败提示在同一轮里覆盖掉（文字变成时段、
        // 颜色还留着警告色，看起来像"时段出错了"）。
        UpdateFooterText();

        _arc.AccessibleDescription = arcActive
            ? "方向键调整结束时刻，按住 Ctrl 调整开始时刻，Shift 加快"
            : "自动模式已关闭，当前时段不生效";
    }

    private void UpdateBrightnessText()
    {
        _brightValue.Text = $"{_brightness.Value}%";
        _brightness.AccessibleDescription = _brightValue.Text;
    }

    // ---------------- 事件 ----------------

    /// <summary>
    /// 保存配置，并把失败**显示出来**。
    ///
    /// 保存失败时界面以前会照常显示新值，用户以为改好了，重启才发现白改。
    /// 这里在底栏左侧就地显示一行克制的提示（不弹模态框、不打断操作），
    /// 下一次保存成功时自动清除。
    /// </summary>
    private void SaveConfig()
    {
        _saveFailed = !ConfigStore.Save(_config);
        UpdateFooterText();
    }

    /// <summary>
    /// 底栏左侧文字：保存失败时优先报错，否则显示浅色时段。
    ///
    /// 文案刻意压到最短：底栏可用宽度约 276px，塞进完整路径必然被裁掉，
    /// 而半截路径比不显示更糟。详细信息已经写进 app.log。
    /// </summary>
    private void UpdateFooterText()
    {
        if (_saveFailed)
        {
            _footHint.Text = "设置未能保存，详见 app.log";
            _footHint.ForeColor = _tokens.WarmStrong;
            return;
        }
        _footHint.Text = _config.Mode == ThemeMode.Auto ? GetLightWindowText() : string.Empty;
        _footHint.ForeColor = _tokens.TextMuted;
    }

    private void OnRangeChanged(object? sender, EventArgs e)
    {
        if (_suppressEvents)
        {
            return;
        }

        // 两个时段字段必须成对更新，且不能被调度器读到中间态。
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

        // 记住“当前主题下用户想要的亮度”。只在手动拖动时记录，自动联动不写回。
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

        // 真实弹出时才走进场动效。离屏渲染（--render-panel）直接用 Show()，
        // 不会设这个标记，于是截图里永远是最终状态，不会被半透明的中间帧干扰。
        // 注意：这里**只**设标记，不要把 Opacity 设成 0 —— 淡入的起点由
        // OnVisibleChanged 负责，否则一旦那边没跑到，窗口就永久全透明。
        _animateOnShow = true;
    }

    public void RefreshFromConfig()
    {
        // 广播是会丢的：ThemeService 用 SendMessageTimeout(500ms) 从线程池发，
        // UI 线程忙、别的窗口挂起都会超时丢弃。所以**每次打开面板都自己对齐一次**，
        // 而不是假设"上次切换时收到的那条 WM_SETTINGCHANGE 一定到了"。
        SyncWithSystemTheme();

        LoadFromConfig();
        LayoutChildren();
        RefreshNow();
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

    /// <summary>
    /// 面板每一次显示 / 收起都在这里处理。
    ///
    /// 为什么不用 OnShown：<c>Shown</c> 只在窗体**首次显示**时触发一次。
    /// 之前把"淡入起点"和"开始走时钟"挂在 OnShown 上，于是第一次打开正常，
    /// 收起后再点托盘图标 —— 面板其实显示了，但 Opacity 仍是 0（ShowNearAnchor 里
    /// 设的），整块完全透明，看起来就是"点图标没反应"；时钟也停在收起前的时刻。
    /// Visible 变化则是每次都发生的，这才是可靠的位置。
    /// </summary>
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);

        if (Visible)
        {
            // 每次打开都按当前系统状态刷新：时间、徽章、"下次切换"都要是此刻的。
            RefreshNow();
            _clockTimer.Start();

            // 不给任何控件抢初始焦点：一打开就在弧线两端各套一个焦点环，
            // 看起来像"两端被选中了"。第一次 Tab 才进入控件（顺序见 ApplyAccessibility）。
            ActiveControl = null;

            if (_animateOnShow)
            {
                // 淡入 120ms。整个程序只允许这一处"入场"。
                // 从 0 起（而不是从当前值起），这样万一上一次被打断也不会卡在半透明。
                _animateOnShow = false;
                Opacity = 0;
                Anim.FromTo(this, "fade", 0f, 1f, Anim.Normal, apply: v => Opacity = v);
            }
            else
            {
                Opacity = 1;
            }
            return;
        }

        // 隐藏时把透明度复位：否则下一次淡入会从"上次打断的位置"开始。
        Opacity = 1;

        // 收起后两个计时器都没有意义：20 秒刷时间、1.5 秒判失焦都不需要了。
        // 留着它们还会在窗体销毁后被排到队列里，回调再去碰已销毁的对象。
        _clockTimer.Stop();
        _closeTimer.Stop();
    }

    private bool IsMouseInside()
    {
        Point p = PointToClient(Cursor.Position);
        return ClientRectangle.Contains(p);
    }

    // ---------------- 鼠标：标题栏关闭按钮 / 拖动窗口 ----------------

    private bool _draggingWindow;
    private Point _dragOffset;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);

        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (_closeRect.Contains(e.Location))
        {
            Hide();
            return;
        }

        // 底栏「退出」由标签自己的 Click 处理，这里不再按坐标猜命中区。
        // 标题栏空白处可拖动窗口。
        int titleBottom = UiScale.S(40);
        if (e.Y < titleBottom && e.X < Width - UiScale.S(ThemeTokens.PadX) - UiScale.S(24))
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

        bool overClose = _closeRect.Contains(e.Location);
        if (overClose != _hoverClose)
        {
            _hoverClose = overClose;
            Anim.FromTo(this, "closeHover", overClose ? 0f : 1f, overClose ? 1f : 0f, Anim.Fast);
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _draggingWindow = false;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }

    /// <summary>
    /// 换屏 / 改缩放：Windows 发 WM_DPICHANGED，这里重排并按系统建议的新矩形落位。
    ///
    /// 不做这一步的后果：把面板拖到 150% 的副屏上，字号瞬间变大而间距不变，
    /// 文字会顶出控件。
    /// </summary>
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x001A /* WM_SETTINGCHANGE */)
        {
            // 两件事都可能刚变：系统的"动画效果"开关、以及系统深浅色主题。
            // 后者是本程序自己写的（切换模式会广播 WM_SETTINGCHANGE），
            // 所以面板必须跟着换色，否则会出现"选了深色、面板还是白的"。
            Anim.InvalidateMotionCache();
            SyncWithSystemTheme();
        }

        if (m.Msg == 0x02E0 /* WM_DPICHANGED */)
        {
            int dpi = (int)((long)m.WParam & 0xFFFF);
            UiScale.SetDpi(dpi);
            LayoutChildren();

            // lParam 指向系统建议的新窗口矩形（Win32 RECT = 左上右下四个 int）。
            // 不能直接按 Rectangle 解析：Rectangle 的第 3/4 个字段是 Width/Height，
            // 那样会把"右边界"当成宽度，窗口瞬间被拉成巨大的尺寸。
            try
            {
                if (m.LParam != IntPtr.Zero)
                {
                    var r = System.Runtime.InteropServices.Marshal.PtrToStructure<
                        Native.Win32.RECT>(m.LParam);
                    Bounds = new Rectangle(
                        r.Left, r.Top, Math.Max(1, r.Right - r.Left), Math.Max(1, r.Bottom - r.Top));
                    LayoutChildren();
                }
            }
            catch
            {
                // 拿不到建议矩形就只按新 DPI 重排，位置保持不动。
            }
        }
    }

    /// <summary>
    /// 让面板自己的配色跟上系统当前的深浅色。
    ///
    /// 触发来源：WM_SETTINGCHANGE。本程序切模式时正是通过写注册表 + 广播这条消息
    /// 改系统主题的，于是"点了深色 → 系统变深 → 面板跟着变深"是同一个流程。
    /// 判断用 IsDark 比较，没变就什么都不做（这条消息很吵，会被各种设置触发）。
    /// </summary>
    /// <summary>
    /// 仅测试用：走一次"系统主题变了"的处理。
    ///
    /// 为什么不靠反射投递 WM_SETTINGCHANGE：手工构造 Message 再调 WndProc 会绕过
    /// WinForms 对消息的正常分派（那次尝试直接把自检进程卡死在 DoEvents 里，
    /// 查了很久）。这里直接调同一个方法，测的是真正会被执行的逻辑；
    /// 而"收到 WM_SETTINGCHANGE 就调它"本身只有一行，靠代码评审守。
    /// </summary>
    internal void ApplySystemThemeChangeForTesting() => SyncWithSystemTheme();

    private void SyncWithSystemTheme()
    {
        if (_forceTheme)
        {
            // 离屏渲染用 --dark/--light 钉死了配色，不能被系统消息改写。
            return;
        }

        bool dark = SystemIsDark();
        if (dark == _tokens.IsDark)
        {
            return;
        }

        _tokens = ThemeTokens.For(dark);
        BackColor = _tokens.Surface;

        // 自绘控件各自持有一份 token 引用，必须逐个换。
        _clock.Tokens = _tokens;
        _arc.Tokens = _tokens;
        _segmented.Tokens = _tokens;
        _brightness.Tokens = _tokens;
        _startupSwitch.Tokens = _tokens;
        _linkSwitch.Tokens = _tokens;

        // 文字颜色、字号在布局里统一上色，重排一遍最省事也最不会漏。
        LayoutChildren();
        UpdateStateText();
        UpdateFooterText();
        RefreshNow();
        Invalidate(true);
    }

    /// <summary>
    /// 窗口外观的 Win32 修整：只负责圆角（无边框窗口没有系统标题栏可着色）。
    /// </summary>
    private void ApplyWindowChrome()
    {
        try
        {
            Native.Win32.ApplyRoundedCorners(Handle);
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
