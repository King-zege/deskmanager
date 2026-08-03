# DeskManager v1 测试计划

## 1. 目标与完成定义

测试证明产品规格、架构边界和设计系统在真实 Windows 11 环境中成立。功能“完成”必须同时满足：

1. 相关自动化测试通过；
2. 对应手工平台矩阵通过；
3. 性能预算通过并保存测量结果；
4. 没有 High/Critical 安全问题、凭据泄漏或破坏性数据缺陷；
5. 行为、接口与测试文档一致。

## 2. 测试层级与工具

| 层级 | 目标 | 建议工具 |
| --- | --- | --- |
| Core unit | 领域规则、排序、验证、状态转换 | xUnit + .NET assertions |
| Infrastructure integration | SQLite、文件、HTTP、备份、通知适配器 | xUnit、临时目录、本地 mock HTTP server |
| App/ViewModel | 命令、状态、错误映射、导航 | xUnit + mocked Core interfaces |
| Windows UI | 窗口、焦点、输入、DPI、托盘 | Microsoft UI Automation/Windows UI test harness + 手工验收 |
| Visual | Acrylic 回退、缩放、对比度、动效 | 基准截图 + 人工评审；不对动态 Acrylic 做像素级全图比较 |
| Performance | 启动、首帧、FPS、CPU、查询 | ETW/Windows Performance Recorder、Visual Studio Profiler、内部计时点 |
| Security | 凭据、SSRF、ZIP、日志脱敏 | 合成恶意夹具、secret scanner、代码审查 |

自动化测试不得依赖公网、真实 LLM、真实 Credential Locker Key 或用户目录。Windows 特定适配器通过接口隔离；纯逻辑在 CI 中运行，平台验收在 Windows 11 runner/物理机运行。

## 3. 标准命令

解决方案建立后，仓库根目录的最低门禁：

```powershell
dotnet restore DeskManager.sln
dotnet format DeskManager.sln --verify-no-changes
dotnet build DeskManager.sln -warnaserror --no-restore
dotnet test DeskManager.sln --no-build --collect:"XPlat Code Coverage"
```

Core 的排序、验证、状态转换、LLM schema 和备份 manifest 必须有分支覆盖。覆盖率数字不是唯一目标，但这些关键模块行覆盖不得低于 90%，整体行覆盖目标不低于 80%。

## 4. 测试数据集

建立可重复生成的合成夹具：

- 空数据库；
- 1、3、100、10,000 个活跃任务；
- 四级紧急度、相同 deadline、无 deadline、逾期与跨 DST 时间；
- 0、1、50 个节点及三种节点状态组合；
- 中文、英文、emoji、组合字符、200 字符标题和超长 Markdown；
- 正常/失效链接文件、重复内容文件、托管文件；
- TXT、Markdown、PDF、DOCX、扫描 PDF、未知二进制；
- 正常、缺字段、未知枚举、重复 ID、非法日期、超长输出的 LLM 响应；
- 合法备份、未来版本、损坏哈希、Zip Slip、重复 ID 和压缩炸弹样本。

所有夹具使用仓库内无敏感合成内容，运行时复制到测试临时目录。

## 5. 单元测试矩阵

### 5.1 任务与时间轴

- 标题 trim 后为空、1 字符、200 字符、201 字符；
- deadline 为空或含不同时区 offset，UTC 转换和原时区保留；
- 节点开始/截止均空、只填一个、合法区间、截止早于开始；
- 节点超出任务 deadline 产生警告但可确认保存；
- 三种节点状态双向切换并生成正确事件；
- 进度：无节点显示未拆分，部分/全部完成计算正确；
- 乐观并发冲突不覆盖较新修改。

### 5.2 排序

- 四种紧急度顺序正确；
- 同紧急度有 deadline 优先，无 deadline 居后；
- 相同 deadline 使用创建时间和 ID 稳定排序；
- 切换 Custom 时保持当前可见顺序；
- 多次插入、拖动和 rank 归一化后顺序不漂移；
- 自动模式拒绝手动重排；重启后 Custom 顺序保持。

