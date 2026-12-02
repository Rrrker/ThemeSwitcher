using System;
using System.Linq;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows.Forms;
using ThemeSwitcher.Core;
using ThemeSwitcher.Models;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher;

internal static class Program
{
    // 互斥体名称见 SingleInstanceGuard.DefaultName（固定值，与新旧版本一致）。
    // 不要在这里再放一份副本：两处名称一旦漂移，单实例就失效了。

    /// <summary>
    /// 进程级持有单实例句柄。托盘模式下 Run() 直到退出才返回，所以不放 using 里 ——
    /// 这里显式存字段，语义是"活到进程结束"，而不是"活到某个方法返回"。
    /// </summary>
    private static SingleInstanceGuard? _guard;

    /// <summary>不参与单实例门禁的诊断入口（它们不改配置、不建托盘）。</summary>
    private static bool IsDiagnosticRun(string[] args)
    {
        string[] diagnostics =
        {
            "--self-test", "--render-panel", "--path-check", "--runtime-check", "--tray-check",
            "--brightness-check"
        };
        foreach (string a in args)
        {
            foreach (string d in diagnostics)
            {
                if (string.Equals(a, d, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    [STAThread]
    [SupportedOSPlatform("windows")]
    private static void Main(string[] args)
    {
        // 自检必须彻底隔离，而且要赶在写启动横幅之前。
        //
        // 横幅是 Main 里做的第一件事，日志文件在那一步就被打开并固定在
        // 真实的 %APPDATA%\ThemeSwitcher\app.log 上了，之后再改数据目录也不管用
        // （Logger 用的是 _activePath，不是每次重新解析）。
        //
        // 以前这里靠调用方记得先设 THEMESWITCHER_DATA_DIR。但 build.ps1 -Verify
        // 没设、直接手敲 --self-test 也没设 —— 于是自检的每一条记录都写进了
        // 用户真实的 app.log，把真正要排查的「上次睡眠唤醒」日志淹没。
        // 同一个坑踩过两次（上次是 smoke test），所以这次改成自检自己负责隔离。
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            EnterSelfTestSandbox();
        }

        // 先写启动横幅：即使后面任何一步崩溃，也能在日志里看到“程序确实起来过”。
        // 日志写不进去时会自动降级到 %TEMP%，不会静默丢失。
        Logger.WriteStartupBanner(args);

        // 再挂异常记录，捕获初始化阶段的崩溃堆栈。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Logger.Error($"未处理异常: {e.ExceptionObject}");
        try
        {
            Run(args);
        }
        catch (Exception ex)
        {
            Logger.Error($"启动失败: {ex}");
            throw;
        }
    }

    /// <summary>
    /// 把自检的数据目录指到进程私有的临时目录。
    ///
    /// 用环境变量而不是 OverrideRootForTesting：AppPaths 原生就认这个变量，
    /// 且优先级最高，配置、日志、横幅全都自动跟着走，不用逐个调用点去改。
    /// 调用方已经显式设了（便携模式 / CI）就不覆盖 —— 那是明说的意图。
    ///
    /// 目录名带进程号：并行跑两个自检时互不干扰。
    /// 不主动清理：自检失败时留着目录才看得到现场。
    /// </summary>
    private static void EnterSelfTestSandbox()
    {
        string? existing = Environment.GetEnvironmentVariable(Utils.AppPaths.DataDirEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            return;
        }
        string sandbox = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "ThemeSwitcher-selftest-" + Environment.ProcessId);
        Environment.SetEnvironmentVariable(Utils.AppPaths.DataDirEnvironmentVariable, sandbox);
    }

    private static void Run(string[] args)
    {
        // 发布自检入口：只验证 exe 能否加载，不探测亮度、写配置或启动托盘。
        if (args.Contains("--verify-only", StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine("ThemeSwitcher 自检通过。");
            return;
        }

        // 路径诊断：把程序实际解析到的目录打印出来。
        // 排查「日志/配置写到哪去了」时用，比看代码可靠。
        if (args.Contains("--path-check", StringComparer.OrdinalIgnoreCase))
        {
            PathDiagnostics.Run();
            return;
        }

        // 托盘诊断：检查系统托盘结构、当前图标数量。
        // 用于排查「进程在跑但看不到托盘图标」。
        if (args.Contains("--tray-check", StringComparer.OrdinalIgnoreCase))
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            TrayProbe.Dump();
            return;
        }

        // 亮度诊断：逐台读显示器亮度范围，并做一次「设回当前值」的写入验证。
        // 用于排查「主题切了、亮度没跟着变」。
        if (args.Contains("--brightness-check", StringComparer.OrdinalIgnoreCase))
        {
            Environment.ExitCode = BrightnessDiagnostics.Run();
            return;
        }

        // 运行时诊断：报告本机装了什么 .NET，是否满足要求。
        // 供启动器（launcher）和排障使用。
        if (args.Contains("--runtime-check", StringComparer.OrdinalIgnoreCase))
        {
            RuntimeCheck.Result r = RuntimeCheck.Check();
            Console.WriteLine(r.Ok ? "OK" : "MISSING");
            Console.WriteLine("桌面运行时: " + (string.IsNullOrEmpty(r.DesktopVersion) ? "(无)" : r.DesktopVersion));
            Console.WriteLine("核心运行时: " + (string.IsNullOrEmpty(r.CoreVersion) ? "(无)" : r.CoreVersion));
            Console.WriteLine("说明: " + r.Message);
            Environment.ExitCode = r.Ok ? 0 : 2;
            return;
        }

        // 单实例门禁：拿不到独占权就立刻退出，
        // 不注册启动项、不创建第二个托盘图标、也不改动配置。
        //
        // 但**诊断入口必须豁免**：--self-test / --render-panel 是给开发与 CI 用的。
        // 以前它们排在门禁之后，而用户几乎总是开着托盘 —— 于是命令直接 return、
        // 退出码 0、一条断言都不跑，build.ps1 -Verify 的"逻辑自检"成了纯装饰。
        // （这是实测出来的：开着程序跑 --self-test，无输出、EXITCODE=0。）
        if (!IsDiagnosticRun(args))
        {
            _guard = SingleInstanceGuard.Acquire();
            if (!_guard.IsFirstInstance)
            {
                // 已有实例正在运行，直接退出。
                return;
            }
        }

        Logger.Info("启动 ThemeSwitcher，参数: " + string.Join(" ", args));
        Config config = ConfigStore.Load();
        Application.ThreadException += (_, e) =>
        {
            // 只记日志是不够的：WinForms 捕获 UI 线程异常后会**吞掉**它，
            // 界面继续「看起来正常」但实际已经失效。用户既看不到错误、
            // 也不知道该做什么，只能感觉「程序怪怪的」。
            // 这里补一次轻量的气泡提示，指向日志，不打断操作。
            Logger.Error($"UI 异常: {e.Exception}");
            try
            {
                MessageBox.Show(
                    "界面出现了一个内部错误，程序可能无法正常操作。\n\n" +
                    "详细信息已写入日志：\n" + Utils.Logger.LogPath + "\n\n" +
                    "如果界面不再响应，请退出后重新启动。",
                    "Theme Switcher",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
            }
            catch
            {
                // 连提示框都弹不出来时，至少日志已经写了。
            }
        };
        Logger.Info("准备初始化 WinForms 视觉样式。");
        try
        {
            ApplicationConfiguration.Initialize();
        }
        catch (Exception ex)
        {
            // EnableVisualStyles 会在临时目录创建激活上下文。
            // 若临时目录不可写（受限会话/安全软件），跳过视觉样式继续运行，
            // 而不是让托盘工具在启动阶段直接崩溃。
            Logger.Warn("视觉样式初始化失败，继续以兼容模式启动: " + ex.Message);
            try
            {
                Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            }
            catch
            {
            }
        }
        Logger.Info("WinForms 初始化完成。");

        // 调试入口：把面板绘制成 PNG，用于肉眼核对版式。
        // 不创建托盘、不写配置、不探测亮度，跑完即退出。
        if (args.Contains("--self-test", StringComparer.OrdinalIgnoreCase))
        {
            Environment.ExitCode = SelfTest.RunAll();
            return;
        }

        string? shotPath = GetArgValue(args, "--render-panel");
        if (shotPath != null)
        {
            try
            {
                // 支持 --dark / --light 强制指定明暗版本；都不给则跟随系统。
                bool? force = null;
                if (args.Contains("--dark", StringComparer.OrdinalIgnoreCase))
                {
                    force = true;
                }
                else if (args.Contains("--light", StringComparer.OrdinalIgnoreCase))
                {
                    force = false;
                }

                if (force.HasValue)
                {
                    FormRenderer.RenderPanelToFile(config, shotPath, force.Value);
                }
                else
                {
                    FormRenderer.RenderPanelToFile(config, shotPath);
                }

                // 渲染必须真的产出一个非空的 PNG 才算成功。
                // 以前这里只看有没有抛异常：磁盘满、路径不可写、GDI 句柄被占住
                // 都可能安静地写出 0 字节文件，而调用方拿到退出码 0，误以为门禁通过了。
                Console.WriteLine("已输出: " + shotPath);
                if (!FormRenderer.VerifyRendered(shotPath, out string problem))
                {
                    Logger.Error($"渲染面板失败（产出校验）: {problem}");
                    Console.WriteLine("渲染失败: " + problem);
                    Environment.ExitCode = 1;
                    return;
                }
                return;
            }
            catch (Exception ex)
            {
                Logger.Error("渲染面板失败: " + ex);
                Console.WriteLine("渲染失败: " + ex.Message);
                Console.WriteLine(ex.StackTrace);
                if (ex.InnerException != null)
                {
                    Console.WriteLine("---- 内部异常 ----");
                    Console.WriteLine(ex.InnerException.Message);
                    Console.WriteLine(ex.InnerException.StackTrace);
                }
                // 失败必须让调用方（build.ps1 / CI）看得见，不能假成功。
                Environment.ExitCode = 1;
                return;
            }
        }

        BrightnessCapability capability = BrightnessService.Detect();
        Logger.Info($"亮度调节能力探测: {capability}");

        using var scheduler = new SchedulerService(config);
        using var trayApp = new TrayApp(config, scheduler);
        Logger.Info("托盘图标已创建，准备启动调度器。");
        // 先建立托盘消息循环，再创建唤醒监听窗口。
        scheduler.Start();

        if (args.Contains("--show-panel", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("--show-settings", StringComparer.OrdinalIgnoreCase) ||
            args.Contains("--show-brightness", StringComparer.OrdinalIgnoreCase))
        {
            // 旧版的两个参数保留为别名，避免已有快捷方式失效。
            trayApp.ShowPanelOnStartup();
        }
        Application.Run(trayApp);
        Logger.Info("ThemeSwitcher 已退出。");
    }

    /// <summary>取形如 --name=value 或 --name value 的参数值。</summary>
    private static string? GetArgValue(string[] args, string name)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                // 下一个词如果又是个开关，说明用户把参数顺序写反了
                // （如 `--render-panel --dark out.png`）：不能把它当路径，
                // 否则会生成一个名叫 "--dark" 的文件，而 out.png 永远不会出现。
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    return args[i + 1];
                }
                return "panel.png";
            }
            if (a.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            {
                return a.Substring(name.Length + 1);
            }
        }
        return null;
    }
}
