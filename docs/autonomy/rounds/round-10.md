# 第 10 轮：阶段 1 — 禁用的控件照样响应点击

- **日期**：2026-11-06 03:36（北京时间）
- **阶段**：1（UI/UX 核心体验 + 交互一致性）
- **主题**：亮度不可用时，滑条和开关看着是灰的，点上去却真的生效

---

## 1. 本轮要解决的问题

本轮原本只想清理两个开关的副标题（方案要求避免解释性文案）。
清理过程中重新渲染面板，发现一个更严重的问题：

显示器不支持 DDC/CI 时，面板会：

1. `_brightness.Enabled = false`、`_linkSwitch.Enabled = false`；
2. 但**视觉上几乎没有区别** —— 滑条仍是蓝色高亮、圆点仍是实心；
3. 用户点一下滑条，**值真的会变**，还会写进配置。

也就是「界面说的」和「实际行为」相反。

## 2. 证据

### 2.1 代码

`SliderControl` 与 `ToggleSwitch` 都是 `Control` 子类、全自绘，
但它们的 `OnMouseDown` / `OnKeyDown` **完全没有检查 `Enabled`**，
`OnPaint` 里也没有任何禁用态分支。

WinForms 的一般控件由 Windows 在消息层丢弃禁用控件的鼠标输入；
自绘控件如果自己接管 `OnMouseDown`，这条保护就不存在。

### 2.2 实测

用一次性探针直接调用两个控件的 `OnMouseDown`：

```
slider.Enabled = False
value before = 60
value after disabled click = 50
!! DISABLED SLIDER STILL CHANGES VALUE

toggle.Enabled=False  before=False  after=True
!! DISABLED TOGGLE STILL CHANGES
```

修复后同一探针：

```
value after disabled click = 60
disabled slider ignored the click

disabled toggle ignored the click
```

## 3. 修改

### 3.1 `SliderControl`

- `OnMouseDown` / `OnMouseMove`：`Enabled == false` 时直接返回。
- `OnPaint`：禁用时整条轨道与已填充部分按 0.4 透明度绘制，新增 `Fade()`
  辅助函数（保留原 alpha 并按比例缩放）。

### 3.2 `ToggleSwitch`

- `OnMouseDown`：禁用时直接返回。
- `OnKeyDown`：禁用时不响应空格 / 回车。

> 为什么视觉和输入都要改：只挡输入会让用户点了没反应，以为程序卡了；
> 只改视觉则会留下「看着不能点、其实能点」的陷阱。两者必须一起。

### 3.3 开关副标题清理（本轮的原始目标）

| 位置 | 原来 | 现在 | 理由 |
| --- | --- | --- | --- |
| 开机自启动 | 「登录后自动进入托盘，不弹窗」 | **无副标题** | 纯操作说明，开关本身已自解释 |
| 联动亮度（支持） | 「深色 60% · 浅色 100%，自动记住你调过的值」 | 「深色 60% · 浅色 100%」 | 后半句是教学文案，删掉后保留的是用户真正要看的状态 |
| 联动亮度（不支持） | 「当前显示器不支持调节亮度」 | **保留** | 这是**状态**，且解释了开关为何灰掉 |

`LayoutSwitchRow` 改为接受 `string? subtitle`：为 null 时不占副标题高度，
并把副标题控件隐藏（而不是留空），避免撑出看不见的空白。

净效果：面板高度 **549 → 527**，共省 22px。

## 4. 验证结果

### 4.1 新增断言（104 → 108）

```
== 禁用控件不响应输入 ==
  [OK]   禁用滑条不响应点击
  [OK]   禁用开关不响应点击
  [OK]   重新启用后滑条可操作
  [OK]   重新启用后开关可操作
```

后两条是防「改过头」的：确认修复没有把控件永久锁死。

### 4.2 视觉

重新渲染（372×527）核对：
- 滑条在禁用时明显变淡，能一眼看出不可调；
- 「开机自启动」变成单行，与开关垂直居中对齐，没有留下空隙；
- 面板整体更紧凑，555→527 之后各区块间距仍然均匀。

### 4.3 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（基线不变）
  自检：通过 108，失败 0
  渲染：light 19.7 KB / dark 19.5 KB（372x527）均 OK
  退出码：0
```

## 5. 未验证边界

- 真实鼠标事件（需要窗口消息循环 + 真实光标位置）未做端到端点击；
  断言是通过直接调用 `OnMouseDown` 覆盖的，能证明逻辑但不覆盖消息路由。
- 禁用态 0.4 透明度在深色主题下的观感只做了肉眼核对，未量化对比度。
- 真实「显示器不支持 DDC/CI」的环境无法在此机器复现，禁用分支是靠
  `BrightnessService.Detect()` 的返回值进入的。

## 6. 提交

见 `git log`。

## 7. 下一轮建议

1. 阶段 2：单实例 Mutex 语义与重复启动行为。
2. 亮度不可用时的原因入口（info 图标 / tooltip），把「为什么」做成可发现而非常驻文字。
3. 半写配置（截断 JSON）与编码损坏测试。