### 5.3 完成、取消与恢复

- 所有节点完成时直接完成；
- 有未完成节点且未确认时拒绝；确认后归档并保留节点状态；
- 取消保留全部节点与资料；
- 完成/取消都取消未来通知；
- 恢复清除当前 outcome、重新计算提醒、保留历史事件；
- 归档查询的文字、结果、紧急度和日期过滤正确。

### 5.4 LLM schema 与草案

- 合法 proposal 映射成功；
- 未知 urgency、缺 title、重复 tempId、非法 ISO 日期、due 早于 start 被拒绝；
- 首次失败只修复一次；第二次失败转手动且不写正式任务；
- Accepted/Modified/Removed 决策和顺序正确入审计；
- 最终确认失败时任务、节点、提醒和审计全部回滚。

### 5.5 提醒

- 多个 offset 正确计算且去重；无 deadline 拒绝提醒；
- deadline 或时区变化重算 schedule；
- 完成、取消、恢复对应取消/重建行为；
- 错过多个提醒时按任务合并，下一次协调不重复；
- 系统通知禁用时记录保留并显示状态。

## 6. 基础设施集成测试

### 6.1 SQLite

- 空库升级到最新 migration；每个受支持旧 schema 逐级升级；
- `foreign_keys=ON`，孤立节点/资源写入失败；
- WAL 开启，读写并发不导致 UI 查询长时间阻塞；
- 创建、AI 确认、归档和导入事务在注入故障后完整回滚；
- 10,000 任务查询使用预期索引且满足性能预算；
- migration 失败进入只读保护，仍可查询和导出。

### 6.2 Credential Locker 与配置

- Key 可保存、读取、替换和删除；SQLite/设置 JSON 不包含 Key；
- 模拟 Locker 不可用时只允许会话 Key，并明确标记非持久化；
- 日志、异常、诊断包、备份和测试快照扫描不到 Key 或 Authorization header。

### 6.3 资源读取

- 只有本次 session 授权的资源可读；上次 session 授权不继承；
- TXT/Markdown/PDF/DOCX 提取可见正文，扫描 PDF返回“无可提取文本”；
- 未支持格式只返回元数据；
- 路径失效能重新定位，托管复制保留 SHA-256；
- 拒绝目录递归、符号链接越界和已更换目标的竞态情况。

### 6.4 网页安全

- 允许公开 HTTPS，按规则处理公开 HTTP；
- 拒绝 `file:`、带用户名密码 URL、localhost、loopback、link-local 和私有 IP；
- DNS/redirect 每跳重新验证，公开 URL 重定向到私网时拒绝；
- 登录挑战、超时、超大页面和无正文页面不破坏资源记录；
- 发送给模型的正文有上限和用户可见截断警告。

### 6.5 备份与恢复

- 导出 ZIP manifest、JSON、附件哈希齐全，且不含凭据；
- 合法包 round-trip 后实体、关系、历史和附件语义等价；
- 相同内容跳过，相同 ID 不同内容生成“导入副本”并修复引用；
- 未来版本、缺文件、坏哈希、Zip Slip、绝对路径、过多条目、过大展开体积被拒绝；
- 预览不写持久层；提交中断后数据库与资料库回到原状态。

### 6.6 通知

- Tag/Group 稳定映射，更新时替换旧 schedule，归档时移除；
- 点击通知能单实例启动/唤醒应用并打开正确任务；
- 应用未运行时计划通知仍可由 Windows 触发；
- elevated 运行检测给出不支持提示，不声称通知已成功注册。

## 7. ViewModel 与 UI 自动化

### 7.1 ViewModel

- 手动创建在无 Key、断网和 LLM 错误时始终可用；
- AI 请求取消后保留用户输入和已有草案；
- Draft Review 的删除可撤销，最终确认正确禁用重复提交；
- 数据库只读保护时编辑操作禁用，查看/导出保留；
- 异步错误映射为可执行中文提示，不显示异常栈。

