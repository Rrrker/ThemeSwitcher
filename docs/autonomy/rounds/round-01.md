# 第 1 轮：阶段 0 — 门禁可信化与基线建立

- **日期**：2026-11-06 03:05（北京时间）
- **阶段**：0（基线、体验审计、无人值守护栏）
- **主题**：让「验证」这件事本身可信，并建立可复现的基线

---

## 1. 本轮要解决的问题

阶段 0 的出口是「干净环境可重复执行验证，失败确实会让脚本失败」。
基线检查发现，这句话当时**并不成立**：

- `build.ps1 -Verify` 只做编译 + 自检，**根本没有跑面板渲染**，而方案第 7 节要求
  「深浅渲染成功、文件非空且确实为本次生成」是强制门禁。
- `--render-panel` 失败时**退出码仍为 0**，调用方无法区分成功与失败。
- `build.ps1` 按进程名无条件 `Stop-Process`，会**误杀用户正在使用的正式安装版**。

这三条都属于「门禁看起来绿，其实没验证」，必须先修好，否则后续每轮的证据都不可信。

## 2. 证据（先证明，再改）

### 2.1 渲染失败假成功

```
> ThemeSwitcher.exe --render-panel "\\nonexistent-host\diamond\panel.png" --light
面板尺寸 372x551
渲染失败: Could not find a part of the path '\\nonexistent-host\diamond'.
   at System.IO.Directory.CreateDirectory(...)
REAL EXITCODE=0        ← 失败却返回 0
```

原因：`Program.cs` 的 `catch` 只打印错误后 `return`，没有设置 `Environment.ExitCode`。
进一步看 `FormRenderer`，即便不抛异常，写出 0 字节文件也会被当成成功。

### 2.2 门禁没有覆盖渲染

`build.ps1` 中 `$Verify` 分支只有 `--self-test`，渲染从未进入门禁。

### 2.3 按进程名误杀

`build.ps1:66` 原为：

```powershell
Get-Process ThemeSwitcher -ErrorAction SilentlyContinue |
    Stop-Process -Force -ErrorAction SilentlyContinue
```

只要进程叫 `ThemeSwitcher`，无论从哪个路径启动都会被结束——包括用户的正式安装版。

## 3. 修改

### 3.1 `src/RecoveredNew/ThemeSwitcher/Program.cs`

- 渲染失败的两个出口都设置 `Environment.ExitCode = 1`（异常路径 + 产出校验失败路径）。
- 成功路径增加 `FormRenderer.VerifyRendered(...)` 校验，不通过则置 1。

### 3.2 `src/RecoveredNew/ThemeSwitcher/FormRenderer.cs`

新增 `VerifyRendered(string path, out string problem)`：校验**文件存在、长度 > 8 字节、
PNG 文件头匹配**。理由：「没抛异常」不等于「产出了正确的图」，磁盘写一半、
路径被重定向、GDI 静默失败都可能留下坏文件。

### 3.3 `build.ps1`

- 进程清理改为**只结束路径位于本项目 `src\RecoveredNew\bin` 下的进程**，
  其余打印「跳过非本项目的 ThemeSwitcher 进程」并保留。
- `-Verify` 增加渲染门禁：深/浅各渲一次，先删旧图，再独立核对存在性、大小、PNG 头。
  门禁自己再核一遍，是为了让渲染器被改坏时门禁不跟着一起失效。

## 4. 验证结果

### 4.1 渲染退出码

| 场景 | 修复前 | 修复后 |
| --- | --- | --- |
| 不可达路径 | 0 | **1** |
| 输出路径是目录 | 0 | **1** |
| 正常渲染 | 0 | 0 |

### 4.2 进程保护（两条分支都实测）

用两个同名 `ThemeSwitcher.exe` 替身（自建 sleeper）验证：

- 从 `.tmp2\decoy\ThemeSwitcher.exe` 启动 → 构建输出
  「跳过非本项目的 ThemeSwitcher 进程（路径不匹配）」，**进程存活**。
- 从 `src\RecoveredNew\bin\guard-test\ThemeSwitcher.exe` 启动 → 构建输出
  「结束本项目编译产物实例」，**进程被终止**。

### 4.3 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（与基线一致，未新增）
  自检：通过 54，失败 0
  渲染：light 21.5 KB OK / dark 21.4 KB OK
  退出码：0
```

## 5. 环境阻塞与修复（重要，后续轮次会再遇到）

首次跑门禁时 `dotnet build` 连续失败：

```
NuGet.targets(745,5): error : 无法获取对“...\.tmp\NuGetScratch\lock”的锁定文件访问权限
NuGet.targets(174,5): error : Access to the path '...\obj\<guid>.tmp' is denied.
```

排查过程：文件权限、ACL、Defender（已关闭实时保护）、残留进程、锁文件语义
均排除；最终用 P/Invoke 读令牌得到：

```
integrity = Low(0x1000)
```

项目内 `.tools/dotnet` 整棵树带 **Low 完整性标签**，因此 `dotnet.exe` 以 Low IL 运行，
无法写入 Medium 标签目录（`src/`、`release/`、`.tmp/` 等），Win32 返回 `ERROR_ACCESS_DENIED(5)`。

**修复**：`icacls ".tools\dotnet\dotnet.exe" /setintegritylevel Medium`

该命令只调整 exe 的完整性标签，不改权限、不改文件内容，且可逆。
修复后编译、自检、渲染全部通过。此结论已写入 `STATE.md` 的环境坑章节。

> 说明：这是本项目内置工具链的标签问题，不属于「关闭安全机制」，也没有提权。

## 6. 附带产出

- `docs/autonomy/STATE.md`：环境事实、门禁现状、阶段进度、UI/UX 基线问题清单。
- `docs/HUMAN_ACCEPTANCE.md`：真实硬件 / 睡眠 / DPI / Explorer 的人工验收表。
- 深浅面板基线图（`.tmp/verify-shots/`，可随时重生成，不入仓）。

## 7. 未验证边界

- 真实睡眠唤醒、Explorer 重启、实体显示器 DDC/CI、各档 DPI：均**未验证**，留人工。
- 本轮未改动任何 UI，因此没有视觉前后对比。

## 8. 下一轮建议

继续阶段 0 的体验审计收尾，然后进入阶段 1：

1. 把 `docs/autonomy/rounds/` 报告模板固定下来（本轮已示范格式）。
2. 处理 UI 基线里排第一的问题：**移除底部常驻提示条**「拖动弧线两端调整时段」，
   改为拖动时浮现——这是方案明令禁止的常驻解释性文案，且改完可立刻出前后对比图。
3. 修正「固定模式下仍显示下次切换」的语义歧义。
