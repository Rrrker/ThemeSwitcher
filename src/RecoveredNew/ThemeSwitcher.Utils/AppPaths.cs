using System;
using System.IO;

namespace ThemeSwitcher.Utils;

/// <summary>
/// 解析应用数据目录。
///
/// 这里踩过一个坑：<c>Environment.GetFolderPath(ApplicationData)</c> 在某些环境下
/// 会返回**空字符串**（USERPROFILE 被覆盖、受限会话、漫游配置目录不存在等）。
/// 如果直接拿它去 <c>Path.Combine</c>，会得到一个**相对路径**
/// （比如 "ThemeSwitcher"），于是配置和日志被悄悄写到当前工作目录，
/// 表现为「程序正常但找不到日志」——排查起来非常费劲。
///
/// 所以统一在这里解析，并且保证：
///   1. 永远返回**绝对路径**；
///   2. 拿不到漫游目录就退到 LocalApplicationData；
///   3. 还不行就用 EXE 所在目录下的 Data 子目录；
///   4. 实在都不行才用临时目录。
/// </summary>
public static class AppPaths
{
    private const string FolderName = "ThemeSwitcher";

    /// <summary>
    /// 数据目录覆盖环境变量名。
    ///
    /// 用途有两类：
    ///   1. **测试隔离**：门禁跑 smoke test / 自检时，绝不能往用户真实的
    ///      <c>%APPDATA%\ThemeSwitcher\app.log</c> 里追加记录，否则用户
    ///      真正要排查的「上次睡眠唤醒」日志会被测试启动日志淹没；
    ///   2. **便携使用**：把数据放在 exe 旁边，不写用户漫游目录。
    ///
    /// 注意不能靠改 <c>APPDATA</c> 环境变量来实现：
    /// <c>Environment.GetFolderPath</c> 走的是 Shell API / 用户配置，
    /// 不读该环境变量，改了也不生效。
    /// </summary>
    public const string DataDirEnvironmentVariable = "THEMESWITCHER_DATA_DIR";

    private static string? _root;

    /// <summary>
    /// 仅测试用：把数据目录改到指定位置，让测试完全不碰真实用户配置。
    ///
    /// 为什么需要它：负向用例（保存失败、坏配置、半写文件）必须在**可预期的
    /// 路径**上制造，否则要么污染用户数据，要么因为找不到可复现的失败条件而
    /// 变成「测了个寂寞」。生产代码从不调用。
    /// </summary>
    internal static void OverrideRootForTesting(string? root) => _root = root;

    /// <summary>配置与日志的根目录（绝对路径）。</summary>
    public static string Root => _root ??= Resolve();

    /// <summary>配置文件路径。</summary>
    public static string ConfigFile => Path.Combine(Root, "config.json");

    /// <summary>日志文件路径。</summary>
    public static string LogFile => Path.Combine(Root, "app.log");

    private static string Resolve()
    {
        // 0) 显式覆盖（测试隔离 / 便携模式）。最高优先级：
        //    调用方明说了要放哪，就不该再被系统目录抢走。
        string? overridden = SafeConfiguredRoot();
        if (overridden != null)
        {
            return overridden;
        }

        // 1) 漫游 AppData（正常情况）
        string roaming = SafeFolder(Environment.SpecialFolder.ApplicationData);
        if (roaming != null)
        {
            return Ensure(Path.Combine(roaming, FolderName));
        }

        // 2) 本地 AppData（漫游不可用时的常规降级）
        string local = SafeFolder(Environment.SpecialFolder.LocalApplicationData);
        if (local != null)
        {
            return Ensure(Path.Combine(local, FolderName));
        }

        // 3) EXE 同目录下的 Data（便携式运行）
        try
        {
            string? exeDir = Path.GetDirectoryName(Environment.ProcessPath);
            if (!string.IsNullOrEmpty(exeDir))
            {
                return Ensure(Path.Combine(exeDir, "Data"));
            }
        }
        catch
        {
            // 忽略，继续降级。
        }

        // 4) 临时目录兜底
        return Ensure(Path.Combine(Path.GetTempPath(), FolderName));
    }

    /// <summary>
    /// 读取 <see cref="DataDirEnvironmentVariable"/> 指定的目录。
    /// 只接受绝对路径；非法或不存在就返回 null，继续走常规降级链。
    /// </summary>
    private static string? SafeConfiguredRoot()
    {
        try
        {
            string? raw = Environment.GetEnvironmentVariable(DataDirEnvironmentVariable);
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }
            if (!Path.IsPathRooted(raw))
            {
                // 相对路径的含义取决于当前工作目录，对托盘程序不可靠。
                return null;
            }
            return Ensure(raw);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 取某个特殊目录，并**确保结果可用**。
    /// GetFolderPath 返回空串、或返回一个不存在的路径，都视为失败。
    /// </summary>
    private static string? SafeFolder(Environment.SpecialFolder folder)
    {
        try
        {
            string path = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(path))
            {
                return null;
            }
            // 必须是绝对路径，否则会被当成相对当前工作目录。
            if (!Path.IsPathRooted(path))
            {
                return null;
            }
            return path;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>确认目录存在，返回绝对路径。建不出来就继续往外抛给调用方降级。</summary>
    private static string Ensure(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
        }
        catch
        {
            // 建不出来也返回路径，让写入方在真正失败时报错。
        }
        return Path.GetFullPath(path);
    }
}