### 7.2 灵动岛窗口

- 主显示器 100% DPI：Collapsed 尺寸/位置和可见 4px 符合规格；
- 鼠标在热区不足 250ms 不展开，达到阈值展开；离开不足 400ms 不收起，达到阈值收起；
- 悬停展开前台焦点仍属于原应用；点击卡片后焦点进入 DeskManager；
- 在 Chrome/Edge 顶部中央点击标签或标题栏，Collapsed 检测不吞点击；
- 真正全屏视频/演示/游戏隐藏，普通最大化浏览器不隐藏；
- 显示器拓扑和 DPI 改变后回到主屏有效区域；
- 主窗口关闭后托盘和灵动岛继续，托盘退出后进程结束。

### 7.3 输入

- 鼠标横向浏览、滚轮映射和卡片点击无冲突；
- 触摸点击提示条、向下滑展开、横滑吸附正常；
- 触摸长按小于 450ms 仍可转浏览，达到阈值进入重排；
- 重排时滚动锁定，放置/取消恢复；
- 键盘可完成打开、浏览、状态切换、重排和关闭速览；
- 列表刷新与自动排序不丢失合理焦点。

## 8. 视觉与无障碍矩阵

每个发布候选至少覆盖：

| 维度 | 组合 |
| --- | --- |
| DPI | 100%、125%、150%、200% |
| 分辨率 | 1366×768、1920×1080、2560×1440、4K |
| 桌面 | 明亮、多色、深色、纯色 |
| 透明 | 开启、Windows 设置关闭、Battery Saver 回退 |
| 动画 | 正常、减少动画 |
| 对比度 | 普通、高对比度主题 |
| 输入 | 鼠标、精确式触控板、触摸、键盘 |
| 文本 | 默认、200% 文本缩放、中英混排、长标题 |

检查项：文字对比、圆角裁切、Acrylic 层级、焦点环、状态非颜色表达、屏幕阅读器朗读顺序、44×44 主控件命中区、内容不被裁剪、动画无闪白和布局跳变。

## 9. 性能验收

在固定 Windows 11 x64 参考机上记录 OS、CPU、GPU、内存、DPI、应用 build 和数据规模。发布门槛：

- 热启动到 Collapsed 可响应：≤ 2.0 秒；
- hover/touch 输入到展开动画首帧：p95 ≤ 50ms；
- Collapsed 空闲 5 分钟平均 CPU：< 1%；
- 10,000 活跃任务自动排序或索引搜索：p95 < 200ms；
- Expanded/Quick Detail 动画与横滑：目标 60 FPS，连续掉帧不得肉眼可见；
- AI、PDF/DOCX 解析、备份和 migration 不阻塞 UI 线程；
- 长列表使用虚拟化，100 与 10,000 任务的首屏渲染时间不应线性增长。

测量至少运行 5 次，报告中记录中位数与 p95。性能失败必须附 ETW/profiler 证据，不能只调整阈值。

## 10. 安全测试

- 运行 secret scanner 并人工检查数据库、日志、备份、异常和测试产物；
- 对 LLM mock 注入 prompt 中的新路径/URL，确认 agent 无法扩大授权集合；
- 对 Markdown 注入 raw HTML、script、javascript URL 和远程 iframe，确认不执行；
- 对公开网页抓取执行 SSRF、redirect、DNS rebinding 防护测试；
- 对 ZIP 执行路径穿越、重复项、大小欺骗、坏哈希和部分提交测试；
- 对文件打开执行已替换路径、目录、符号链接和权限变化测试。

## 11. MSIX 与生命周期验收

- x64 签名 MSIX 在干净 Windows 11 VM 安装、启动、升级和卸载；
- 首次启动开机启动询问只出现一次，拒绝后不自动启用；
- 开启 StartupTask 后重新登录可启动，关闭后不启动；
- 通知点击在进程存在/不存在时都打开正确任务且保持单实例；
- 用户数据升级后保留，备份可在新安装中恢复；
- Arm64 至少通过构建、安装、启动、SQLite、通知和基本窗口验收。

