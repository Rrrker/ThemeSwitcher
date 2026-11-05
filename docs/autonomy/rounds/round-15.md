# 第 15 轮：阶段 6 — 托盘图标的 GDI 句柄泄漏

- **日期**：2026-11-06 04:26（北京时间）
- **阶段**：6（独立审查期间自行发现的问题）
- **主题**：`Icon.FromHandle` 不接管句柄所有权，每建一个图标漏 3 个 GDI 对象

---

## 1. 本轮要解决的问题

`TrayApp.CreateDefaultIcon()` 原来是：

```csharp
return Icon.FromHandle(bmp.GetHicon());
```

两个问题叠在一起：

1. **`Bitmap` 被 `using` 释放**，但它创建出的 HICON 仍然存活；
2. **`Icon.FromHandle` 不接管 HICON 所有权**——文档明确要求调用方自行
   `DestroyIcon`，而这里从未调用。

结果是每次走到这个兜底路径（内置图标资源加载失败时）都泄漏 GDI 对象。
托盘工具是常驻进程，虽然默认图标通常只建一次，但这条路径如果被反复触发
（例如 Explorer 重启后重建托盘），泄漏会累积，最终表现为
「GDI 对象达到每进程上限后，界面开始画不出来」。

## 2. 修改

### `Win32.cs`

新增 `DestroyIcon` 声明。

### `TrayApp.CreateDefaultIcon()`

```csharp
IntPtr hIcon = bmp.GetHicon();
try
{
    using var temp = Icon.FromHandle(hIcon);
    return (Icon)temp.Clone();   // 克隆出自持数据的副本
}
finally
{
    Native.Win32.DestroyIcon(hIcon);   // 原始句柄必须销毁
}
```

**为什么用 `Clone` 而不是直接 `return Icon.FromHandle(...)` 再在外层销毁**：
`Icon.FromHandle` 得到的对象在句柄被销毁后不可再用。`Clone()` 会让
`Icon` 自己持有一份数据，之后销毁原句柄不影响返回的对象。

`finally` 保证即便 `Clone` 抛异常也会销毁句柄。

## 3. 验证结果（量化）

写了一个对照探针，同样创建 300 个图标，统计进程 GUI 资源数变化：

```
创建 300 个图标：
  旧写法（不 DestroyIcon）  泄漏 GDI = 900
  新写法（Clone + Destroy） 泄漏 GDI = 0
```

旧写法**每个图标泄漏 3 个** GDI 对象（一个图标句柄通常对应多个 GDI 资源）；
新写法零泄漏。这是实测数字，不是推断。

### 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（基线不变）
  自检：通过 138，失败 0
  渲染：light 19.9 KB / dark 19.7 KB（372x527）均 OK
  退出码：0
```

## 4. 未验证边界

- 这个泄漏只在「内置图标资源加载失败」的兜底路径上发生。
  正常路径（`Assembly.GetManifestResourceStream` 成功）不经过它，
  所以用户日常很难观察到——本轮的价值是消除一条长期存在的
  慢性资源泄漏，而不是修复一个用户报障。
- 未做长时间运行的 GDI 计数回归测试（需要真实托盘循环，属人工验收）。

## 5. 提交

见 `git log`。

## 6. 下一轮建议

独立 review 结果到达后，按「只接受可复现或有代码证据」的原则逐条处理。
