using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using ThemeSwitcher.Models;

namespace ThemeSwitcher.Utils;

/// <summary>
/// 配置读写。
///
/// 路径统一走 <see cref="AppPaths"/>，保证是**绝对路径**。
/// 这里原本直接拼 Environment.GetFolderPath(ApplicationData)，
/// 而它在某些环境下返回空串，于是配置被写到当前工作目录去，
/// 表现为「改了设置但重启后没生效」——很难查。
/// </summary>
public static class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    /// <summary>应用数据目录（绝对路径）。</summary>
    public static string AppDirectory => AppPaths.Root;

    /// <summary>配置文件绝对路径。</summary>
    public static string ConfigPath => AppPaths.ConfigFile;

    public static Config Load()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                Logger.Info("配置文件不存在，使用默认配置: " + ConfigPath);
                return new Config();
            }

            string json = File.ReadAllText(ConfigPath);
            Config? config = JsonSerializer.Deserialize<Config>(json, JsonOpts);
            if (config == null)
            {
                Logger.Warn("配置文件为空，使用默认配置。");
                return new Config();
            }

            config.NormalizeRange();
            Logger.Info($"已加载配置: 模式={config.Mode}, 时段={config.LightStartMinutes}-{config.LightEndMinutes}, " +
                        $"深色亮度={config.DarkBrightness}, 浅色亮度={config.LightBrightness}");
            return config;
        }
        catch (Exception ex)
        {
            Logger.Warn("读取配置失败，使用默认配置: " + ex.Message);
            PreserveBrokenConfig();
            return new Config();
        }
    }

    /// <summary>
    /// 配置读坏了，先把原文件另存一份再回默认值。
    ///
    /// 为什么必须这么做：下一次保存会用默认值覆盖 config.json。
    /// 如果坏文件不先备份，用户唯一的诊断证据就被我们自己抹掉了——
    /// 之后想查「为什么设置突然全没了」已经无从下手。
    ///
    /// 备份命名带时间戳，不覆盖历史；清理只针对超过 5 份的旧备份，
    /// 避免长期使用后目录里堆满文件。
    /// </summary>
    private static void PreserveBrokenConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath))
            {
                return;
            }

            string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string broken = Path.Combine(AppPaths.Root, $"config.broken-{stamp}.json");
            File.Copy(ConfigPath, broken, overwrite: true);
            Logger.Warn("已保留损坏的配置文件副本: " + broken);

            // 只保留最近 5 份，避免无限堆积。
            var old = new DirectoryInfo(AppPaths.Root)
                .GetFiles("config.broken-*.json")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .Skip(5);
            foreach (FileInfo f in old)
            {
                try
                {
                    f.Delete();
                }
                catch
                {
                    // 删不掉就算了，不能因为清理失败影响启动。
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn("保留损坏配置副本失败: " + ex.Message);
        }
    }

    /// <summary>
    /// 配置读写的互斥门。
    ///
    /// 为什么需要：<c>Config</c> 是可变对象，调度器在**线程池**线程读它，
    /// 面板在 **UI 线程**改它（拖弧线、切模式、拖亮度）。
    /// `int` / `bool` 的读写本身是原子的，不会崩溃，但
    /// <c>LightStartMinutes</c> 与 <c>LightEndMinutes</c> 是一对，
    /// 读方可能看到「新起点 + 旧终点」这种从未真实存在过的组合，
    /// 于是按一个不可能存在的时段算出错误主题。
    ///
    /// 约定：任何「改一个以上字段」或「一次读一个以上字段」的代码
    /// 都必须持有此门。单字段读写可以不加，但为省事统一加也无害。
    /// </summary>
    public static object Gate { get; } = new();

    /// <summary>
    /// 保存配置，**并告诉调用方到底成没成**。
    ///
    /// 原来这里是 <c>void</c>：失败只写一行日志就吞掉了。
    /// 结果是用户改了设置、界面照常显示新值、看起来一切正常，
    /// 重启后设置却没了 —— 而且全程没有任何可见迹象。这属于
    /// 「沉默地丢用户数据」，比直接报错糟得多。
    ///
    /// 现在返回 <c>false</c> 表示「没写进去」，界面必须据此给出克制但
    /// 明确的反馈；返回 <c>true</c> 才代表文件真的落盘了。
    /// </summary>
    public static bool Save(Config config)
    {
        string tmp = ConfigPath + ".tmp";
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            string json = JsonSerializer.Serialize(config, JsonOpts);

            // 先写临时文件再整体替换，避免写到一半断电把配置弄坏。
            //
            // 仅靠 File.Move 只保证「改名」这一步是原子的，
            // 不保证临时文件的内容真的落到了磁盘：操作系统可能还在写缓存里。
            // 断电时会出现「名字换过来了、内容是空的/半截」。
            // 因此显式 Flush(true)：把文件数据与元数据都刷到物理磁盘再改名。
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            File.Move(tmp, ConfigPath, overwrite: true);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("保存配置失败: " + ex.Message + "（路径: " + ConfigPath + "）");

            // 失败后清掉可能残留的半写临时文件。
            // 不清的话，每次失败都会在原地留一个 config.json.tmp；
            // 用户看到目录里莫名多出文件，而且下次排查会误以为它是有效配置。
            try
            {
                if (File.Exists(tmp))
                {
                    File.Delete(tmp);
                }
            }
            catch
            {
                // 删不掉也不影响返回值，最坏是留个垃圾文件。
            }

            return false;
        }
    }
}
