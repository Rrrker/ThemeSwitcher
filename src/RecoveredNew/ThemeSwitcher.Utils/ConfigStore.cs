using System;
using System.IO;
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
            return new Config();
        }
    }

    public static void Save(Config config)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            string json = JsonSerializer.Serialize(config, JsonOpts);

            // 先写临时文件再整体替换，避免写到一半断电把配置弄坏。
            string tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, ConfigPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Logger.Error("保存配置失败: " + ex.Message + "（路径: " + ConfigPath + "）");
        }
    }
}
