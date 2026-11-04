using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace ThemeSwitcher.Utils;

/// <summary>
/// .NET 运行时检测。
///
/// 背景：程序发布为**框架依赖**（几十 KB），不打包运行时。
/// 这样体积小、启动快，也不必把原生库解压到 %TEMP%。
/// 代价是目标机器必须装有合适的 .NET 桌面运行时。
///
/// 但「必须装 .NET」和「必须装 .NET 8」是两件事：
/// 我们把 RollForward 设成 LatestMajor，所以装了 .NET 9 / 10 也能跑。
/// 这里负责给出准确的判断，而不是让用户对着
/// 「You must install or update .NET」这种提示干瞪眼。
/// </summary>
public static class RuntimeCheck
{
    /// <summary>应用程序要求的最低主版本。</summary>
    public const int RequiredMajor = 8;

    /// <summary>.NET 桌面运行时下载页（含自动推荐版本）。</summary>
    public const string DownloadUrl = "https://dotnet.microsoft.com/download/dotnet/8.0";

    /// <summary>检测结果。</summary>
    public sealed record Result(
        bool Ok,
        string DesktopVersion,
        string CoreVersion,
        string Message);

    /// <summary>
    /// 检查本机是否装有能运行本程序的桌面运行时。
    ///
    /// 判断依据不只是版本号：WinForms 依赖 Microsoft.WindowsDesktop.App，
    /// 只有 Microsoft.NETCore.App 是不够的（这一点经常被忽略）。
    /// </summary>
    public static Result Check()
    {
        // 不能只查一个位置。开发/调试时程序可能由项目内的 dotnet 启动，
        // 那时 DOTNET_ROOT 指向项目内 SDK，看不到系统安装的运行时。
        // 所以把所有候选根目录都扫一遍，取最合适的结果。
        var roots = FindAllDotnetRoots();
        if (roots.Count == 0)
        {
            return new Result(false, "", "", 找不到运行时());
        }

        // 逐个根目录看，优先选桌面运行时版本最高的那个。
        string? bestDesktop = null;
        string? bestCore = null;
        string? anyCore = null;

        foreach (string root in roots)
        {
            string? desktop = HighestVersion(Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App"));
            string? core = HighestVersion(Path.Combine(root, "shared", "Microsoft.NETCore.App"));

            if (core != null && (anyCore == null || Compare(core, anyCore) > 0))
            {
                anyCore = core;
            }

            if (desktop == null)
            {
                continue;
            }

            if (bestDesktop == null || Compare(desktop, bestDesktop) > 0)
            {
                bestDesktop = desktop;
                bestCore = core;
            }
        }

        string desktopVer = bestDesktop ?? "";
        string coreVer = bestCore ?? anyCore ?? "";

        if (bestDesktop == null)
        {
            return new Result(false, "", coreVer,
                "本机已安装 .NET，但缺少「Windows 桌面运行时」。\r\n" +
                "本程序是桌面程序，只有 Microsoft.NETCore.App 无法运行。");
        }

        int major = ParseMajor(bestDesktop);
        if (major < RequiredMajor)
        {
            return new Result(false, desktopVer, coreVer,
                $"本机的桌面运行时版本为 {desktopVer}，低于本程序要求的最低版本 {RequiredMajor}.0。");
        }

        return new Result(true, desktopVer, coreVer,
            $"桌面运行时 {desktopVer}");
    }

    /// <summary>按“主.次.修订”比较两个版本字符串，不按字符串排序。</summary>
    private static int Compare(string a, string b)
    {
        Version va = Version.TryParse(NormalizeVersion(a), out Version? x) ? x : new Version(0, 0);
        Version vb = Version.TryParse(NormalizeVersion(b), out Version? y) ? y : new Version(0, 0);
        return va.CompareTo(vb);
    }

    private static string 找不到运行时()
    {
        return "本机没有找到 .NET 运行时。";
    }

    /// <summary>
    /// 收集所有可能的 dotnet 安装根目录。
    ///
    /// 为什么要“所有”：程序可能由项目内的 dotnet 启动（开发/调试），
    /// 那时 DOTNET_ROOT 指向项目内 SDK，但本机实际还装了系统级 .NET。
    /// 只看一个会误报“缺少运行时”。
    /// </summary>
    private static List<string> FindAllDotnetRoots()
    {
        var roots = new List<string>();

        void Add(string? candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                return;
            }
            try
            {
                if (!Directory.Exists(Path.Combine(candidate, "shared")))
                {
                    return;
                }
                string full = Path.GetFullPath(candidate);
                if (!roots.Contains(full, StringComparer.OrdinalIgnoreCase))
                {
                    roots.Add(full);
                }
            }
            catch
            {
                // 路径非法，忽略。
            }
        }

        // 1) 环境变量
        Add(Environment.GetEnvironmentVariable("DOTNET_ROOT"));
        Add(Environment.GetEnvironmentVariable("DOTNET_ROOT_X64"));
        Add(Environment.GetEnvironmentVariable("DOTNET_ROOT(x86)"));

        // 2) dotnet 自己报告的路径
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = "--list-runtimes",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using Process? p = Process.Start(psi);
            if (p != null)
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit(3000);
                foreach (Match m in Regex.Matches(output, @"\[(.+?)\]"))
                {
                    // ...\shared\Microsoft.WindowsDesktop.App\9.0.22
                    DirectoryInfo? appDir = Directory.GetParent(m.Groups[1].Value);
                    DirectoryInfo? sharedDir = appDir?.Parent;
                    if (sharedDir?.Parent != null)
                    {
                        Add(sharedDir.Parent.FullName);
                    }
                }
            }
        }
        catch
        {
            // dotnet 不在 PATH。
        }

        // 3) 标准安装位置
        Add(@"C:\Program Files\dotnet");
        Add(@"C:\Program Files (x86)\dotnet");
        Add(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "dotnet"));

        // 4) 当前进程所在的 dotnet（项目内 SDK 的情况）
        try
        {
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            while (!string.IsNullOrEmpty(exeDir))
            {
                if (Directory.Exists(Path.Combine(exeDir, "shared")))
                {
                    Add(exeDir);
                    break;
                }
                DirectoryInfo? parent = Directory.GetParent(exeDir);
                exeDir = parent?.FullName;
            }
        }
        catch
        {
            // 忽略。
        }

        return roots;
    }

    /// <summary>取某个运行时目录下的最高版本号（按语义排序，不是字符串排序）。</summary>
    private static string? HighestVersion(string dir)
    {
        try
        {
            if (!Directory.Exists(dir))
            {
                return null;
            }
            return Directory.GetDirectories(dir)
                .Select(d => Path.GetFileName(d))
                .Where(IsVersionLike)
                .OrderByDescending(v => Version.TryParse(NormalizeVersion(v), out Version? ver) ? ver : new Version(0, 0))
                .FirstOrDefault();
        }
        catch
        {
            return null;
        }
    }

    private static bool IsVersionLike(string name) =>
        Regex.IsMatch(name, @"^\d+\.\d+");

    /// <summary>把 "9.0.22" 这类补成可解析的 Version（预览版后缀先去掉）。</summary>
    private static string NormalizeVersion(string v)
    {
        Match m = Regex.Match(v, @"^(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success)
        {
            return "0.0.0";
        }
        string patch = m.Groups[3].Success ? m.Groups[3].Value : "0";
        return $"{m.Groups[1].Value}.{m.Groups[2].Value}.{patch}";
    }

    private static int ParseMajor(string version)
    {
        Match m = Regex.Match(version, @"^(\d+)");
        return m.Success && int.TryParse(m.Groups[1].Value, out int v) ? v : 0;
    }
}
