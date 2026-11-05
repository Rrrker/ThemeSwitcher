# 第 16 轮：阶段 6 — 独立 review 结果处理

- **日期**：2026-11-06 05:05（北京时间）
- **阶段**：6（独立审查与返修）
- **主题**：用当前可用的最强模型（deepseek-v4-pro）做一次独立 review，逐条处理有效问题

---

## 1. 审查方式

派出独立子代理（`axon/deepseek-v4-pro`，本会话可用的最强模型），
与开发过程无关联，只读代码、不看开发叙述。要求：

- 只报有明确代码证据的问题（file:line）；
- 按 P0–P3 分级；
- 检查后无问题的点也要明确说「已检查，未发现问题」。

**结果**：无 P0，6 个 P2，4 个 P3，共 10 条。

## 2. 逐条处置

| # | 级别 | 问题 | 处置 |
| --- | --- | --- | --- |
| 1 | P2 | `_stateBadge.Paint += PaintBadge` 裸 `+=`，LayoutChildren 被反复调用导致订阅叠加 | **已修** |
| 2 | P2 | 调度器线程池读 Config、UI 线程写同一实例，竞态 | **已修** |
| 3 | P2 | `AutoSwitchEnabled` 无 `[JsonIgnore]`，会被写盘且反序列化时反改 Mode | **已修** |
| 4 | P2 | SelfTest 的保存测试直接操作用户真实 config.json | **已修** |
| 5 | P2 | `SliderControl.OnKeyDown` 缺 `Enabled` 判断 | **已修** |
| 6 | P2 | 原子保存只做 rename，缺 `Flush(true)` | **已修** |
| 7 | P3 | `CreateDefaultIcon` 的 HICON 未 DestroyIcon | **已在第 15 轮修** |
| 8 | P3 | `ToggleSwitch` 注释称 44px 命中区，实际 40×20 | **已修（改注释）** |
| 9 | P3 | `ApplyDarkTitleBar` 名不符实 | **已修（改名 + 说明）** |
| 10 | P3 | `ThreadException` 只记日志，UI 异常静默 | **已修** |

审查同时确认**无问题**的点（这一部分同样重要，说明覆盖面）：
自绘控件 GDI 均正确 `using`；Scheduler / QuickPanelForm 的 Timer Dispose 正确；
`SingleInstanceGuard` 的 `initiallyOwned:false` + `createdNew` 与 `Global\` 语义正确；
`StartupService.RemoveStaleEntries` 双条件正确；各 SelfTest 无恒真断言；
`PreserveBrokenConfig` 备份与 5 份上限正确。

## 3. 关键修复说明

### 3.1 事件订阅叠加（#1）—— 并顺带修掉一条**假断言**

`LayoutChildren` 会被构造、`RefreshFromConfig()`、`ShowNearAnchor()` 反复调用，
裸 `+=` 每调一次就多挂一份：

```
（徽章 Paint 处理器数: 3）   ← 构造 + 2 次刷新
```

改成先 `-=` 再 `+=` 后为 1。

**更有价值的副产物**：我第一版断言写成 `handlers <= 1`，
而反射失败时返回 `-1` —— `-1 <= 1` 恒为真，于是「测不了」被当成「没问题」。
这正是方案禁止的假断言。改成 `handlers >= 0` 单独断言 + `handlers == 1` 后
才真正有效，并实测注入回归时报 3 个、断言失败。

> 顺带踩到第二个坑：`FindControlByName` 按「浅色」找徽章时，
> 会命中时段摘要「浅色 08:00 – 18:00」或副标题，拿错控件。
> 改为暴露 `StateBadgeForTesting` 明确取词。

### 3.2 配置竞态（#2）

单字段读写原子，但 `LightStartMinutes` 与 `LightEndMinutes` 是**一对**。
UI 线程拖弧线时依次改写两个字段，调度器若在中间读，会看到
「新起点 + 旧终点」这种从未真实存在过的组合，进而算出错误主题。

新增 `ConfigStore.Gate`，约定：任何「改一个以上字段」或「一次读一个以上字段」
的代码都必须持锁。调度器读配置、面板写时段都已接入。

### 3.3 旧字段双向污染（#3）

`AutoSwitchEnabled` 是**派生值**（`Mode == Auto`），但：
- 没有 `[JsonIgnore]` → 被序列化写盘，磁盘上出现两个事实来源；
- 有 public setter → 反序列化时它又会去改 `Mode`。

改为：`AutoSwitchEnabled` 标 `[JsonIgnore]`；新增只读不写的
`LegacyAutoSwitchEnabled` 承接 v1.1 的旧字段。

**额外发现**：两个字段同时存在时，结果取决于 JSON 里的字段顺序
（System.Text.Json 按出现顺序赋值）。同一个配置文件改个字段顺序就换了主题模式，
这是不可接受的歧义。增加 `ModeWasExplicit` 标记实现「新字段优先」，
并断言两种顺序结论一致。

### 3.4 自检污染真实配置（#4）

`TestConfigSaveReportsFailure` 原先直接删/建用户真实 `config.json`，
只靠备份 + `finally` 恢复。若 `--self-test` 中途崩溃，用户配置仍可能丢。
改为与其它测试一致的沙箱目录 + `OverrideRootForTesting`。

## 4. 验证结果

### 4.1 断言数 138 → 149

新增 11 项：

```
== 禁用控件不响应输入 ==
  [OK]   禁用滑条不响应方向键          ← #5
  [OK]   禁用开关不响应空格键          ← #5

