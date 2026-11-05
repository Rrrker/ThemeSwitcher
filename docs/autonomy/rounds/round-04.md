# 第 4 轮：阶段 1 — 弧线的键盘焦点不可见

- **日期**：2026-11-06 03:18（北京时间）
- **阶段**：1（UI/UX 核心体验）
- **主题**：弧线能 Tab 到、能用方向键调，但看不出焦点在哪

---

## 1. 本轮要解决的问题

`ArcControl` 是 `TabStop = true` 且实现了方向键微调（±15 分钟，Shift ±60 分钟），
属于核心可交互控件。但它的 `OnGotFocus` / `OnLostFocus` **只调用了 `Invalidate()`**，
`OnPaint` 里没有任何绘制焦点状态的分支。

对比同项目其它控件：

| 控件 | 焦点反馈 |
| --- | --- |
| `SegmentedControl` | 选中项画 1.5px 强调色描边 |
| `ToggleSwitch` | 轨道外画强调色外环 |
| `SliderControl` | 滑块外画强调色外环 |
| **`ArcControl`** | **无** |

结果：用 Tab 键走查界面时，焦点落到弧线上完全看不出来。
用户会以为自己把焦点丢了，键盘路径实际不可用。这违反方案第 4 阶段
「焦点可见性」与「键盘路径」的验收要求。

## 2. 证据

- 代码：`ArcControl.cs` 的 `OnGotFocus`/`OnLostFocus` 只 `Invalidate()`，
  `OnPaint` 中无 `Focused` 判断（其余三个控件都有）。
- 渲染验证：新增一次性测试工具 `.tmp2/focusshot`（不入仓），
  创建真实 `QuickPanelForm`、`Show()`、找到 `ArcControl` 并 `Focus()`，
  确认 `arc focused: True` 后 `DrawToBitmap` 出图。

## 3. 修改

### `ArcControl.cs`

在 `OnPaint` 末尾、拖动气泡之后追加焦点环：两个手柄各套一圈 1.5px
强调色（alpha 150）圆环，半径比手柄大 3px。

选择「两个手柄都套环」而不是只圈整个控件，理由：
- 弧线控件占 344×96，整块圈起来框太大、离散且不好看；
- 用户真正要操作的对象是**两个端点**，环画在端点上，直接指出「这里可以按方向键调」。

用半透明强调色（alpha 150）而不是实色：与已有三个控件的焦点样式保持同一套语言
（它们也都是强调色、1.5px、带透明度），且不喧宾夺主。

### 一处实现细节

焦点环绘制复用了 `OnPaint` 里已经算好的 `ps` / `pe`（两个手柄的客户端坐标），
没有重复调用 `ArcGeometry`，避免几何计算在两处漂移。

## 4. 验证结果

### 4.1 焦点状态出图

```
arc found: {X=14,Y=151,Width=344,Height=96}  TabStop=True
arc focused: True
saved .tmp2/focus-arc.png
```

放大核对：两个手柄外各有一圈浅蓝色焦点环，清楚可辨，且不遮挡琥珀色时段与刻度。

### 4.2 完整门禁

```
pwsh -NoProfile -File .\build.ps1 -Verify
  编译：0 error，9 warning（基线不变）
  自检：通过 67，失败 0
  渲染：light / dark 均通过
  退出码：0
```

## 5. 未验证边界

- 焦点环仅在离屏渲染 + 程序化 `Focus()` 下验证；真实 Tab 键顺序走查未做。
- 深浅两套主题下的焦点环对比度只做了浅色核对，深色留人工。

## 6. 提交

见 `git log`。

## 7. 下一轮建议

1. 标题「Theme Switcher」为英文、独占一行，可回收垂直空间并与全中文界面统一。
2. 两个开关副标题信息密度偏低，评估收进 info tooltip。
3. 亮度不可用缺少可发现的原因入口。
