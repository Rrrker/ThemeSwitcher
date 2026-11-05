using System;
using System.Drawing;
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