## 12. 需求追踪

测试名称使用 `FRxxx_Condition_ExpectedResult` 或在 trait 中填写 `Requirement=FR-xxx`。每个 `PRODUCT_SPEC.md` 功能需求至少映射到一个自动化或明确手工测试。发布候选报告需列出：

- 未通过或跳过的需求 ID；
- 跳过原因、风险和负责人；
- 性能与无障碍矩阵结果；
- 当前 migration 与 backup format version；
- 已知问题和数据恢复方式。

没有记录的“暂时跳过”视为失败，不能满足发布门禁。

### 12.1 已实现的自动化追踪

阶段 1 的 Core 测试位于 `tests/DeskManager.Core.Tests/Domain/`：

| 需求 | 具体测试文件 |
| --- | --- |
| FR-020–FR-025、FR-027 | `DeskTaskValidationTests.cs`、`DomainEdgeCaseTests.cs` |
| FR-026 | `TaskStateTests.cs`、`DomainEdgeCaseTests.cs` |
| FR-030–FR-033 | `TaskOrderingTests.cs`、`TaskOrderingEdgeCaseTests.cs` |
| FR-070–FR-072、FR-074 | `TaskStateTests.cs`、`DomainEdgeCaseTests.cs` |
| FR-023、FR-024、FR-030、FR-031 | `tests/DeskManager.Infrastructure.Tests/Persistence/RepositoryTests.cs` |
| SQLite migration、foreign keys、WAL、只读保护 | `tests/DeskManager.Infrastructure.Tests/Persistence/MigrationTests.cs`、`RepositoryTests.cs` |
| 事务原子性、乐观并发、10,000 条查询预算 | `tests/DeskManager.Infrastructure.Tests/Persistence/RepositoryTests.cs` |
| FR-003、FR-020、FR-024、FR-031、FR-070–FR-074 | `tests/DeskManager.Core.Tests/Application/TaskApplicationServiceTests.cs`、`tests/DeskManager.Infrastructure.Tests/Persistence/ArchiveAndWorkflowTests.cs` |
| 主窗口手动创建、只读保护、错误映射与 UI 架构边界 | `tests/DeskManager.App.Tests/ViewModels/MainWindowViewModelTests.cs` |
| FR-021：完整任务字段与线性时间轴编辑经应用服务提交 | `tests/DeskManager.App.Tests/ViewModels/MainWindowViewModelTests.cs` |
| FR-028：Markdown 链接仅允许绝对 HTTP/HTTPS，原始 HTML 由禁用 HTML 的 Markdig pipeline 解析为原生控件 | `tests/DeskManager.App.Tests/Controls/SafeMarkdownPolicyTests.cs`、`src/DeskManager.App/Controls/SafeMarkdownView.cs` |
| FR-050–FR-056：会话授权、TXT/DOCX 提取、截断、托管文件哈希、SSRF 地址范围 | `tests/DeskManager.Infrastructure.Tests/Resources/ResourceSecurityTests.cs` |
| FR-060–FR-065：提前量规则、调度失败重试、错过提醒合并与去重 | `tests/DeskManager.Infrastructure.Tests/Reminders/ReminderTests.cs` |
| FR-080–FR-084：导出/恢复、关系与附件、冲突副本、预览令牌、Zip Slip、未来版本、损坏哈希、凭据排除 | `tests/DeskManager.Infrastructure.Tests/Backup/BackupTests.cs` |
| 第二版 schema 升级与数据保留 | `tests/DeskManager.Infrastructure.Tests/Persistence/MigrationTests.cs` |
| 资源/提醒只经 Core 服务、导入预览后显式确认 | `tests/DeskManager.App.Tests/ViewModels/Phase4ViewModelTests.cs` |
| FR-050：资源展示名重命名保持目标不变 | `tests/DeskManager.Infrastructure.Tests/Resources/ResourceServiceTests.cs` |
| FR-042：规划授权由 UI 对当前会话资源逐项勾选，并由 session ID 固定边界 | `tests/DeskManager.Core.Tests/Planning/PlanningRulesTests.cs`、`tests/DeskManager.Infrastructure.Tests/Planning/PlanProposalTests.cs` |
| FR-040–FR-049：严格 proposal schema、单次修复、会话资源边界、无 mutation 依赖 | `tests/DeskManager.Infrastructure.Tests/Planning/PlanProposalTests.cs`、`tests/DeskManager.Core.Tests/Planning/PlanningRulesTests.cs` |
| 草案/审阅不写正式任务、确认事务、失败草案手动回退、规划审计备份 | `tests/DeskManager.Infrastructure.Tests/Planning/PlanningWorkflowTests.cs` |
| Provider/Key 分离、Credential Locker fallback 与数据库无明文 Key | `tests/DeskManager.Infrastructure.Tests/Planning/PlanningSettingsTests.cs` |
| Draft Review 编辑、删除、排序和显式确认 UI 边界 | `tests/DeskManager.App.Tests/ViewModels/PlanningViewModelTests.cs` |
| FR-010–FR-018：悬停/离开延时、Escape、全屏暂停、交互锁 | `tests/DeskManager.Core.Tests/Windows/IslandInteractionStateMachineTests.cs` |
| FR-030–FR-035：灵动岛快速详情、节点状态、稳定选择、自定义排序及 UI 基础设施边界 | `tests/DeskManager.App.Tests/ViewModels/IslandViewModelTests.cs` |
| 首次引导、灵动岛暂停和排序偏好持久化 | `tests/DeskManager.Infrastructure.Tests/Persistence/AppPreferencesTests.cs`、`MigrationTests.cs` |
| FR-061、FR-065：默认提醒持久化与通知系统阻止状态 | `tests/DeskManager.Infrastructure.Tests/Persistence/AppPreferencesTests.cs`、`tests/DeskManager.Infrastructure.Tests/Reminders/ReminderTests.cs`、`src/DeskManager.App/ViewModels/MainWindowViewModel.cs` |
| x64/Arm64 single-project MSIX | `src/DeskManager.App/Package.appxmanifest`、`Microsoft.Windows.SDK.BuildTools.MSIX` 构建输出；签名主体与 `Authenticode` 类型在发布脚本/构建日志核对 |

