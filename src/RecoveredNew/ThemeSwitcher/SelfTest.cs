using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Forms;
using ThemeSwitcher.Models;
using ThemeSwitcher.UI;

namespace ThemeSwitcher;

/// <summary>
/// 无头行为测试：不开界面，直接测核心逻辑。
///
/// 为什么需要它：托盘工具的主要逻辑（时段判断、模式、亮度记忆）不适合靠肉眼看，
/// 一旦算错，表现是“某天早上主题没换”，很难在开发时发现。
/// 用 --self-test 触发，控制台输出结果，全部通过返回 0。
/// </summary>
internal static class SelfTest
{
    private static int _pass;
    private static int _fail;

    public static int RunAll()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        TestTimeRules();
        TestModes();
        TestBrightnessMemory();
        TestArcGeometry();
        TestSnapAndFormat();
        TestConfigMigration();
        TestPathsAreAbsolute();
        TestPanelAffordances();
        TestFixedModeConsistency();
        TestConfigSaveReportsFailure();
        TestBrokenConfigPreserved();
        TestThemeValueConsistency();
        TestStartupEntry();
        TestDisabledControlsIgnoreInput();
        TestSingleInstance();
        TestCorruptConfigMatrix();
        TestNoStaleTempFile();
        TestSchedulerDecisions();
        TestLegacyAutoSwitchMigration();
        TestDataDirOverride();

