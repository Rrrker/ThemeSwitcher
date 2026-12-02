using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Forms;
using ThemeSwitcher.Models;
using ThemeSwitcher.UI;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher;

/// <summary>
/// 托盘应用主控。
///
/// v1.2 起把“设置窗口 + 亮度弹窗”合并成一个快捷面板：
///   - 左键点托盘图标：开关快捷面板
///   - 右键：只保留真正需要菜单的三项（手动切浅色 / 深色 / 退出）
/// 面板里的所有改动都立即生效并写配置，不再有“保存 / 取消”。
/// </summary>
public sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Config _config;
    private readonly SchedulerService _scheduler;

    private QuickPanelForm? _panel;
    private ContextMenuStrip? _contextMenu;
    private ToolStripMenuItem? _miCurrent;

    public TrayApp(Config config, SchedulerService scheduler)
    {
        _config = config;
        _scheduler = scheduler;

        // 托盘图标创建失败必须说清楚。
        // 之前这里是裸的 new NotifyIcon{...}，一旦出异常（图标无效、Explorer 未就绪等），
        // 表现就是「进程在跑但托盘里什么都没有」，而且日志里一个字都没有。
        try
        {
            Icon icon = LoadAppIcon();
            _notifyIcon = new NotifyIcon
            {
                Icon = icon,
                Visible = true,
                Text = "Theme Switcher"
            };
            Logger.Info($"托盘图标已创建，尺寸 {icon.Width}x{icon.Height}");
        }
        catch (Exception ex)
        {
            Logger.Error("创建托盘图标失败: " + ex);
            throw;
        }

        BuildContextMenu();
        UpdateTooltip();

        _notifyIcon.MouseClick += OnTrayMouseClick;
        _notifyIcon.DoubleClick += (_, _) => ShowPanel();
    }

    // ---------------- 托盘 ----------------

    private void OnTrayMouseClick(object? sender, MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left)
        {
            TogglePanel();
        }
    }

    /// <summary>贴着鼠标（托盘图标）弹出，重复点击则收起。</summary>
    private void TogglePanel()
    {
        if (_panel is { Visible: true })
        {
            _panel.Hide();
            return;
        }
        ShowPanel();
    }

    private void ShowPanel()
    {
        EnsurePanel();

        // 每次显示前重新读一次主题与亮度：用户可能刚在系统设置里改过。
        _panel!.RefreshFromConfig();
        _panel.ShowNearAnchor(Cursor.Position);
        _panel.Show();
        _panel.Activate();
    }

    /// <summary>带 --show-panel 参数启动时，直接把面板开在托盘附近。</summary>
    public void ShowPanelOnStartup()
    {
        Rectangle work = Screen.PrimaryScreen?.WorkingArea ?? Screen.GetWorkingArea(new Point(0, 0));
        ShowPanel();
        // 首次启动时光标可能不在托盘上，兜底把窗口拉到工作区右下角。
        if (_panel is { Visible: true })
        {
            Point target = new(work.Right - _panel.Width - 16, work.Bottom - _panel.Height - 16);
            _panel.Location = target;
        }
    }

    private void EnsurePanel()
    {
        if (_panel is { IsDisposed: false })
        {
            return;
        }

        _panel = new QuickPanelForm(_config);
        _panel.SettingsChanged += (_, _) => _scheduler.OnConfigChanged();
        _panel.ExitRequested += (_, _) => Exit();
        _panel.FormClosed += (_, _) =>
        {
            _panel = null;
            UpdateTooltip();
            RebuildContextMenu();
        };
    }

    // ---------------- 右键菜单 ----------------

    private void BuildContextMenu()
    {
        // 菜单和面板共用一套 token：同一个程序里不再有两副面孔。
        ThemeTokens tokens = ThemeTokens.For(ThemeService.GetCurrentTheme() == AppTheme.Dark);

        var menu = new ContextMenuStrip
        {
            Renderer = new ModernMenuRenderer(tokens),
            Font = tokens.FontSmPt,
            ShowImageMargin = false,
            BackColor = tokens.Surface,
            ForeColor = tokens.Text
        };

        AppTheme current = ThemeService.GetCurrentTheme();
        _miCurrent = new ToolStripMenuItem(
            "当前：" + (current == AppTheme.Light ? "浅色" : "深色"))
        {
            Enabled = false
        };

        menu.Items.Add(_miCurrent);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("打开快捷面板", null, (_, _) => ShowPanel()));
        menu.Items.Add(new ToolStripMenuItem("切换为浅色", null, (_, _) => SwitchTo(AppTheme.Light)));
        menu.Items.Add(new ToolStripMenuItem("切换为深色", null, (_, _) => SwitchTo(AppTheme.Dark)));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => Exit()));

        _notifyIcon.ContextMenuStrip = menu;
        _contextMenu = menu;
    }

    private void SwitchTo(AppTheme theme)
    {
        // 手动切换意味着“别按时间来了”，否则调度器 30 秒内会把它改回去。
        if (_config.Mode == ThemeMode.Auto)
        {
            _config.Mode = theme == AppTheme.Light ? ThemeMode.Light : ThemeMode.Dark;
            // 保存失败要说出来：否则用户以为“已退出自动模式”，
            // 重启后又回到自动，手动选择被悄悄丢掉。
            if (!ConfigStore.Save(_config))
            {
                _notifyIcon.ShowBalloonTip(3000, "Theme Switcher",
                    "设置未能保存，重启后这次选择可能丢失。详见 app.log。",
                    ToolTipIcon.Warning);
            }
            _scheduler.OnConfigChanged();
            Logger.Info($"手动切换为 {theme}，已退出自动模式。");
        }

        if (ThemeService.ApplyTheme(theme, _config))
        {
            _notifyIcon.ShowBalloonTip(1500, "Theme Switcher",
                "已切换为 " + (theme == AppTheme.Light ? "浅色" : "深色") + " 模式",
                ToolTipIcon.Info);
        }

        _panel?.RefreshFromConfig();
        UpdateTooltip();
        RebuildContextMenu();
    }

    private void UpdateTooltip()
    {
        AppTheme current = ThemeService.GetCurrentTheme();
        string mode = _config.Mode switch
        {
            ThemeMode.Light => "固定浅色",
            ThemeMode.Dark => "固定深色",
            _ => "自动"
        };
        // NotifyIcon.Text 上限 63 个字符。
        string text = $"Theme Switcher — {(current == AppTheme.Light ? "浅色" : "深色")}（{mode}）";
        _notifyIcon.Text = text.Length > 63 ? text.Substring(0, 63) : text;
    }

    private void RebuildContextMenu()
    {
        if (_contextMenu == null || _miCurrent == null)
        {
            return;
        }
        ThemeTokens tokens = ThemeTokens.For(ThemeService.GetCurrentTheme() == AppTheme.Dark);
        _contextMenu.BackColor = tokens.Surface;
        _contextMenu.ForeColor = tokens.Text;
        _contextMenu.Renderer = new ModernMenuRenderer(tokens);

        AppTheme current = ThemeService.GetCurrentTheme();
        _miCurrent.Text = "当前：" + (current == AppTheme.Light ? "浅色" : "深色");
    }

    // ---------------- 生命周期 ----------------

    private static Icon LoadAppIcon()
    {
        try
        {
            using Stream? stream = Assembly.GetExecutingAssembly()
                .GetManifestResourceStream("ThemeSwitcher.Assets.app.ico");
            if (stream != null)
            {
                var icon = new Icon(stream, SystemInformation.SmallIconSize);
                Logger.Info($"已加载内置图标，{icon.Width}x{icon.Height}");
                return icon;
            }
            Logger.Warn("程序集里没有内置图标资源，改用自绘图标。");
        }
        catch (Exception ex)
        {
            // 不静默：图标加载失败是「托盘没图标」的常见原因，必须留痕。
            Logger.Warn("加载内置图标失败，改用自绘图标: " + ex.Message);
        }
        return CreateDefaultIcon();
    }

    private static Icon CreateDefaultIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using Graphics g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var dark = new SolidBrush(Color.FromArgb(40, 40, 40)))
        {
            g.FillPie(dark, 2, 2, 28, 28, 90, 180);
        }
        using (var light = new SolidBrush(Color.FromArgb(230, 230, 230)))
        {
            g.FillPie(light, 2, 2, 28, 28, 270, 180);
        }
        g.DrawEllipse(Pens.Gray, 2, 2, 28, 28);

        // Icon.FromHandle 不会接管 HICON 的所有权：句柄归调用方，
        // 必须自己 DestroyIcon，否则每次创建图标都会漏一个 GDI 对象。
        //
        // 做法是先克隆出一份由 Icon 自己持有数据的副本，
        // 再销毁原始句柄。Clone 之后即使原句柄没了，返回的 Icon 依然有效。
        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            Native.Win32.DestroyIcon(hIcon);
        }
    }

    private void Exit()
    {
        // 先停定时器、关窗口，再移除托盘图标，避免退出后留下幽灵图标。
        _scheduler.Stop();
        _panel?.Dispose();
        _panel = null;
        _notifyIcon.Visible = false;
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _notifyIcon.Dispose();
        }
        base.Dispose(disposing);
    }
}
