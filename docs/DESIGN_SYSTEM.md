# DeskManager v1 设计系统

## 1. 设计方向

DeskManager 借鉴 Apple Live Activities / Dynamic Island 的信息层级与连续动效，而不是复制 iPhone 外形。设计遵循：

1. **一眼可读**：Collapsed 只表达入口，Expanded 只展示活跃任务状态，复杂编辑交给主窗口。
2. **连续变化**：同一内容在收起、展开、速览之间保持空间关系，避免突然换页。
3. **材质克制**：只在外层使用系统 Acrylic；内层卡片用半透明色块建立层级。
4. **不打断工作**：悬停不抢焦点，自动收起可预测，全屏场景主动退让。
5. **信息不依赖颜色**：图标、文字、形状和颜色共同表达状态。

参考：[Apple Live Activities](https://developer.apple.com/design/human-interface-guidelines/live-activities?changes=l_8)、[Apple Materials](https://developer.apple.com/design/human-interface-guidelines/materials)、[Windows System Backdrops](https://learn.microsoft.com/en-us/windows/apps/develop/ui/system-backdrops) 和 [WinUI Composition](https://learn.microsoft.com/en-us/windows/apps/develop/composition/xaml-comp-interop)。

## 2. 设计 Token

### 2.1 颜色

以下为暗色默认值；高对比度模式改用系统颜色，不强制这些色值。

| Token | 值 | 用途 |
| --- | --- | --- |
| `Color.Surface.IslandTint` | `#08090B`，76% tint | Desktop Acrylic 外岛偏色 |
| `Color.Surface.Fallback` | `#111216` | 透明关闭、节能或不支持 Acrylic 时 |
| `Color.Surface.Card` | `#FFFFFF` 8% | 普通卡片 |
| `Color.Surface.CardHover` | `#FFFFFF` 12% | hover/键盘焦点卡片 |
| `Color.Surface.CardPressed` | `#FFFFFF` 16% | pressed/dragging |
| `Color.Border.Subtle` | `#FFFFFF` 12% | 卡片与分隔线 |
| `Color.Text.Primary` | `#F5F7FA` | 主标题、关键数值 |
| `Color.Text.Secondary` | `#B8BDC7` | 描述、时间、辅助信息 |
| `Color.Text.Tertiary` | `#858B96` | 弱提示；不得用于关键状态 |
| `Color.Focus` | `#64D2FF` | 2px 键盘焦点环 |
| `Color.Node.Completed` | `#32D74B` | 已完成，配对 Check 图标与文字 |
| `Color.Node.InProgress` | `#0A84FF` | 进行中，配对 Play/Progress 图标与文字 |
| `Color.Node.Pending` | `#FFD60A` | 待完成，配对 Clock 图标与文字 |
| `Color.Urgency.Critical` | `#FF453A` | 紧急，配对双感叹号和“紧急” |
| `Color.Urgency.High` | `#FF9F0A` | 高，配对向上箭头和“高” |
| `Color.Urgency.Normal` | `#BF5AF2` | 普通，配对圆点和“普通” |
| `Color.Urgency.Low` | `#8E8E93` | 低，配对向下箭头和“低” |

状态色只用于 2–4px 色条、小图标、文字或描边，不用作整张卡片的高饱和背景。逾期使用 Critical 色并明确显示“已逾期”，不能只把 deadline 变红。

### 2.2 圆角与边框

| Token | 值 | 用途 |
| --- | --- | --- |
| `Radius.Island` | 28px | Expanded / Quick Detail 外轮廓 |
| `Radius.Collapsed` | 999px | 顶部提示条胶囊 |
| `Radius.Card` | 18px | 任务卡片、详情分区 |
| `Radius.Control` | 12px | 输入框、按钮、菜单 |
| `Radius.Chip` | 999px | 状态、紧急度、筛选标签 |
| `Border.Subtle` | 1px | 低对比分隔 |
| `Border.Focus` | 2px | 高对比键盘焦点环，外偏移 2px |

所有可见矩形面必须使用以上圆角层级之一。嵌套圆角遵循外大内小，避免内层切到外轮廓。

### 2.3 间距

基础间距单位为 4px：`4 / 8 / 12 / 16 / 20 / 24 / 32`。任务卡片内边距 16px，主窗口内容分区 24px，灵动岛外边缘安全内距 12px。

### 2.4 字体

- 字体：`Segoe UI Variable`，回退 `Segoe UI`。
- Display：28/34，Semibold；主窗口任务标题或空状态。
- Title：20/26，Semibold；Quick Detail 标题。
- Card Title：16/22，Semibold；最多两行，超出省略。
- Body：14/20，Regular；说明与备注。
- Caption：12/16，Regular；deadline、紧急度和元数据。
- 重要倒计时使用 tabular numerals，避免数字变化造成宽度跳动。

Windows 文本缩放开启后允许内容增高和滚动，禁止缩小字体来维持固定高度。

## 3. 灵动岛布局

### 3.1 Collapsed

- 设计尺寸：96×6 逻辑像素；窗口向屏幕上方偏移约 2px，只露出约 4px。
- 居中于主显示器 bounds，而不是当前工作区内应用窗口。
- 纯黑 Acrylic/回退色胶囊；默认不显示文字或计数，避免制造视觉噪声。
- 鼠标触发热区建议为顶部中央约 120×10 的坐标范围，但不得通过拦截式透明窗口实现。
- 触摸从屏幕边缘下滑可使用边缘命中优势；点击命中区只能覆盖提示条必要范围。

### 3.2 Expanded

- 默认 760×280；宽度最小 560，最大为主屏工作区宽度的 80%；高度最大为工作区的 45%。
- 外边距 12，顶部工具行 44，卡片区占剩余空间。
- 卡片默认宽 224、高 164，卡片间距 12；窗口宽度足够时露出下一卡片一部分，提示可横向滑动。
- 顶部工具行包含当前排序模式、新建、打开主窗口和设置/更多；每个命中目标至少 44×44。
- 没有活跃任务时显示简短空状态和“新建任务”，仍维持紧凑高度，不展开成主窗口尺寸。

### 3.3 任务卡片

从上到下：

1. 紧急度 chip 与 deadline/逾期信息；
2. 两行以内任务标题；
3. 下一个未完成节点，一行省略；
4. 已完成节点数/总数与细进度条；
5. 可访问名称汇总上述信息。

卡片整体点击进入 Quick Detail。拖动手柄只在 Custom 模式或排序编辑态出现，不能与卡片打开动作共享同一命中区。

### 3.4 Quick Detail

- 默认 760×520；最大高度为工作区 70%，超出内容在内部滚动。
- 顶部包含返回、标题、紧急度、deadline、打开完整详情。
- 中部为线性时间轴，显示节点状态、起止时间和快速状态切换。
- 底部显示进度、最近备注摘要和最多三个资源快捷入口；其余资源进入主窗口。
- Quick Detail 只提供快速、可逆的操作。重写备注、AI 重拆、附件管理和归档恢复必须转主窗口。

## 4. 主窗口

- 默认 1180×760，最小 960×640；使用系统标准缩放和可调整大小窗口。
- 左侧导航宽 220，包含活跃任务、归档、设置；窄窗口切为 compact navigation。
- 主内容使用 Desktop Acrylic 或 Mica 作为单层背景，内容面板使用 Card token，不堆叠背景 Acrylic。
- 创建/编辑页采用从上到下的结构：任务基础字段、时间轴、资源、提醒、备注、AI 草案历史。
- Draft Review 使用双列结构：宽屏左侧原始建议、右侧可编辑结果；窄屏改为上下排列。删除节点保留可撤销占位，最终确认前可恢复。

## 5. 动效

### 5.1 时间与曲线

| 动作 | 时间 | 行为 |
| --- | --- | --- |
| Collapsed → Expanded | 240ms | 低回弹 spring，尺寸与内容交叉淡入 |
| Expanded → Collapsed | 200ms | 快速收敛，不回弹 |
| Expanded ↔ Quick Detail | 240ms | 共享标题/卡片位置连续过渡 |
| 卡片 hover/press | 160ms | opacity + scale 0.98–1.00 |
| 列表吸附/重排 | 180ms | translation，其他卡片让位 |
| 状态切换 | 180ms | 图标形态、颜色和进度同步过渡 |

动画使用 Composition 的 opacity、translation、scale 和 clip。避免逐帧修改 Width/Height 触发布局；窗口外框尺寸变化与内部 compositor 动画协调执行。

### 5.2 减少动画

系统启用减少动画时：

- 禁用 spring、overshoot、视差和大范围位移；
- 状态切换使用不超过 120ms 的淡入淡出；
- 重排直接移动焦点与位置，并用短暂描边确认结果。

### 5.3 性能约束

- 动画目标 60 FPS，不在动画期间执行数据库查询、网页解析或 Markdown 全量重排。
- Expanded 前预取首屏任务 ViewModel；后续卡片虚拟化加载。
- 阴影只用于外岛单层轻阴影，禁止每个卡片使用大模糊实时阴影。

## 6. 输入规范

### 6.1 鼠标

- 顶部停留 250ms 展开；离开安全边界 400ms 收起。
- Shift+滚轮或触控板横向滚动浏览卡片；普通竖向滚轮也可映射到卡片横向浏览，但内部可滚动详情优先。
- Custom 模式通过显式拖动手柄重排，光标使用抓取/抓紧形态。

### 6.2 触摸

- 点击提示条或顶部中央向下短滑展开。
- 普通横滑浏览；达到速度阈值后按最近卡片吸附。
- Custom 模式长按 450ms，触觉能力可用时给出轻反馈，然后拖动重排。
- 长按未达到阈值前仍可转为横向浏览；一旦进入重排，锁定滚动直到放置或取消。

### 6.3 键盘

- `Tab`/`Shift+Tab`：按视觉顺序移动；
- 方向键：在卡片或节点间移动；
- `Enter`/`Space`：打开或执行当前操作；
- `Escape`：Quick Detail → Expanded → Collapsed；
- Custom 排序态使用 `Ctrl+Left` / `Ctrl+Right` 移动卡片，并由屏幕阅读器播报新位置；
- 所有快捷键必须有菜单或 tooltip 可发现入口，不设置无法修改的全局系统快捷键。

## 7. 状态与反馈

- Loading：使用低对比 shimmer 或小型进度环，超过 300ms 才显示，避免闪烁。
- Empty：说明当前没有内容并给出一个主要动作。
- Error：描述发生什么、数据是否保存、用户下一步；不展示异常栈或 provider 原文。
- Offline/No Key：AI 区域显示原因与“改用手动创建”，不禁用整个新建页。
- Save：短操作使用按钮内进度；成功后就地更新，不用每次弹出通知。
- Destructive：取消任务、放弃未保存草案等需要确认；v1 不提供永久删除。

## 8. 材质与系统回退

- 正常：外岛 `DesktopAcrylicBackdrop`，深色偏色 72–80%；内部 Card 为半透明纯色。
- Windows 关闭透明：使用 `Color.Surface.Fallback`，增加 Border.Subtle 以维持层级。
- Battery Saver 或不支持 Acrylic：接受系统回退，不自行截图/模糊桌面。
- High Contrast：完全使用系统 Window/Text/Highlight 颜色，关闭自定义状态底色；状态仍保留文字和图标。
- 不读取或缓存桌面壁纸来伪造透色效果。

## 9. 无障碍验收

- 交互控件目标至少 44×44；边缘入口另按边缘命中场景验证。
- 文本与背景满足 WCAG AA；关键正文至少 4.5:1，大字至少 3:1。
- 屏幕阅读器能按“任务名，紧急度，deadline，进度，下一个节点”的顺序朗读卡片。
- 拖动必须有键盘等价操作，颜色必须有文字/图标等价信息。
- 200% 文本缩放下不裁剪主要操作；允许纵向滚动。
- 焦点不得因列表刷新、自动排序或通知到达而无故跳走。
