using System;
using System.Globalization;
using System.IO;

namespace ThemeSwitcher.Utils;

/// <summary>
/// 极简日志。
///
/// 两条硬性要求：
///   1. **绝不抛异常**——日志写不进去不能拖垮程序；
///   2. **绝不静默丢弃**——写失败要留下痕迹，否则用户排查时最需要的日志恰好没有。
///
/// 路径由 <see cref="AppPaths"/> 统一解析，保证是绝对路径。
/// 之前直接用 Environment.GetFolderPath 的返回值，它在某些环境下是空串，
/// 导致日志被写到当前工作目录却无人知道。
/// </summary>
public static class Logger
{
    private const long MaxBytes = 1024 * 1024;

    private static readonly object Lock = new();

    private static string? _activePath;

    private static string? _lastFailure;

    /// <summary>当前使用的日志文件绝对路径。</summary>
    public static string LogPath => _activePath ?? AppPaths.LogFile;

    /// <summary>最近一次写入失败的原因；null 表示正常。</summary>
    public static string? LastFailure => _lastFailure;

    public static void Info(string message) => Write("INFO ", message);

    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        string line = string.Format(
            CultureInfo.InvariantCulture,
            "{0:yyyy-MM-dd HH:mm:ss} [{1}] {2}{3}",
            DateTime.Now, level, message, Environment.NewLine);

        lock (Lock)
        {
            // 主位置永远优先。
            //
            // 这里踩过一个坑：早期实现把「第一次写成功的路径」缓存起来，
            // 一旦因为临时原因落到 %TEMP%，后面就再也不会回到主位置，
            // 表现为「日志跑到临时目录去了、%APPDATA% 里始终没有」。
            // 现在每次都先试主位置，只有它真的写不进去才降级。
            string primary = AppPaths.LogFile;

            if (TryAppend(primary, line))
            {
                _activePath = primary;
                _lastFailure = null;
                return;
            }

            // 主位置失败 → 临时目录兜底（只用来留证据，不作为常态）。
            string fallback = Path.Combine(Path.GetTempPath(), "ThemeSwitcher", "app.log");
            if (TryAppend(fallback, line))
            {
                _activePath = fallback;
                _lastFailure = "主日志位置不可写，已临时改写到 " + fallback;
                return;
            }

            _activePath = null;
            _lastFailure = "日志无法写入：" + primary + " 与 " + fallback + " 均失败";
        }
    }

    private static bool TryAppend(string path, string line)
    {
        try
        {
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaxBytes)
            {
                File.Move(path, path + ".bak", overwrite: true);
            }

            File.AppendAllText(path, line);
            LastWriteException = null;
            return true;
        }
        catch (Exception ex)
        {
            // 关键：记下真实异常，不要只返回 false。
            // 之前这里用空 catch，导致「日志写不进去」这个现象
            // 查了整整几轮都定位不到原因——没有错误信息，只能猜。
            LastWriteException = ex;
            return false;
        }
    }

    /// <summary>最近一次写入失败的异常详情（用于排障）。</summary>
    public static Exception? LastWriteException { get; private set; }

    /// <summary>
    /// 启动横幅：在 Main 最开头调用。
    /// 即使后续崩溃，也能看到程序确实启动过、跑在哪套运行时上。
    /// </summary>
    public static void WriteStartupBanner(string[] args)
    {
        try
        {
            Info("===== 启动 =====");
            Info("版本: " + typeof(Logger).Assembly.GetName().Version);
            Info("运行时: " + Environment.Version);
            Info("64 位进程: " + Environment.Is64BitProcess);
            Info("系统: " + Environment.OSVersion);
            Info("参数: " + string.Join(" ", args));
            Info("程序路径: " + Environment.ProcessPath);
            Info("数据目录: " + AppPaths.Root);
            Info("日志路径: " + LogPath);
        }
        catch
        {
            // 横幅本身失败也不能影响启动。
        }
    }
}
