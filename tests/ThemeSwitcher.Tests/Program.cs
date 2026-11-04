using ThemeSwitcher.Models;

// 无外部测试框架的最小回归测试，直接测试程序使用的真实配置类。
var tests = new (string Name, Action Test)[]
{
    ("日间开始时刻切换到浅色", () => Equal(AppTheme.Light, new Config().GetThemeAt(8 * 60))),
    ("日间结束时刻切换到深色", () => Equal(AppTheme.Dark, new Config().GetThemeAt(18 * 60))),
    ("晚间睡眠后次日醒来按当前时间校正", () => Equal(AppTheme.Light, new Config().GetThemeAt(9 * 60 + 30))),
    ("凌晨仍是深色", () => Equal(AppTheme.Dark, new Config().GetThemeAt(2 * 60))),
    ("午夜前仍是深色", () => Equal(AppTheme.Dark, new Config().GetThemeAt(23 * 60 + 59))),
};

int failed = 0;
foreach (var (name, test) in tests)
{
    try
    {
        test();
        Console.WriteLine($"通过：{name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"失败：{name}；{ex.Message}");
    }
}
return failed == 0 ? 0 : 1;

static void Equal(AppTheme expected, AppTheme actual)
{
    if (expected != actual)
    {
        throw new InvalidOperationException($"期望 {expected}，实际 {actual}");
    }
}