== 旧字段迁移 ==                        ← #3
  [OK]   旧配置 autoSwitchEnabled=false -> 深色
  [OK]   旧配置 autoSwitchEnabled=true -> 自动
  [OK]   保存后不再写出 autoSwitchEnabled
  [OK]   保存后写出 mode 字段
  [OK]   往返后模式不变
  [OK]   两字段并存（mode 在前）以 mode 为准
  [OK]   两字段并存（旧字段在前）仍以 mode 为准

== 面板可发现性 ==
  [OK]   重复布局后徽章仍只有 1 个 Paint 处理器   ← #1
  [OK]   能读到徽章 Paint 的处理器数量            ← 防假断言
```

### 4.2 反向验证

- 订阅叠加：注入裸 `+=` 后实测 **3** 个处理器，断言失败、退出码 1；
- 旧字段：注入 `return true`（失败也报成功）后断言失败；
- 禁用键盘：修改前实测禁用滑条按方向键值会变。

### 4.3 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（基线不变）
  自检：通过 149，失败 0
  渲染：light 19.9 KB / dark 19.7 KB（372x527）均 OK
  退出码：0
```

## 5. 未验证边界

- 竞态修复只做了代码层面对齐（同一把锁），**没有压力测试**证明竞态真的消失。
  构造可复现的竞态需要精确的线程调度控制，本轮未做，属残余风险。
- `Flush(true)` 的断电语义无法在自动测试中验证，只能靠 API 契约保证。
- #8（ToggleSwitch 命中区注释）只改了注释使其与实现一致，
  **没有把命中区真的扩大到 44px** —— 扩大点击区会改变视觉与布局，
  属于独立的设计决策，不在「修注释」范围内。
- 真实 UI 异常弹窗（#10）未做端到端验证：需要真的触发一次 UI 线程异常。

## 6. 提交

见 `git log`。

## 7. 下一轮建议

按方案，完成最终报告与收尾。剩余候选工作：
1. 亮度不可用原因入口（UI 细节）。
2. 竞态压力测试（收益中等、成本较高）。
3. 编写 `FINAL_REPORT.md`。

---

## 8. 补记：施工中又发现两个「门禁会骗人」的问题

收尾核对时发现两处**测试/门禁本身不可信**，都在第 17 轮一并修掉，
记录在此以免遗漏。

### 8.1 门禁一直在往用户真实日志里写东西

`--verify-only` 虽然不建托盘、不写配置，但 `Program.Main` 在解析参数**之前**
就调用了 `Logger.WriteStartupBanner()`，因此每次跑 `-Verify` / `-Publish`
都会往用户真实的 `%APPDATA%\ThemeSwitcher\app.log` 追加一条启动记录
（实测本次会话写入了 21 条）。

危害：用户按验收清单去查 `app.log` 里的「睡眠唤醒」记录时，
会被大量测试启动日志淹没。

修复尝试与结论：
- 改 `APPDATA` 环境变量**无效**——`Environment.GetFolderPath` 走 Shell API，不读该变量；
- 正解是给程序自己的覆盖入口：`THEMESWITCHER_DATA_DIR`（绝对路径，最高优先级）。
  这个入口同时也能用于便携部署，不是为测试临时加的补丁。

验证：跑门禁前后比对用户真实 `app.log` 的大小与时间戳，均未变化。

### 8.2 警告数统计一直是「0 个警告」

`build.ps1` 之前只删 `bin` 里的 dll，而 MSBuild 判断是否重编看的是 **obj 中间产物**。
于是它把 obj 里的 dll 直接复制过去、**不重新编译**，编译器一条警告都不输出，
门禁显示「0 个警告」——比基线还干净，实际是根本没编译。

这属于「用错误的方式得到好结果」，比报错更危险。

修复：
- 改用 `-t:Rebuild` 强制全量编译；
- 统计警告数并与基线（9）比对，超出即失败；
- 计数时按「文件:行号:代码」去重——MSBuild 会把每条警告输出两次，
  直接计数会翻倍（实测 18 → 去重后 9）。

反向验证：在 `Logger.cs` 注入一个未使用变量，门禁输出
「警告数: 10（基线 9）／新增了 1 个警告」并失败。

