# 第 14 轮：阶段 6 — 发布可复现、可校验

- **日期**：2026-11-06 04:18（北京时间）
- **阶段**：6（发布工程与独立审查，前半段）
- **主题**：`-Publish` 只搬文件不校验；发布产物无从核对

---

## 1. 本轮要解决的问题

`build.ps1 -Publish` 只做了两件事：`dotnet publish` 到 `release/`、打印文件大小。
但「publish 退出码为 0」**不等于**产物可交付：

- 文件可能缺失或为空；
- 没有 SHA256，用户无法核对「我装的是不是这一份」；
- 没有真正启动过，可能一运行就崩。

原来的 `verify_release.ps1` 只做启动 smoke test，且没有清单与哈希。

## 2. 修改

### 2.1 `tests/verify_release.ps1` 重写

三段式校验，任一失败即非零退出：

1. **必备文件**：exe / dll / runtimeconfig / deps.json 存在且非空；
2. **SHA256 与清单**：逐个文件算哈希，写出 `release/SHA256SUMS.txt`；
3. **启动 smoke test**：以 `--verify-only` 运行真实 exe，20 秒超时，
   非零退出即判失败。

顺带修掉一个原有缺陷：输出重定向文件写到 `$env:TEMP`，
在受限环境下可能不可写；改为写到项目内 `.tmp/bundle-extract/`，
与已有的单文件解压目录保持一致。

另外把错误流也一并重定向并清理，避免在 `release/` 或临时目录留下垃圾。

### 2.2 `build.ps1 -Publish` 接入校验

publish 成功后自动调用 `verify_release.ps1`，失败则整体失败。
同时把 `SHA256SUMS.txt` 从文件列表里排除，避免「校验产物本身」出现在清单里。

### 2.3 版本号 1.2.0 → 1.3.0

`Assembly` / `File` / `Package` 三个版本一起改，产物实测：

```
(Get-Item release\ThemeSwitcher.dll).VersionInfo.FileVersion   ->   1.3.0.0
```

### 2.4 新增 `CHANGELOG.md`

方案要求「README、CHANGELOG、人工验收清单、最终报告与候选发布包一致」。
此前仓库没有 CHANGELOG。本版按 Keep a Changelog 结构补齐，
内容严格对应本会话实际做过的修复，没有虚构成就。

## 3. 验证结果

### 3.1 完整发布流程

```
pwsh -NoProfile -File .\build.ps1 -Verify -Publish
```

输出（节选）：

```
===== 必备文件 =====
  OK  ThemeSwitcher.exe                     174.5 KB
  OK  ThemeSwitcher.dll                     162.0 KB
  OK  ThemeSwitcher.runtimeconfig.json        0.5 KB
  OK  ThemeSwitcher.deps.json                 1.5 KB

===== SHA256 与清单 =====
  b2d6e7e991dc9ef1  System.Management.dll
  160d6d57c622f7a5  ThemeSwitcher.deps.json
  d1c5719cb3bc3dcd  ThemeSwitcher.dll
  5fedda9fac69a460  ThemeSwitcher.exe
  414ca6b0681282fe  ThemeSwitcher.pdb
  ccd6e2f1e22dd865  ThemeSwitcher.runtimeconfig.json

已写出清单: release\SHA256SUMS.txt（6 个文件）

===== 启动 smoke test =====
  退出码: 0
  启动 smoke test 通过

完成。   EXIT=0
```

### 3.2 产物版本核对

```
(Get-Item release\ThemeSwitcher.dll).VersionInfo.FileVersion
1.3.0.0
```

### 3.3 自检数字同步

README 中的「54 项」同步为 138 项，与 `--self-test` 实际输出一致
（第 13 轮结束时为 138）。

## 4. 未验证边界

- **没有真实卸载/覆盖安装流程**：只在干净 `release/` 目录里验证。
  「用户先退出旧版再替换」的步骤写进了 README 与验收清单，但未实际执行。
- **未做代码签名**：产物无数字签名，Windows SmartScreen 会提示未知发布者。
  签名需要证书，超出本任务授权范围。
- **未验证自包含版本**：方案规定只有用户明确要求才构建约 68MB 的自包含版。
- **独立 review 尚未执行**（本轮只完成发布工程；review 安排在下一轮）。

## 5. 提交

见 `git log`。

## 6. 下一轮建议

1. 派出独立子代理做一次代码 review（方案阶段 6 明确要求）。
2. 编写 `docs/autonomy/FINAL_REPORT.md`，区分「自动验证通过」与「尚未真实验证」。
3. 亮度不可用原因入口（可选）。