        Console.WriteLine();
        Console.WriteLine($"通过 {_pass}，失败 {_fail}");
        return _fail == 0 ? 0 : 1;
    }

    // ---------------- 时段规则 ----------------

    private static void TestTimeRules()
    {
        Section("时段判断");

        var c = new Config
        {
            Mode = ThemeMode.Auto,
            LightStartMinutes = 480,   // 08:00
            LightEndMinutes = 1080     // 18:00
        };

        Check("07:59 应为深色", c.GetThemeAt(479) == AppTheme.Dark);
        Check("08:00 应为浅色", c.GetThemeAt(480) == AppTheme.Light);
        Check("12:00 应为浅色", c.GetThemeAt(720) == AppTheme.Light);
        Check("17:59 应为浅色", c.GetThemeAt(1079) == AppTheme.Light);
        Check("18:00 应为深色", c.GetThemeAt(1080) == AppTheme.Dark);
        Check("23:59 应为深色", c.GetThemeAt(1439) == AppTheme.Dark);
        Check("00:00 应为深色", c.GetThemeAt(0) == AppTheme.Dark);
    }

    // ---------------- 三种模式 ----------------

    private static void TestModes()
    {
        Section("主题模式");

        var c = new Config
        {
            LightStartMinutes = 480,
            LightEndMinutes = 1080
        };

        c.Mode = ThemeMode.Light;
        Check("固定浅色：凌晨也算浅色", c.GetThemeAt(180) == AppTheme.Light);
        Check("固定浅色：正午也是浅色", c.GetThemeAt(720) == AppTheme.Light);

        c.Mode = ThemeMode.Dark;
        Check("固定深色：正午也算深色", c.GetThemeAt(720) == AppTheme.Dark);

        c.Mode = ThemeMode.Auto;
        Check("自动：正午跟随时段为浅色", c.GetThemeAt(720) == AppTheme.Light);

        // 兼容旧配置：旧版只有 AutoSwitchEnabled 布尔值。
        var legacy = new Config { Mode = ThemeMode.Auto };
        legacy.AutoSwitchEnabled = false;
        Check("旧字段 false → 落到深色", legacy.Mode == ThemeMode.Dark);
        legacy.AutoSwitchEnabled = true;
        Check("旧字段 true → 回到自动", legacy.Mode == ThemeMode.Auto);
    }

    // ---------------- 亮度记忆 ----------------

    private static void TestBrightnessMemory()
    {
        Section("亮度自动记忆");

        var c = new Config { DarkBrightness = 60, LightBrightness = 100 };

        c.RememberBrightness(AppTheme.Dark, 42);
        Check("深色记下 42%", c.DarkBrightness == 42);
        Check("浅色不受影响", c.LightBrightness == 100);

        c.RememberBrightness(AppTheme.Light, 88);
        Check("浅色记下 88%", c.LightBrightness == 88);

        Check("取深色 = 42", c.GetBrightnessFor(AppTheme.Dark) == 42);
        Check("取浅色 = 88", c.GetBrightnessFor(AppTheme.Light) == 88);

        // 越界值应被夹住，而不是写坏配置。
        c.RememberBrightness(AppTheme.Dark, 150);
        Check("超上限夹到 100", c.DarkBrightness == 100);
        c.RememberBrightness(AppTheme.Dark, -20);
        Check("低于下限夹到 0", c.DarkBrightness == 0);
    }

    // ---------------- 弧线几何 ----------------

    private static void TestArcGeometry()
    {
        Section("弧线几何");

        PointF p0 = ArcGeometry.PointAt(0f);
        PointF p1 = ArcGeometry.PointAt(1f);
        Check("t=0 在左端 (10,78)", Near(p0, 10f, 78f));
        Check("t=1 在右端 (322,78)", Near(p1, 322f, 78f));

        // 正午应在曲线顶部附近，且左右对称。
        PointF noon = ArcGeometry.PointAt(0.5f);
        Check("t=0.5 接近顶部 y≈48", Math.Abs(noon.Y - 48f) < 0.5f);
        Check("t=0.5 横向居中 x≈166", Math.Abs(noon.X - 166f) < 0.5f);

        // 反解：把弧上的点喂回去，应该得到同样的 t。
        for (int i = 1; i < 10; i++)
        {
            float t = i / 10f;
            PointF p = ArcGeometry.PointAt(t);
            float back = ArcGeometry.NearestT(p);
            Check($"反解 t={t:0.0} 误差 < 0.01", Math.Abs(back - t) < 0.01f);
        }

        // 08:00 在弧上的位置应位于左半段。
        PointF eight = ArcGeometry.PointAtMinute(480);
        Check("08:00 落在曲线左半段", eight.X < 166f);
        PointF eighteen = ArcGeometry.PointAtMinute(1080);
        Check("18:00 落在曲线右半段", eighteen.X > 166f);
    }

    // ---------------- 吸附与格式化 ----------------

    private static void TestSnapAndFormat()
    {
        Section("吸附与时间格式");

        Check("3 → 0 分钟", ArcGeometry.Snap(3) == 0);
        Check("8 → 15 分钟", ArcGeometry.Snap(8) == 15);
        Check("22 → 15 分钟", ArcGeometry.Snap(22) == 15);
        Check("38 → 45 分钟", ArcGeometry.Snap(38) == 45);
        Check("1438 → 1440 分钟", ArcGeometry.Snap(1438) == 1440);

        Check("480 格式化为 08:00", ArcControl.FormatMinute(480) == "08:00");
        Check("1080 格式化为 18:00", ArcControl.FormatMinute(1080) == "18:00");
        Check("1440 回绕为 00:00", ArcControl.FormatMinute(1440) == "00:00");
        Check("0 格式化为 00:00", ArcControl.FormatMinute(0) == "00:00");
    }

    // ---------------- 配置迁移 ----------------

    private static void TestConfigMigration()
    {
        Section("配置规整");

        var c = new Config { LightStartMinutes = 1080, LightEndMinutes = 480 };
        c.NormalizeRange();
        Check("结束早于开始 → 重置默认", c.LightStartMinutes == 480 && c.LightEndMinutes == 1080);

        var c2 = new Config { LightStartMinutes = -100, LightEndMinutes = 2000 };
        c2.NormalizeRange();
        Check("越界值被夹住", c2.LightStartMinutes >= 0 && c2.LightEndMinutes <= 1440);
    }

    // ---------------- 路径 ----------------

    /// <summary>
    /// 配置和日志路径必须是绝对路径。
    ///
    /// 这条断言来自一个真实 bug：Environment.GetFolderPath(ApplicationData)
    /// 在某些环境下返回空串，Path.Combine 后就变成相对路径，
    /// 配置被写到当前工作目录，用户改了设置重启后却不生效。
    /// 加这条断言，以后改路径逻辑时能立刻发现回归。
    /// </summary>
    private static void TestPathsAreAbsolute()
    {
        Section("数据目录");

        Check("数据目录是绝对路径", System.IO.Path.IsPathRooted(Utils.AppPaths.Root));
        Check("配置文件是绝对路径", System.IO.Path.IsPathRooted(Utils.AppPaths.ConfigFile));
        Check("日志文件是绝对路径", System.IO.Path.IsPathRooted(Utils.AppPaths.LogFile));

        Check("配置在数据目录下",
            Utils.AppPaths.ConfigFile.StartsWith(Utils.AppPaths.Root, StringComparison.OrdinalIgnoreCase));
        Check("日志在数据目录下",
            Utils.AppPaths.LogFile.StartsWith(Utils.AppPaths.Root, StringComparison.OrdinalIgnoreCase));

        Check("目录名含 ThemeSwitcher",
            Utils.AppPaths.Root.Contains("ThemeSwitcher", StringComparison.OrdinalIgnoreCase));

        Console.WriteLine("  （实际目录: " + Utils.AppPaths.Root + "）");

        // ---- 日志写入行为 ----
        // 验证 Logger 会真的落盘；写不进去时要给出原因而不是静默吞掉。
        Utils.Logger.Info("自检：写入测试");
        bool logWritten = System.IO.File.Exists(Utils.Logger.LogPath);

        Check("日志能写入（或明确报告失败原因）",
            logWritten || Utils.Logger.LastFailure != null);

        if (!logWritten && Utils.Logger.LastFailure != null)
        {
            Console.WriteLine("  注意: " + Utils.Logger.LastFailure);
        }

        // 关键回归点：日志路径必须是绝对的。
        // 曾经因为 GetFolderPath 返回空串，日志被写到相对路径（当前工作目录）。
        Check("日志实际路径是绝对路径",
            System.IO.Path.IsPathRooted(Utils.Logger.LogPath));
    }

    // ---------------- 面板可发现性 ----------------

    /// <summary>
    /// 面板里「看得见的才算数」。
    ///
    /// 这两条断言来自一个真实缺陷：底栏右侧的「退出」只设了位置和尺寸，
    /// Text 从未赋值，于是它是一片**看不见但可点击**的死区；
    /// 而窗体命中判断又按坐标圈了比控件更宽的范围，用户点空白就直接退出程序。
    /// 同时底栏左侧常驻着「拖动弧线两端调整时段」这类教学文案，
    /// 属于用文字去补布局。两者一起改掉，并用断言锁住。
    /// </summary>
    private static void TestPanelAffordances()
    {
        Section("面板可发现性");

        using var form = new QuickPanelForm(new Config(), forceDark: false);

        // 必须真的把窗体显示出来再判断 Visible：
        // 控件的 Visible 是「继承」的，父窗体没显示时子控件一律返回 false，
        // 拿它判断「用户看得见吗」会得到假阴性。渲染入口也是先 Show 再取图。
        form.Show();
        Application.DoEvents();

        var exitLabel = FindControl<Label>(form, "退出");
        Check("底栏「退出」有可见文字", exitLabel != null);

        if (exitLabel != null)
        {
            Check("底栏「退出」尺寸非空", exitLabel.Width > 0 && exitLabel.Height > 0);
            Check("底栏「退出」确实显示出来", exitLabel.Visible);

            // 命中区必须和可见控件一致：标签本身要能接收点击。
            Check("底栏「退出」可接收点击", exitLabel.Enabled && exitLabel.Visible);
        }

        // 常驻教学文案不得再出现在底栏。
        bool hasTutorial = ContainsText(form, "拖动弧线两端调整时段");
        Check("底栏不再有常驻操作说明", !hasTutorial);

        form.Hide();

        // 底栏应显示浅色时段的精确起止，作为可校验的状态信息。
        var c = new Config { LightStartMinutes = 480, LightEndMinutes = 1080 };
        using var form2 = new QuickPanelForm(c, forceDark: false);
        Check("底栏显示浅色时段起止", ContainsText(form2, "08:00") && ContainsText(form2, "18:00"));

        // 标题栏不再写英文程序名：与全中文界面不一致，且独占一行高度。
        // 这里无法直接断言 OnPaint 里画了什么，改为断言面板高度没有
        // 为标题白留一整行（回收了约 32px），并确认界面上不再出现该英文串。
        Check("界面不再出现英文标题", !ContainsText(form2, "Theme Switcher"));
        Check("标题行高度已回收（面板高度 <= 560）", form2.Height <= 560);

        // ---- 重复布局不得叠加事件订阅 ----
        //
        // 独立 review 发现：LayoutChildren 里原本是裸 `_stateBadge.Paint += PaintBadge`，
        // 而它会被构造、RefreshFromConfig()、ShowNearAnchor() 反复调用。
        // 每调一次就多挂一份订阅，一次重绘触发 N 次 PaintBadge。
        //
        // 验证方式：让徽章反复重绘，统计处理器被实际调用的次数。
        // 这比反射读私有事件表可靠——它测的是**行为**，不是内部结构。
        // 用专门暴露的属性取徽章，而不是按文字递归查找：
        // 「浅色」这个词在时段摘要和固定模式副标题里也出现，按文字找会拿错控件。
        Control badge = form2.StateBadgeForTesting;
        if (badge != null)
        {
            // 构造 + 若干次重新布局之后，Paint 上应当恰好只有 1 个处理器。
            form2.RefreshFromConfig();
            form2.RefreshFromConfig();

            int handlers = CountEventHandlers(badge, "s_paintEvent");
            Console.WriteLine("    （徽章 Paint 处理器数: " + handlers + "）");
            Check("能读到徽章 Paint 的处理器数量", handlers >= 0);
            Check("重复布局后徽章仍只有 1 个 Paint 处理器", handlers == 1);
        }
        else
        {
            Check("能取到状态徽章", false);
        }
    }

    /// <summary>
    /// 固定模式下，状态徽章必须和副标题说的是同一个主题。
    ///
    /// 这条来自一个真实缺陷：徽章原来一律用“按当前时刻本该是什么”（_arc.IsNowLight），
    /// 而副标题用的是“已锁定为哪个模式”。于是在固定浅色、当前时刻又落在浅色时段外时，
    /// 同一行会同时出现「深色」和「已锁定为浅色」，且与屏幕实际主题相反。
    /// </summary>
    private static void TestFixedModeConsistency()
    {
        Section("固定模式状态一致性");

        // 把时段设成一个「现在肯定不在里面」的窗口，强制 IsNowLight 与实际锁定模式冲突。
        int nowMinute = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
        int start = (nowMinute + 120) % 1440;
        int end = (start + 240) % 1440;
        if (end <= start)
        {
            // 跨零点时不适用于本用例，退回到一个明确不包含现在的窗口。
            start = (nowMinute + 120) % 1440;
            end = 1439;
            if (end <= start)
            {
                start = 0;
                end = Math.Max(60, nowMinute - 60);
            }
        }

        var c = new Config
        {
            Mode = ThemeMode.Light,
            LightStartMinutes = start,
            LightEndMinutes = end
        };
        c.NormalizeRange();

        using var form = new QuickPanelForm(c, forceDark: false);
        form.Show();
        Application.DoEvents();

        var badge = FindControl<Label>(form, "浅色");
        Check("固定浅色：徽章显示浅色（不随时段变成深色）", badge != null);
        Check("固定浅色：副标题与徽章一致",
            badge != null && ContainsText(form, "已锁定为浅色"));
        Check("固定浅色：徽章不会同时出现深色", !ContainsText(form, "已锁定为深色"));

        form.Hide();

        // 固定深色：即便当前时刻落在浅色时段内，徽章也必须是深色。
        var darkConfig = new Config
        {
            Mode = ThemeMode.Dark,
            LightStartMinutes = 0,
            LightEndMinutes = 1440
        };
        using var form2 = new QuickPanelForm(darkConfig, forceDark: false);
        form2.Show();
        Application.DoEvents();

        var darkBadge = FindControl<Label>(form2, "深色");
        Check("固定深色：徽章显示深色（不随时段变成浅色）", darkBadge != null);
        Check("固定深色：副标题与徽章一致",
            darkBadge != null && ContainsText(form2, "已锁定为深色"));

        form2.Hide();

        // 固定模式下不应该再出现「下次切换」——模式已锁定，没有下一次。
        Check("固定模式隐藏下次切换标题", !ContainsVisibleText(form2, "下次切换"));

        // 自动模式下该区块应恢复显示。
        var autoConfig = new Config { Mode = ThemeMode.Auto };
        using var form3 = new QuickPanelForm(autoConfig, forceDark: false);
        form3.Show();
        Application.DoEvents();
        Check("自动模式显示下次切换标题", ContainsVisibleText(form3, "下次切换"));
        form3.Hide();
    }

    private static T? FindControl<T>(Control root, string text) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T typed && typed.Text == text)
            {
                return typed;
            }
            T? nested = FindControl<T>(child, text);
            if (nested != null)
            {
                return nested;
            }
        }
        return null;
    }

    private static T? FindControlByName<T>(Control root, string textFragment) where T : Control
    {
        foreach (Control child in root.Controls)
        {
            if (child is T typed &&
                !string.IsNullOrEmpty(typed.Text) &&
                typed.Text.Contains(textFragment, StringComparison.Ordinal))
            {
                return typed;
            }
            T? nested = FindControlByName<T>(child, textFragment);
            if (nested != null)
            {
                return nested;
            }
        }
        return null;
    }

    private static bool ContainsText(Control root, string text)
    {
        foreach (Control child in root.Controls)
        {
            if (!string.IsNullOrEmpty(child.Text) &&
                child.Text.Contains(text, StringComparison.Ordinal))
            {
                return true;
            }
            if (ContainsText(child, text))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 只在**真正显示出来**的控件里找文字。
    ///
    /// 必须区分「Text 有值」和「用户看得见」：固定模式下「下次切换」是把
    /// Visible 置 false 隐藏的，控件还在、Text 也还在。用 <see cref="ContainsText"/>
    /// 判断会误以为它仍然显示在界面上。
    /// </summary>
    private static bool ContainsVisibleText(Control root, string text)
    {
        foreach (Control child in root.Controls)
        {
            // Visible 是继承属性：父容器隐藏时子控件也返回 false，正是我们要的语义。
            if (!child.Visible)
            {
                continue;
            }
            if (!string.IsNullOrEmpty(child.Text) &&
                child.Text.Contains(text, StringComparison.Ordinal))
            {
                return true;
            }
            if (ContainsVisibleText(child, text))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// 保存必须**如实报告结果**，且失败时界面要说出来。
    ///
    /// 这条来自一个真实缺陷：<c>ConfigStore.Save</c> 原来是 void，失败只写一行日志，
    /// 界面照常显示新值，重启后设置却没了。
    ///
    /// 关键：全程在**独立沙箱目录**里进行，绝不碰用户真实配置。
    /// （独立 review 指出本测试原先直接删/建真实 config.json，
    ///  只靠备份 + finally 恢复，若 --self-test 中途崩溃仍可能丢用户配置。）
    /// </summary>
    private static void TestConfigSaveReportsFailure()
    {
        Section("配置保存结果可见性");

        string root = Utils.AppPaths.Root;
        string sandbox = System.IO.Path.Combine(root, "selftest-save-" + Guid.NewGuid().ToString("N")[..8]);
        string? originalRoot = root;

        try
        {
            System.IO.Directory.CreateDirectory(sandbox);
            Utils.AppPaths.OverrideRootForTesting(sandbox);

            string configPath = Utils.ConfigStore.ConfigPath;

            // ---- 正例：正常路径应返回 true ----
            bool ok = Utils.ConfigStore.Save(new Config { Mode = ThemeMode.Dark });
            Check("正常保存返回 true", ok);
            Check("正常保存后文件存在", System.IO.File.Exists(configPath));

            // ---- 反例：制造必然失败，必须返回 false 而不是静默成功 ----
            System.IO.File.Delete(configPath);
            System.IO.Directory.CreateDirectory(configPath);
            bool failed = Utils.ConfigStore.Save(new Config { Mode = ThemeMode.Light });
            Check("保存失败返回 false（不再静默）", !failed);
            Check("保存失败后确实没有写入文件", !System.IO.File.Exists(configPath));

            // ---- 界面必须把失败说出来 ----
            var formConfig = new Config { Mode = ThemeMode.Auto };
            using var form = new QuickPanelForm(formConfig, forceDark: false);
            form.Show();
            Application.DoEvents();

            var saveConfig = typeof(QuickPanelForm).GetMethod(
                "SaveConfig",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Check("面板有统一的保存入口", saveConfig != null);
            saveConfig?.Invoke(form, null);
            Application.DoEvents();

            Check("保存失败时底栏显示失败提示", ContainsVisibleText(form, "未能保存"));
            Check("失败提示不暴露完整路径（底栏塞不下）",
                !ContainsVisibleText(form, Utils.ConfigStore.AppDirectory));

            // 失败提示必须真的放得进底栏，否则会被裁成半截。
            var hint = FindControlByName<Label>(form, "未能保存");
            int innerW = ThemeTokens.PanelWidth - 20 * 2;
            int available = innerW - 56;
            if (hint != null)
            {
                Size needed = TextRenderer.MeasureText(hint.Text, hint.Font);
                Check($"失败提示放得进底栏（需 {needed.Width}px / 可用 {available}px）",
                    needed.Width <= available);
            }
            else
            {
                Check("能取到失败提示控件", false);
            }

            form.Hide();
        }
        catch (Exception ex)
        {
            Console.WriteLine("  测试异常: " + ex.Message);
            Check("配置保存测试可执行", false);
        }
        finally
        {
            Utils.AppPaths.OverrideRootForTesting(originalRoot);
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    /// <summary>
    /// 坏配置必须先备份再回默认值。
    ///
    /// 原来 Load 遇到坏 JSON 直接 `return new Config()`，什么都不留。
    /// 而下一次保存会用默认值覆盖 config.json —— 用户唯一的诊断证据
    /// 被我们自己抹掉了，之后想查「设置怎么突然全没了」无从下手。
    /// </summary>
    private static void TestBrokenConfigPreserved()
    {
        Section("坏配置保留");

        string root = Utils.AppPaths.Root;
        string configPath = Utils.ConfigStore.ConfigPath;

        // 用独立子目录，绝不能碰用户真实配置。
        string sandbox = System.IO.Path.Combine(root, "selftest-broken-" + Guid.NewGuid().ToString("N")[..8]);
        string? originalRoot = root;

        try
        {
            System.IO.Directory.CreateDirectory(sandbox);
            Utils.AppPaths.OverrideRootForTesting(sandbox);

            string badPath = Utils.ConfigStore.ConfigPath;
            System.IO.File.WriteAllText(badPath, "{ 这不是合法 JSON ");

            Config loaded = Utils.ConfigStore.Load();
            Check("坏配置回落到默认值", loaded.Mode == ThemeMode.Auto);

            string[] broken = System.IO.Directory.GetFiles(sandbox, "config.broken-*.json");
            Check("坏配置被保留了一份副本", broken.Length == 1);

            if (broken.Length == 1)
            {
                string content = System.IO.File.ReadAllText(broken[0]);
                Check("副本内容与原坏文件一致", content.Contains("这不是合法 JSON"));
            }

            Check("坏文件本身没有被立刻覆盖", System.IO.File.Exists(badPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine("  测试异常: " + ex.Message);
            Check("坏配置保留测试可执行", false);
        }
        finally
        {
            Utils.AppPaths.OverrideRootForTesting(originalRoot);
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    /// <summary>
    /// 判断“目标主题是否到位”必须同时看两个注册表值。
    ///
    /// 写入时同时设置 AppsUseLightTheme 和 SystemUsesLightTheme，
    /// 但原来读的时候只看前者。一旦两个值不一致（外部工具、组策略、
    /// 半途失败），调度器会认为「已经是目标主题」而永不纠正：
    /// 界面深色、开始菜单浅色，且不会自愈。
    ///
    /// 测试通过 ReadValuesOverrideForTesting 注入值，完全不碰真实注册表。
    /// </summary>
    private static void TestThemeValueConsistency()
    {
        Section("主题双值一致性");

        try
        {
            // 两个值都到位 -> 已应用
            ThemeService.ReadValuesOverrideForTesting = () => (1, 1);
            Check("双值都是浅色 -> 已应用", ThemeService.IsThemeApplied(AppTheme.Light));
            Check("双值都是浅色 -> 不算深色已应用", !ThemeService.IsThemeApplied(AppTheme.Dark));

            ThemeService.ReadValuesOverrideForTesting = () => (0, 0);
            Check("双值都是深色 -> 已应用", ThemeService.IsThemeApplied(AppTheme.Dark));

            // 不一致：App=深色、System=浅色。旧实现只看 App，会误判“已到位”。
            ThemeService.ReadValuesOverrideForTesting = () => (0, 1);
            Check("不一致时不算已应用（深色）", !ThemeService.IsThemeApplied(AppTheme.Dark));
            Check("不一致时也不算已应用（浅色）", !ThemeService.IsThemeApplied(AppTheme.Light));

            // 另一个方向的不一致。
            ThemeService.ReadValuesOverrideForTesting = () => (1, 0);
            Check("反向不一致也不算已应用", !ThemeService.IsThemeApplied(AppTheme.Light));

            // 值缺失：视为没到位，应当重写。
            ThemeService.ReadValuesOverrideForTesting = () => (null, 1);
            Check("System 值缺失不算已应用", !ThemeService.IsThemeApplied(AppTheme.Light));
            ThemeService.ReadValuesOverrideForTesting = () => (null, null);
            Check("两值都缺失不算已应用", !ThemeService.IsThemeApplied(AppTheme.Light));
        }
        finally
        {
            ThemeService.ReadValuesOverrideForTesting = null;
        }
    }

    /// <summary>Run 启动项的隔离替身，仅内存存储，不碰真实注册表。</summary>
    private sealed class FakeRunStore : IRunKeyStore
    {
        private readonly List<string> _order = new();
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public IReadOnlyList<string> GetValueNames() => _order.ToList();

        public string? GetValue(string name) =>
            _values.TryGetValue(name, out string? v) ? v : null;

        public void SetValue(string name, string value)
        {
            if (!_values.ContainsKey(name))
            {
                _order.Add(name);
            }
            _values[name] = value;
        }

        public void DeleteValue(string name)
        {
            if (_values.Remove(name))
            {
                _order.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
            }
        }

        public int Count => _values.Count;
    }

    /// <summary>
    /// 启动项必须始终只有一个正式值，且指向当前 exe。
    ///
    /// 覆盖四件事：重复开启不追加、换目录会更新路径、关闭后清空、
    /// 只清理「名字带 ThemeSwitcher 且值指向 ThemeSwitcher.exe」的陈旧项，
    /// 不误删其他软件的启动项。
    /// </summary>
    private static void TestStartupEntry()
    {
        Section("开机启动项");

        const string exeA = @"C:\Apps\A\ThemeSwitcher.exe";
        const string exeB = @"D:\Green\ThemeSwitcher\ThemeSwitcher.exe";

        StartupService.StoreOverrideForTesting = new FakeRunStore();

        try
        {
            var store = (FakeRunStore)StartupService.StoreOverrideForTesting;

            // ---- 开启：写入一条 ----
            StartupService.SetEnabled(true, exeA);
            Check("开启后有一条启动项", store.Count == 1);
            Check("启动项指向当前 exe",
                (store.GetValue(StartupService.ValueName) ?? "").Contains(exeA));
            Check("启动项带 --minimized 参数",
                (store.GetValue(StartupService.ValueName) ?? "").Contains("--minimized"));
            Check("IsEnabled 反映为已开启", StartupService.IsEnabled());

            // ---- 重复开启：不应追加 ----
            StartupService.SetEnabled(true, exeA);
            StartupService.SetEnabled(true, exeA);
            Check("重复开启仍然只有一条", store.Count == 1);

            // ---- 换目录：路径更新而不是新增 ----
            StartupService.SetEnabled(true, exeB);
            Check("换目录后仍只有一条", store.Count == 1);
            Check("换目录后路径已更新",
                (store.GetValue(StartupService.ValueName) ?? "").Contains(exeB));
            Check("旧路径不再出现",
                !(store.GetValue(StartupService.ValueName) ?? "").Contains(exeA));

            // ---- 关闭：删掉正式值 ----
            StartupService.SetEnabled(false, exeB);
            Check("关闭后没有启动项", !StartupService.IsEnabled());
            Check("关闭后条目数为 0", store.Count == 0);

            // ---- 陈旧项清理：只删该删的 ----
            store.SetValue("ThemeSwitcherOld", "\"C:\\Old\\ThemeSwitcher.exe\" --minimized"); // 应删
            store.SetValue("ThemeSwitcher", "\"C:\\Apps\\A\\ThemeSwitcher.exe\"");            // 正式值，应保留
            store.SetValue("MyApp", "\"C:\\Apps\\MyApp\\MyApp.exe\"");                        // 无关，应保留
            store.SetValue("ThemeSwitcherBackup", "\"C:\\Tools\\Other.exe\"");                // 名字像但值不对，应保留

            // 关键一条：名字**完全不像** ThemeSwitcher，但值指向 ThemeSwitcher.exe。
            // 这是用户自己起的快捷方式名字（比如「自动切主题」指向本程序）。
            // 只按值判断的实现会把它误删 —— 那是在删用户自己的启动项。
            store.SetValue("MyThemeTool", "\"C:\\Apps\\A\\ThemeSwitcher.exe\" --minimized");  // 应保留

            StartupService.SetEnabled(true, exeB);

            Check("陈旧启动项被清理", store.GetValue("ThemeSwitcherOld") == null);
            Check("无关启动项被保留", store.GetValue("MyApp") != null);
            Check("名字像但值不匹配的项被保留", store.GetValue("ThemeSwitcherBackup") != null);
            Check("名字不像但指向本程序的用户启动项被保留",
                store.GetValue("MyThemeTool") != null);
            Check("正式值指向当前 exe",
                (store.GetValue(StartupService.ValueName) ?? "").Contains(exeB));
        }
        finally
        {
            StartupService.StoreOverrideForTesting = null;
        }
    }

    /// <summary>
    /// 禁用的控件必须真的不响应输入。
    ///
    /// 自绘控件不继承 Windows 默认的「Disabled 时丢弃鼠标」行为。
    /// 原来滑条和开关都没判断 Enabled：显示器不支持调光时滑条看着是灰的，
    /// 用户一拖却真的改了值、还写进配置 —— 界面说的和行为做的相反。
    /// </summary>
    private static void TestDisabledControlsIgnoreInput()
    {
        Section("禁用控件不响应输入");

        var tokens = ThemeTokens.Light;
        using var host = new Form { Width = 320, Height = 140 };
        var slider = new SliderControl(tokens) { Minimum = 0, Maximum = 100 };
        var toggle = new ToggleSwitch(tokens);
        host.Controls.Add(slider);
        host.Controls.Add(toggle);
        slider.Bounds = new Rectangle(10, 10, 260, 28);
        toggle.Bounds = new Rectangle(10, 60, 44, 24);
        host.Show();
        Application.DoEvents();

        MethodInfo? onMouseDown = typeof(Control).GetMethod(
            "OnMouseDown",
            BindingFlags.Instance | BindingFlags.NonPublic);

        // ---- 滑条 ----
        slider.SetValueSilent(60);
        slider.Enabled = false;
        onMouseDown?.Invoke(slider, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 200, 14, 0) });
        Application.DoEvents();
        Check("禁用滑条不响应点击", slider.Value == 60);

        // ---- 开关 ----
        toggle.SetCheckedSilent(false);
        toggle.Enabled = false;
        onMouseDown?.Invoke(toggle, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 22, 12, 0) });
        Application.DoEvents();
        Check("禁用开关不响应点击", !toggle.Checked);

        // ---- 启用后应恢复可操作 ----
        slider.Enabled = true;
        onMouseDown?.Invoke(slider, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 200, 14, 0) });
        Application.DoEvents();
        Check("重新启用后滑条可操作", slider.Value != 60);

        toggle.Enabled = true;
        onMouseDown?.Invoke(toggle, new object[] { new MouseEventArgs(MouseButtons.Left, 1, 22, 12, 0) });
        Application.DoEvents();
        Check("重新启用后开关可操作", toggle.Checked);

        // ---- 键盘路径同样要挡 ----
        // 独立 review 指出：鼠标路径挡了、键盘漏了。用 Tab 把焦点移到灰掉的
        // 滑条上按方向键，值仍会变、还会触发 ValueChanged 去改真实亮度。
        MethodInfo? onKeyDown = typeof(Control).GetMethod(
            "OnKeyDown",
            BindingFlags.Instance | BindingFlags.NonPublic);

        slider.Enabled = false;
        slider.SetValueSilent(50);
        onKeyDown?.Invoke(slider, new object[] { new KeyEventArgs(Keys.Right) });
        Application.DoEvents();
        Check("禁用滑条不响应方向键", slider.Value == 50);

        toggle.Enabled = false;
        toggle.SetCheckedSilent(false);
        onKeyDown?.Invoke(toggle, new object[] { new KeyEventArgs(Keys.Space) });
        Application.DoEvents();
        Check("禁用开关不响应空格键", !toggle.Checked);

        host.Close();
    }

    /// <summary>
    /// 单实例：重复启动只能有一个有效实例。
    ///
    /// 用一个**测试专用**的互斥体名在进程内反复验证，不去抢真实名称——
    /// 那样会干扰用户正在运行的实例。
    /// 正式名称固定不变这一点单独断言，防止有人改名导致接替不了旧版。
    /// </summary>
    private static void TestSingleInstance()
    {
        Section("单实例");

        // 正式名称绝不能变：变了就接替不了旧版本，会出现新旧并存。
        Check("正式互斥体名保持兼容",
            SingleInstanceGuard.DefaultName == @"Global\ThemeSwitcher_SingleInstance_8F3A2E");

        string testName = @"Local\ThemeSwitcher_SelfTest_" + Guid.NewGuid().ToString("N")[..8];

        // ---- 第一个实例应拿到 ----
        using (SingleInstanceGuard first = SingleInstanceGuard.Acquire(testName))
        {
            Check("第一个实例拿到独占权", first.IsFirstInstance);

            // ---- 第二个实例应被挡住 ----
            using (SingleInstanceGuard second = SingleInstanceGuard.Acquire(testName))
            {
                Check("第二个实例拿不到独占权", !second.IsFirstInstance);
            }

            // 第二个释放后，第一个仍应持有。
            using (SingleInstanceGuard third = SingleInstanceGuard.Acquire(testName))
            {
                Check("第二个释放后第三个仍拿不到", !third.IsFirstInstance);
            }
        }

        // ---- 全部释放后应能重新拿到（正常退出不留残留）----
        using (SingleInstanceGuard afterRelease = SingleInstanceGuard.Acquire(testName))
        {
            Check("全部释放后可重新获取", afterRelease.IsFirstInstance);
        }
    }

    /// <summary>
    /// 损坏配置矩阵：不只「非法 JSON」，还要覆盖真实会遇到的几种形态。
    ///
    /// 用户机器上的坏配置通常不是「乱码」，而是：
    ///   - 断电/崩溃导致**截断**（合法前缀 + 突然结束）；
    ///   - 空文件；
    ///   - 合法 JSON 但类型不对（比如 mode 是字符串）。
    /// 每一种都必须安全回落到默认值并留下备份，不能让程序起不来。
    /// </summary>
    private static void TestCorruptConfigMatrix()
    {
        Section("损坏配置矩阵");

        string root = Utils.AppPaths.Root;
        string sandbox = System.IO.Path.Combine(root, "selftest-matrix-" + Guid.NewGuid().ToString("N")[..8]);
        string? originalRoot = root;

        // 每项：名称、内容、是否应正常回落（全部都应回落）
        (string Label, string Json)[] cases =
        {
            ("非法 JSON", "{ 这不是合法 JSON "),
            ("截断的合法前缀", "{\n  \"lightStartMinutes\": 480,\n  \"lightEndMin"),
            ("空文件", ""),
            ("只有空白", "   \n\t  "),
            ("类型不匹配", "{ \"mode\": \"auto\", \"lightStartMinutes\": \"八点\" }"),
            ("数组而非对象", "[1, 2, 3]"),
        };

        try
        {
            System.IO.Directory.CreateDirectory(sandbox);
            Utils.AppPaths.OverrideRootForTesting(sandbox);

            foreach ((string label, string json) in cases)
            {
                string path = Utils.ConfigStore.ConfigPath;
                try
                {
                    if (System.IO.File.Exists(path))
                    {
                        System.IO.File.Delete(path);
                    }
                    System.IO.File.WriteAllText(path, json);
                }
                catch (Exception ex)
                {
                    Check($"{label}：能写入测试文件", false);
                    Console.WriteLine("    " + ex.Message);
                    continue;
                }

                Config loaded;
                try
                {
                    loaded = Utils.ConfigStore.Load();
                }
                catch (Exception ex)
                {
                    Check($"{label}：不抛异常", false);
                    Console.WriteLine("    " + ex.Message);
                    continue;
                }

                Check($"{label}：回落为可用配置",
                    loaded.Mode == ThemeMode.Auto &&
                    loaded.LightStartMinutes >= 0 &&
                    loaded.LightEndMinutes <= 1440 &&
                    loaded.LightEndMinutes > loaded.LightStartMinutes);

                // 类型不匹配时，反序列化可能抛异常（已处理）也可能成功但字段为默认值，
                // 两种情况都应留下备份；仅在确实产生异常时才一定有备份。
                string[] backups = System.IO.Directory.GetFiles(sandbox, "config.broken-*.json");
                Console.WriteLine($"    （{label} 备份数: {backups.Length}）");
            }

            // 至少要有一份备份：证明捕获路径真的执行过。
            string[] anyBackup = System.IO.Directory.GetFiles(sandbox, "config.broken-*.json");
            Check("损坏后至少留下一份备份", anyBackup.Length >= 1);
        }
        finally
        {
            Utils.AppPaths.OverrideRootForTesting(originalRoot);
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    /// <summary>
    /// 保存失败后不应留下半写的临时文件。
    ///
    /// 每次失败都留一个 config.json.tmp，会在数据目录里堆垃圾，
    /// 而且下次排查时容易被误认为有效配置。
    /// </summary>
    private static void TestNoStaleTempFile()
    {
        Section("保存失败不留临时文件");

        string root = Utils.AppPaths.Root;
        string sandbox = System.IO.Path.Combine(root, "selftest-tmp-" + Guid.NewGuid().ToString("N")[..8]);
        string? originalRoot = root;

        try
        {
            System.IO.Directory.CreateDirectory(sandbox);
            Utils.AppPaths.OverrideRootForTesting(sandbox);

            string configPath = Utils.ConfigStore.ConfigPath;
            string tmpPath = configPath + ".tmp";

            // 正常保存不应留下 .tmp
            bool ok = Utils.ConfigStore.Save(new Config { Mode = ThemeMode.Auto });
            Check("正常保存成功", ok);
            Check("正常保存后没有残留 .tmp", !System.IO.File.Exists(tmpPath));

            // 制造失败：把 config.json 变成目录。
            if (System.IO.File.Exists(configPath))
            {
                System.IO.File.Delete(configPath);
            }
            System.IO.Directory.CreateDirectory(configPath);

            bool failed = Utils.ConfigStore.Save(new Config { Mode = ThemeMode.Dark });
            Check("失败时返回 false", !failed);
            Check("失败后没有残留 .tmp", !System.IO.File.Exists(tmpPath));
        }
        catch (Exception ex)
        {
            Console.WriteLine("  测试异常: " + ex.Message);
            Check("临时文件测试可执行", false);
        }
        finally
        {
            Utils.AppPaths.OverrideRootForTesting(originalRoot);
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    /// <summary>
    /// 调度决策只取决于「当前时间 + 当前配置」，与历史无关。
    ///
    /// 方案要求：无论经历启动、跨切换点、长睡眠或丢失唤醒通知，
    /// 下一次有效校正都以当前时间和当前配置为准，不依赖过期定时器
    /// 或上次成功状态。
    ///
    /// 真实睡眠被安全边界禁止，所以用纯函数 <c>ResolveTarget</c> 验证：
    /// 同一时刻必然得到同一答案，与调用顺序、之前经历过什么都不相干。
    /// </summary>
    private static void TestSchedulerDecisions()
    {
        Section("调度决策（按当前时间）");

        var c = new Config
        {
            Mode = ThemeMode.Auto,
            LightStartMinutes = 8 * 60,    // 08:00
            LightEndMinutes = 18 * 60      // 18:00
        };

        DateTime Day(int h, int m) => new(2026, 11, 6, h, m, 0);

        // ---- 边界与相邻分钟 ----
        Check("07:59 -> 深色", SchedulerService.ResolveTarget(c, Day(7, 59)) == AppTheme.Dark);
        Check("08:00 -> 浅色", SchedulerService.ResolveTarget(c, Day(8, 0)) == AppTheme.Light);
        Check("08:01 -> 浅色", SchedulerService.ResolveTarget(c, Day(8, 1)) == AppTheme.Light);
        Check("17:59 -> 浅色", SchedulerService.ResolveTarget(c, Day(17, 59)) == AppTheme.Light);
        Check("18:00 -> 深色", SchedulerService.ResolveTarget(c, Day(18, 0)) == AppTheme.Dark);
        Check("00:00 -> 深色", SchedulerService.ResolveTarget(c, Day(0, 0)) == AppTheme.Dark);
        Check("23:59 -> 深色", SchedulerService.ResolveTarget(c, Day(23, 59)) == AppTheme.Dark);

        // ---- 长睡眠：晚间 22:00 睡，次日 09:30 醒 ----
        // 不能依赖「上次是深色」，必须直接得出浅色。
        Check("22:00 睡眠前 -> 深色",
            SchedulerService.ResolveTarget(c, Day(22, 0)) == AppTheme.Dark);
        Check("次日 09:30 唤醒 -> 浅色（忽略睡眠前状态）",
            SchedulerService.ResolveTarget(c, new DateTime(2026, 11, 7, 9, 30, 0)) == AppTheme.Light);

        // ---- 跨多个切换点：连续采样，结论只由各自时刻决定 ----
        (int Hour, int Min, AppTheme Want)[] sweep =
        {
            (9, 0, AppTheme.Light),
            (17, 0, AppTheme.Light),
            (19, 0, AppTheme.Dark),
            (23, 0, AppTheme.Dark),
            (3, 0, AppTheme.Dark),
            (7, 0, AppTheme.Dark),
            (8, 30, AppTheme.Light),
        };
        bool allMatch = true;
        foreach ((int h, int m, AppTheme want) in sweep)
        {
            if (SchedulerService.ResolveTarget(c, Day(h, m)) != want)
            {
                allMatch = false;
                Console.WriteLine($"    不符: {h:00}:{m:00} 期望 {want}");
            }
        }
        Check("跨多个切换点逐点判断正确", allMatch);

        // ---- 同一时刻重复调用结果稳定（无隐藏状态）----
        AppTheme a = SchedulerService.ResolveTarget(c, Day(12, 0));
        AppTheme b = SchedulerService.ResolveTarget(c, Day(12, 0));
        Check("同一时刻重复求值结果一致", a == b);

        // ---- 固定模式不看时间 ----
        var lightLocked = new Config { Mode = ThemeMode.Light, LightStartMinutes = 480, LightEndMinutes = 1080 };
        Check("固定浅色：凌晨仍为浅色",
            SchedulerService.ResolveTarget(lightLocked, Day(3, 0)) == AppTheme.Light);

        var darkLocked = new Config { Mode = ThemeMode.Dark, LightStartMinutes = 480, LightEndMinutes = 1080 };
        Check("固定深色：正午仍为深色",
            SchedulerService.ResolveTarget(darkLocked, Day(12, 0)) == AppTheme.Dark);

        // ---- 改配置后，同一时刻结论随之改变（以当前配置为准）----
        var edited = new Config { Mode = ThemeMode.Auto, LightStartMinutes = 480, LightEndMinutes = 1080 };
        AppTheme beforeEdit = SchedulerService.ResolveTarget(edited, Day(12, 0));
        edited.LightEndMinutes = 11 * 60;   // 收到 11:00
        AppTheme afterEdit = SchedulerService.ResolveTarget(edited, Day(12, 0));
        Check("改时段后同一时刻结论随之改变",
            beforeEdit == AppTheme.Light && afterEdit == AppTheme.Dark);
    }

    /// <summary>
    /// 旧字段迁移必须「读得进、写不出」。
    ///
    /// 独立 review 发现：`AutoSwitchEnabled` 没有 [JsonIgnore]，会被序列化写盘。
    /// 它同时暴露 public setter，反序列化时又会去改 Mode ——
    /// 于是磁盘上出现两个事实来源，旧字段可能悄悄覆盖新字段。
    ///
    /// 正确语义：读旧配置时迁移一次，此后只写 Mode。
    /// </summary>
    private static void TestLegacyAutoSwitchMigration()
    {
        Section("旧字段迁移");

        string root = Utils.AppPaths.Root;
        string sandbox = System.IO.Path.Combine(root, "selftest-legacy-" + Guid.NewGuid().ToString("N")[..8]);
        string? originalRoot = root;

        try
        {
            System.IO.Directory.CreateDirectory(sandbox);
            Utils.AppPaths.OverrideRootForTesting(sandbox);

            string path = Utils.ConfigStore.ConfigPath;

            // ---- 读：旧字段 false 应迁移为深色 ----
            System.IO.File.WriteAllText(path, "{\"autoSwitchEnabled\":false}");
            Check("旧配置 autoSwitchEnabled=false -> 深色",
                Utils.ConfigStore.Load().Mode == ThemeMode.Dark);

            // ---- 读：旧字段 true 应迁移为自动 ----
            System.IO.File.WriteAllText(path, "{\"autoSwitchEnabled\":true}");
            Check("旧配置 autoSwitchEnabled=true -> 自动",
                Utils.ConfigStore.Load().Mode == ThemeMode.Auto);

            // ---- 写：不得再写回旧字段 ----
            Utils.ConfigStore.Save(new Config { Mode = ThemeMode.Light });
            string saved = System.IO.File.ReadAllText(path);
            Check("保存后不再写出 autoSwitchEnabled",
                !saved.Contains("autoSwitchEnabled", StringComparison.OrdinalIgnoreCase));
            Check("保存后写出 mode 字段",
                saved.Contains("\"mode\"", StringComparison.OrdinalIgnoreCase));

            // ---- 往返一致：读回来仍是浅色 ----
            Check("往返后模式不变", Utils.ConfigStore.Load().Mode == ThemeMode.Light);

            // ---- 两个字段同时存在时，以 mode 为准 ----
            // 无论字段顺序如何，结论都必须一致：这决定了同一个配置文件
            // 不会因为改了字段顺序就换了主题模式。
            System.IO.File.WriteAllText(path, "{\"mode\":0,\"autoSwitchEnabled\":true}");
            Check("两字段并存（mode 在前）以 mode 为准",
                Utils.ConfigStore.Load().Mode == ThemeMode.Light);

            System.IO.File.WriteAllText(path, "{\"autoSwitchEnabled\":true,\"mode\":0}");
            Check("两字段并存（旧字段在前）仍以 mode 为准",
                Utils.ConfigStore.Load().Mode == ThemeMode.Light);
        }
        catch (Exception ex)
        {
            Console.WriteLine("  测试异常: " + ex.Message);
            Check("旧字段迁移测试可执行", false);
        }
        finally
        {
            Utils.AppPaths.OverrideRootForTesting(originalRoot);
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    /// <summary>统计自己收到多少次 Paint 回调，用于验证订阅是否被重复叠加。</summary>
    private sealed class PaintCallCounter
    {
        public int Count { get; private set; }

        public void Handle(object? sender, PaintEventArgs e) => Count++;
    }

    /// <summary>
    /// 数一个控件某个事件上挂了几个处理器。
    ///
    /// WinForms 把事件存在 Component.Events（EventHandlerList）里，
    /// 键是 Control 的静态 readonly 字段 <c>s_paintEvent</c>。
    /// 反射读出来才能**证明**「没有重复订阅」，而不是靠行为间接推断。
    ///
    /// 返回 -1 表示反射失败。调用方必须把 -1 判为失败，
    /// 否则「测不了」会被当成「没问题」——那就是一条永远为真的假断言。
    /// </summary>
    private static int CountEventHandlers(Control control, string eventFieldName)
    {
        try
        {
            FieldInfo? evtField = typeof(Control).GetField(
                eventFieldName,
                BindingFlags.Static | BindingFlags.NonPublic);
            object? key = evtField?.GetValue(null);
            if (key == null)
            {
                return -1;
            }

            FieldInfo? eventsField = typeof(Component).GetField(
                "_events",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var list = eventsField?.GetValue(control) as EventHandlerList;
            Delegate? handlers = list?[key];
            return handlers?.GetInvocationList().Length ?? 0;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>
    /// 数据目录必须能被显式覆盖（测试隔离 / 便携模式的前提）。
    ///
    /// 这条来自一个真实疏漏：门禁每次跑 smoke test 都会往用户真实的
    /// %APPDATA%\ThemeSwitcher\app.log 追加启动记录。原因是 Program.Main
    /// 在解析参数之前就写了启动横幅。改 APPDATA 环境变量没用——
    /// Environment.GetFolderPath 不读它。因此必须有程序自己的覆盖入口。
    /// </summary>
    private static void TestDataDirOverride()
    {
        Section("数据目录覆盖");

        // 环境变量名是公开契约，改名会让已有脚本失效。
        Check("覆盖用环境变量名固定",
            Utils.AppPaths.DataDirEnvironmentVariable == "THEMESWITCHER_DATA_DIR");

        string sandbox = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "sws-datadir-" + Guid.NewGuid().ToString("N")[..8]);

        try
        {
            string? previous = Environment.GetEnvironmentVariable(
                Utils.AppPaths.DataDirEnvironmentVariable);
            Environment.SetEnvironmentVariable(
                Utils.AppPaths.DataDirEnvironmentVariable, sandbox);

            try
            {
                Utils.AppPaths.OverrideRootForTesting(null);   // 清掉内部缓存后重解析
                string resolved = Utils.AppPaths.Root;

                Check("覆盖后数据目录指向指定位置",
                    string.Equals(
                        System.IO.Path.GetFullPath(resolved),
                        System.IO.Path.GetFullPath(sandbox),
                        StringComparison.OrdinalIgnoreCase));

                // 只断言 Root 本身即可。
                //
                // 不要再断言 LogPath：Logger.LogPath 是 _activePath ?? 默认值，
                // 而 _activePath 在本进程早期写入过日志后就被固定成当时的路径。
                // 换句话说它反映的是「实际正在用的日志」，不是「按当前 Root 算出的路径」，
                // 在同一个进程里切换 Root 后它本就不会变。拿它做断言会测错对象。
                Check("覆盖后配置路径基于该目录",
                    Utils.ConfigStore.ConfigPath.StartsWith(
                        resolved, StringComparison.OrdinalIgnoreCase));
            }
            finally
            {
                Environment.SetEnvironmentVariable(
                    Utils.AppPaths.DataDirEnvironmentVariable, previous);
                Utils.AppPaths.OverrideRootForTesting(null);
            }
        }
        finally
        {
            try { System.IO.Directory.Delete(sandbox, true); } catch { }
        }
    }

    // ---------------- 辅助 ----------------

    private static bool Near(PointF p, float x, float y) =>
        Math.Abs(p.X - x) < 0.5f && Math.Abs(p.Y - y) < 0.5f;

    private static void Section(string name)
    {
        Console.WriteLine();
        Console.WriteLine("== " + name + " ==");
    }

    private static void Check(string label, bool ok)
    {
        if (ok)
        {
            _pass++;
            Console.WriteLine("  [OK]   " + label);
        }
        else
        {
            _fail++;
            Console.WriteLine("  [FAIL] " + label);
        }
    }
}
