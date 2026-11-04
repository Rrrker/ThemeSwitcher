using System;
using System.IO;
using ThemeSwitcher.Utils;

namespace ThemeSwitcher;

/// <summary>
/// 路径诊断：把程序内部实际解析到的目录打印出来。
/// 用来排查「日志/配置写到哪去了」这类问题——
/// 光看代码看不出运行时的真实环境。
/// </summary>
internal static class PathDiagnostics
{
    public static int Run()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        Console.WriteLine("=== 环境信息 ===");
        Console.WriteLine("USERPROFILE              = " + Show(Environment.GetEnvironmentVariable("USERPROFILE")));
        Console.WriteLine("APPDATA                  = " + Show(Environment.GetEnvironmentVariable("APPDATA")));
        Console.WriteLine("TEMP                     = " + Show(Environment.GetEnvironmentVariable("TEMP")));
        Console.WriteLine("ProcessPath              = " + Show(Environment.ProcessPath));
        Console.WriteLine("CurrentDirectory         = " + Show(Environment.CurrentDirectory));

        Console.WriteLine();
        Console.WriteLine("=== GetFolderPath 返回值 ===");
        Console.WriteLine("ApplicationData          = '" + Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + "'");
        Console.WriteLine("LocalApplicationData     = '" + Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + "'");
        Console.WriteLine("UserProfile              = '" + Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "'");
        Console.WriteLine("Desktop                  = '" + Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + "'");

        Console.WriteLine();
        Console.WriteLine("=== 程序解析结果 ===");
        Console.WriteLine("AppPaths.Root            = " + AppPaths.Root);
        Console.WriteLine("AppPaths.ConfigFile      = " + AppPaths.ConfigFile);
        Console.WriteLine("AppPaths.LogFile         = " + AppPaths.LogFile);
        Console.WriteLine("Logger.LogPath           = " + Logger.LogPath);

        Console.WriteLine();
        Console.WriteLine("=== 写入测试 ===");
        Logger.Info("路径诊断写入测试");
        Console.WriteLine("Logger.LastFailure       = " + Show(Logger.LastFailure));
        Console.WriteLine("日志文件存在            = " + File.Exists(Logger.LogPath));

        if (File.Exists(Logger.LogPath))
        {
            var fi = new FileInfo(Logger.LogPath);
            Console.WriteLine("日志大小                = " + fi.Length + " bytes");
        }

        Console.WriteLine();
        Console.WriteLine("=== 当前工作目录下是否有误建的 ThemeSwitcher 目录 ===");
        string stray = Path.Combine(Environment.CurrentDirectory, "ThemeSwitcher");
        Console.WriteLine(stray + " 存在: " + Directory.Exists(stray));

        return 0;
    }

    private static string Show(string? s) => string.IsNullOrEmpty(s) ? "(空)" : s;
}
