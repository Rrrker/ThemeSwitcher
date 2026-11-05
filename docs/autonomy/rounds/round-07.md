# 第 7 轮：阶段 1 — 主题双值不一致时调度器永不纠正

- **日期**：2026-11-06 03:32（北京时间）
- **阶段**：1（调度可靠性）
- **主题**：写两个注册表值，却只按一个判断「到位了吗」

> 对应 `AUTONOMOUS_GOAL.md` 首轮审计线索 #2：
> 「`ThemeService` 读取状态时只看 AppsUseLightTheme，而写入时修改两个值；
> 验证不一致状态、失败重试和广播处理。」

---

## 1. 本轮要解决的问题

`ThemeService.ApplyTheme` 写入时同时设置两个值：

```csharp
registryKey.SetValue("AppsUseLightTheme", num, ...);
registryKey.SetValue("SystemUsesLightTheme", num, ...);
```

但调度器的判断只用 `GetCurrentTheme()`，而它**只读 AppsUseLightTheme**：

```csharp
if (target != ThemeService.GetCurrentTheme())   // 只比 App 主题
    ThemeService.ApplyTheme(target, _config);
```

一旦两个值不一致（外部工具改过、组策略、某次写入半途失败、用户手动改注册表），
`GetCurrentTheme()` 会返回「已经是目标主题」，于是调度器**永远不再纠正**：

- 桌面 / 应用是深色，开始菜单与任务栏却是浅色；
- 周期校正每 30 秒跑一次，每次都认为无需处理；
- 睡眠唤醒同样不会修复 —— 因为它走的是同一个判断。

这条线的危害是「不自愈」：错误状态会一直存在，直到用户手动改回去。

## 2. 证据

读代码即可确认读写不对称：

| 动作 | 涉及的值 |
| --- | --- |
| `ApplyTheme` 写入 | `AppsUseLightTheme` + `SystemUsesLightTheme` |
| `GetCurrentTheme` 读取 | **仅** `AppsUseLightTheme` |
| 调度器判断 | `GetCurrentTheme()` |

## 3. 修改

### 3.1 `ThemeService` 新增 `IsThemeApplied(theme)`

```csharp
public static bool IsThemeApplied(AppTheme theme)
{
    int want = theme == AppTheme.Light ? 1 : 0;
    (int? apps, int? system) = ReadValues();
    return apps == want && system == want;
}
```

语义明确：**只有两个值都等于目标，才算到位**。
任一值缺失（`null`）也算没到位 —— 缺失说明写入失败或被外部清掉，应当重写。

同时把读取收进 `ReadValues()`，附带 try/catch：注册表读失败时返回 `(null, null)`
并记日志，而不是抛异常让托盘程序退出。

### 3.2 `SchedulerService` 改用新判断

```csharp
if (!ThemeService.IsThemeApplied(target))
```

这是本轮的核心一行。调度器的语义从「当前主题 ≠ 目标主题」变成
「目标主题尚未完全生效」，与写入行为对齐。

## 4. 验证结果

### 4.1 新增断言（79 → 87）

用 `ReadValuesOverrideForTesting` 注入值，**完全不碰真实注册表**：

```
== 主题双值一致性 ==
  [OK]   双值都是浅色 -> 已应用
  [OK]   双值都是浅色 -> 不算深色已应用
  [OK]   双值都是深色 -> 已应用
  [OK]   不一致时不算已应用（深色）
  [OK]   不一致时也不算已应用（浅色）
  [OK]   反向不一致也不算已应用
  [OK]   System 值缺失不算已应用
  [OK]   两值都缺失不算已应用
```

其中「不一致时不算已应用」两条正是旧实现的盲区。

### 4.2 反向验证

把判断改回 `return apps == want;`（只看 App 主题）：

```
  [FAIL] 不一致时不算已应用（深色）
  [FAIL] 反向不一致也不算已应用
通过 85，失败 2     EXIT=1
```

两条不一致用例同时报错，确认断言锚住了这个缺陷，随后恢复。

### 4.3 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（基线不变）
  自检：通过 87，失败 0
  渲染：light 21.9 KB / dark 21.8 KB 均 OK
  退出码：0
```

## 5. 未验证边界

- 真实注册表不一致场景（真的把两个值改成不同）**未在真机执行** ——
  按安全边界不得修改真实系统主题，因此只用注入替身验证逻辑。
- 广播 `WM_SETTINGCHANGE` 失败后的重试策略本轮未动，仍是一次性广播 + 周期校正兜底。
- 未验证「组策略强制」场景下写入被拒绝的表现。

## 6. 提交

见 `git log`。

## 7. 下一轮建议

1. 阶段 2：单实例 Mutex 语义与 Run 启动项不重复（用注册表替身测试）。
2. 回到 UI：英文标题占行、开关副标题、亮度不可用原因。
3. 半写配置（截断 JSON）与编码损坏的测试补齐。