阶段 6 的真实 Windows 验收必须单独记录环境：本机可执行启动、主/岛窗口句柄与启动阶段已验证；computer-use 若无法取得 WinUI 窗口所有权，不得声称完成视觉、焦点、DPI 或触摸验收。多 DPI、文本缩放、触摸长按拖动、真全屏、干净 VM 安装/升级/卸载及 Arm64 启动仍必须在对应硬件或 VM 矩阵执行。

测试方法继续使用 `FRxxx_Condition_ExpectedResult` 命名。后续阶段必须在此表追加基础设施、ViewModel、Windows UI、安全和备份的具体位置；本表不表示尚未进入实现阶段的需求已经通过。

初始追踪分配如下；实现测试时把范围映射细化到具体测试名：

| 产品需求 | 主要测试位置 |
| --- | --- |
| FR-001–FR-005 | 7.1 ViewModel、11 MSIX 与生命周期 |
| FR-010–FR-018 | 7.2 灵动岛窗口、7.3 输入、8 视觉矩阵、9 性能 |
| FR-020–FR-028 | 5.1 任务与时间轴、7.1 ViewModel、8 无障碍 |
| FR-030–FR-035 | 5.2 排序、7.3 输入、9 性能 |
| FR-040–FR-049 | 5.4 LLM schema、7.1 ViewModel、10 安全 |
| FR-050–FR-056 | 6.3 资源读取、6.4 网页安全、10 安全 |
| FR-060–FR-065 | 5.5 提醒、6.6 通知、11 生命周期 |
| FR-070–FR-075 | 5.3 完成/取消/恢复、6.1 SQLite |
| FR-080–FR-084 | 6.5 备份与恢复、10 安全、11 安装恢复 |
