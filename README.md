# ThemeSwitcher

[![Release](https://img.shields.io/github/v/release/Rrrker/ThemeSwitcher)](https://github.com/Rrrker/ThemeSwitcher/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8.0%20Desktop-blueviolet)](https://dotnet.microsoft.com/download/dotnet/8.0)

Windows 托盘小工具：按时间自动切换系统浅色 / 深色主题，可联动调节显示器亮度。

> 一个托盘图标，一个快捷面板，没有设置窗口。左键点开就能改完所有选项。
>
> **不想编译？** 直接去 [Releases](https://github.com/Rrrker/ThemeSwitcher/releases/latest)
> 下载 zip，解压后双击 `ThemeSwitcher.exe` 即可。

---

## 特性

- **24 小时弧线**：琥珀色光带表示「浅色时段」，两端可拖，松手吸附到 15 分钟并缓动落位。
- **光带上一枚「现在」的点**：蓝色小点标出此刻在一整天里的位置，和左上角时钟同一个值。
  固定模式下弧线整块变淡、不可拖、不再画这个点 —— 因为此时时段不参与任何决定。
- **颜色各管一件事**：蓝色 = 「现在」和可交互元素（开关、滑条、焦点）；琥珀 = 只表示浅色时段。
  小字号强调文字用更深的 AccentText，保证 4.5:1。
- **亮度自动记忆**：把亮度拖到 60%，当前主题就记住这个值，切回来时自动还原。
- **深浅双主题**：面板跟随系统主题自动换色；托盘右键菜单与面板共用同一套颜色。
- **按 DPI 等比缩放**：125% / 150% 屏幕上间距、圆角、控件高度一起放大，不只是字变大。
- **无管理员权限**：只写 `HKCU` 和 DDC/CI，不需要提权（提权反而会让开机自启失效）。

## 运行要求

- Windows 10 / 11
- **.NET 8 桌面运行时**或更高版本（8 / 9 / 10 均可，项目已启用 `RollForward=LatestMajor`）

如果没装运行时，程序会直接弹 Microsoft 的英文错误框。可用下面的命令自查：

```powershell
ThemeSwitcher.exe --runtime-check
```

下载地址：<https://dotnet.microsoft.com/download/dotnet/8.0>（选「.NET Desktop Runtime」）

## 使用

| 操作 | 效果 |
| --- | --- |
| 左键托盘图标 | 展开 / 收起快捷面板 |
| 右键托盘图标 | 手动切浅色 / 深色、打开面板、退出 |

面板内可调：主题模式（浅色 / 自动 / 深色）、浅色时段、屏幕亮度、开机自启、切换主题时联动亮度。

> 手动切换主题会自动退出「自动」模式，否则调度器会在 30 秒内把它改回去。

**配置文件与日志**：`%APPDATA%\ThemeSwitcher\`
- `config.json` — 设置
- `app.log` — 运行日志（含唤醒校正、周期校正记录）

> 新图标在 Windows 11 上默认收在任务栏的 `^` 溢出区里，可以拖到常驻区。

## 编译

需要 **.NET 8 SDK 或更高版本**（注意：只装运行时不够，需要 SDK）。

```powershell
# 编译
pwsh -File build.ps1

# 编译 + 逻辑自检 + 深浅面板渲染校验
pwsh -File build.ps1 -Verify

# 编译 + 发布到 release/，并自动做发布校验
# （必备文件、SHA256SUMS.txt、启动 smoke test）
pwsh -File build.ps1 -Publish
```

脚本会自动选择 SDK：优先用系统的 `dotnet`，找不到则退回项目内的 `.tools/dotnet`（如果存在）。

也可以直接用 dotnet 命令：

```powershell
dotnet build src/RecoveredNew/ThemeSwitcher.csproj -c Release

dotnet publish src/RecoveredNew/ThemeSwitcher.csproj -c Release -r win-x64 `
    --self-contained false -o release
```

发布产物约 700 KB，**不含运行时**，目标机需要装 .NET 桌面运行时。

## 调试与自检

界面是 WinForms 全自绘，靠读代码无法确认弧线、字号、间距是否正确，所以内置了几个命令行入口：

```powershell
# 逻辑自检：时段、模式、亮度记忆、弧线几何、配置迁移与损坏恢复、
# 主题双值一致性、主题变化通知的广播参数、亮度唤醒后重试、启动项、单实例、
# 禁用控件、调度决策、自检隔离
# 共 207 项断言，全部通过返回 0，适合接进 CI
# 自检自动跑在隔离沙箱里，不碰真实的配置、日志和显示器
ThemeSwitcher.exe --self-test

# 把面板离屏渲染成 PNG，用于核对版式
ThemeSwitcher.exe --render-panel panel.png --dark
ThemeSwitcher.exe --render-panel panel.png --light

# 检查本机 .NET 运行时是否满足要求
ThemeSwitcher.exe --runtime-check

# 打印实际解析到的配置 / 日志目录（排查「找不到日志」时用）
ThemeSwitcher.exe --path-check

# 亮度诊断：逐台读显示器亮度范围，再做一次「设回当前值」的写入验证
# （屏幕亮度不变）。排查「主题切了、亮度没跟着变」时直接跑它。
# 退出码：0 可调且写入成功 / 1 读得到但写不进 / 2 读不到
ThemeSwitcher.exe --brightness-check
```

## 项目结构

```
src/RecoveredNew/
  ThemeSwitcher/
    Program.cs              入口，含各命令行开关
    TrayApp.cs              托盘图标与右键菜单
    SelfTest.cs             207 项逻辑自检
    FormRenderer.cs         离屏渲染面板截图
    PathDiagnostics.cs      路径诊断
    BrightnessDiagnostics.cs 亮度诊断（逐台探测 + 写入验证）
  ThemeSwitcher.Forms/
    QuickPanelForm.cs       快捷面板（唯一界面）
  ThemeSwitcher.UI/
    ThemeTokens.cs          深 / 浅两套设计变量（颜色、字号、圆角），菜单与面板共用
    UiScale.cs              设计像素 → 当前 DPI 的换算（自绘界面必须手动缩放）
    Anim.cs                 统一的补间动画器：一条曲线、三档时长、只改绘制不改布局
    TabularText.cs          等宽数字排版（时钟不能每跳一分钟就左右抖）
    UiIcons.cs              16px 统一图标的绘制路径
    ClockText.cs            大号时钟控件（等宽数字）
    ArcGeometry.cs          弧线的贝塞尔采样、反解、吸附
    ArcControl.cs           24 小时弧线（可拖端点 + 刻度 + 时间气泡）
    SegmentedControl.cs     三选一分段控件
    SliderControl.cs        亮度滑条
    ToggleSwitch.cs         开关
    IBackdropProvider.cs    子控件复用父容器渐变，避免出现纯色方块
  ThemeSwitcher.Core/       主题、亮度、调度、开机启动
  ThemeSwitcher.Models/     Config（含 ThemeMode 与亮度记忆）
  ThemeSwitcher.Native/     Win32 互操作
  ThemeSwitcher.Utils/      配置读写、日志、路径解析、运行时检测
mockups/                    设计稿（HTML + CSS），可用浏览器直接打开
```

## 实现说明

- **主题切换**：写 `HKCU\...\Themes\Personalize` 下的 `AppsUseLightTheme` 与 `SystemUsesLightTheme`，再广播 `WM_SETTINGCHANGE`。
- **亮度**：优先 DDC/CI（`dxva2.dll`），失败回退 WMI。
- **定时策略**：定时器只负责「提醒检查」，需要哪个主题永远由当前时间决定。因此电脑睡眠错过时间点后，唤醒或下一次周期检查仍能校正。
- **开机自启**：`HKCU\...\Run`，保存时更新路径，不追加重复项。

## 已知限制

- 浅色时段不支持跨零点（如 22:00 → 06:00），因为界面上的弧线按「开始 < 结束」绘制。
- 显示器亮度依赖 DDC/CI，部分外接屏或转接器不支持；此时滑条会显示为禁用。
- 睡眠唤醒、托盘图标、硬件调光属于系统交互，无法在自动化测试中覆盖，需要日常使用中观察 `app.log`。

## 来源

源码最初由 ILSpy 从旧版 exe 反编译得到，v1.2 的界面层已按设计稿完全重写。

> 反编译的原始产物（旧版 `SettingsForm`、`BrightnessPopupForm`、`FlatButton` 等）
> 未纳入仓库。如需查阅，可用 `ilspycmd` 自行反编译旧版 exe。

## 许可证

[MIT](LICENSE)
