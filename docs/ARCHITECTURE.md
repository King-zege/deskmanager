# DeskManager v1 技术架构

## 1. 架构目标

架构优先保证四件事：原生窗口与动画体验、本地数据可靠性、LLM 权限可审计、核心业务可在不启动 WinUI 的情况下测试。UI 特效不得侵入领域模型，AI 和系统集成都必须可替换、可模拟。

## 2. 技术栈决策

| 领域 | 决策 | 说明 |
| --- | --- | --- |
| UI | C#、XAML、WinUI 3 | Windows 11 原生控件、输入、无障碍和 Composition |
| Runtime | .NET 10 LTS | 使用受支持 LTS，并在建仓时固定最新补丁 |
| Platform SDK | Windows App SDK 2.2.0 stable | AppWindow、Desktop Acrylic、通知、打包；只用稳定 API |
| 架构 | MVVM + application services + DI | ViewModel 不直接访问基础设施 |
| 数据库 | SQLite + EF Core SQLite 10.0.10 | 本地关系数据、迁移、事务与查询 |
| JSON | System.Text.Json | LLM schema、备份与本地 DTO |
| HTTP | 专用 `HttpClient` + 限权 handler | OpenAI-compatible API 与公开网页抓取；分别配置超时、重定向和目标校验，不共享 Authorization 状态 |
| 网页 | AngleSharp | 提取公开 HTML 的可见正文和基础元数据 |
| DOCX | `System.IO.Compression` + `System.Xml.Linq` | 标准库只读提取 Open XML 段落文本，不加载宏或活动内容 |
| PDF | PdfPig | 只读文本提取；扫描件不做 OCR |
| Markdown | Markdig | 禁用 raw HTML，渲染到原生 WinUI 文本结构 |
| 凭据 | Windows Credential Locker | API Key 不进入应用数据 |
| 通知 | AppNotificationBuilder + ScheduledToastNotification | 由 Windows 调度未来提醒 |
| 包装 | single-project signed MSIX | 本机安装、干净卸载、应用身份和通知支持 |

### 2.1 第三方依赖记录

| 依赖 | 版本 | 许可证 | 用途与选择理由 |
| --- | --- | --- | --- |
| `Microsoft.EntityFrameworkCore.Sqlite` / `Design` | 10.0.10 | MIT | 官方 .NET 10 SQLite provider 与版本化 migration 工具；标准库不提供 ORM、迁移和乐观并发能力 |
| `SQLitePCLRaw.bundle_e_sqlite3` | 3.0.5 | Apache-2.0 | 显式覆盖 EF Core 默认传递版本 2.1.11 的已知 High 漏洞，并提供 SQLite 3.53.4 原生运行时；已通过 NuGet 传递漏洞扫描 |
| `Microsoft.WindowsAppSDK` | 2.2.0 | MIT | WinUI 3、AppWindow、通知与 single-project MSIX；阶段开发构建使用 unpackaged x64 profile，发布构建仍必须切换为签名 MSIX 并完成 x64/Arm64 门禁 |
| `Microsoft.Windows.SDK.BuildTools.MSIX` | 1.7.260610101 | MIT / Microsoft Windows SDK tools license | 官方、可固定版本的 single-project MSIX 生成与签名 targets；用于无 Visual Studio 全局安装的命令行与 CI 构建，`PrivateAssets=all`，不进入运行时依赖 |
| `AngleSharp` | 1.7.0 | MIT | 解析公开 HTML 并只提取可见正文；显式移除脚本、样式和嵌入活动内容 |
| `PdfPig` | 0.1.15 | Apache-2.0 | 纯托管、只读 PDF 文本提取；扫描件不做 OCR，解析在后台执行 |
| `Markdig` | 1.3.2 | BSD-2-Clause | 禁用 raw HTML 后解析 Markdown AST，并渲染为原生 WinUI 文本、列表、强调、链接与代码结构；不使用 WebView |
| xUnit / Microsoft.NET.Test.Sdk / coverlet | 见测试项目锁定版本 | Apache-2.0 / MIT | 自动化测试与覆盖率收集，仅用于测试项目 |

依赖升级必须继续执行 `dotnet list DeskManager.sln package --vulnerable --include-transitive`；不得通过抑制 `NU1903` 接受 High 漏洞。

参考：[Windows App SDK](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/)、[Desktop Acrylic](https://learn.microsoft.com/en-us/windows/apps/develop/ui/system-backdrops)、[计划通知](https://learn.microsoft.com/hi-in/windows/apps/develop/notifications/app-notifications/app-notifications-scheduled)、[Credential Locker](https://learn.microsoft.com/en-us/windows/apps/develop/security/credential-locker)、[.NET 支持策略](https://dotnet.microsoft.com/en-us/platform/support/policy)。

## 3. 解决方案与依赖方向

```text
DeskManager.App
  ├─ references DeskManager.Core
  ├─ references DeskManager.Infrastructure (composition root only)
  └─ references DeskManager.Platform.Windows (composition root and window host only)

DeskManager.Platform.Windows
  └─ references DeskManager.Core

DeskManager.Infrastructure
  └─ references DeskManager.Core

DeskManager.Core
  └─ references no UI, database, HTTP, Win32, or packaging project
```

### 3.1 `DeskManager.Core`

- 领域实体、枚举、值对象与验证；
- 排序、归档、恢复、草案确认等用例；
- repository、clock、planning agent、resource reader、reminder、backup 等接口；
- 与平台无关的错误类型和结果对象。

### 3.2 `DeskManager.Infrastructure`

- EF Core `DbContext`、repository、migration 和 SQLite 配置；
- OpenAI-compatible 客户端、严格 schema 验证和重试；
- 网页、TXT/Markdown、PDF、DOCX 内容读取；
- 托管附件、备份 ZIP、哈希和安全导入；
- 不包含 Credential Locker、Windows 通知或 Win32 句柄；这些实现集中在 `DeskManager.Platform.Windows`。

### 3.3 `DeskManager.Platform.Windows`

- Windows Credential Locker、计划通知与通知状态；
- 特殊窗口、托盘、全屏检测、定位、点击穿透与 Composition 平台适配；
- 只实现 Core 契约，不向 Core 或 Infrastructure 泄漏 WinRT/Win32 类型。

### 3.4 `DeskManager.App`

- WinUI View、ViewModel、资源字典和导航；
- 主窗口、灵动岛窗口、托盘生命周期；
- Composition 动画、鼠标/触摸/键盘手势；
- 依赖注入 composition root 与全局错误呈现；
- 不包含持久化、HTTP 或资源解析业务代码。

ViewModel 构造函数只接收 Core 用例/查询接口；`App.xaml.cs` 是唯一允许引用 Infrastructure 的 composition root。开发期 unpackaged profile 仅用于自动化编译与测试，不改变发布物必须为 signed single-project MSIX 的要求。

## 4. 运行时组件

```mermaid
flowchart LR
    UI["WinUI Views / ViewModels"] --> UseCases["Core application services"]
    Island["Island window controller"] --> UseCases
    UseCases --> Repo["Task repositories"]
    UseCases --> Planner["Restricted planning agent"]
    UseCases --> Resources["Approved resource readers"]
    UseCases --> Reminders["Reminder scheduler"]
    UseCases --> Backup["Backup service"]
    Repo --> SQLite[(SQLite)]
    Planner --> LLM["OpenAI-compatible endpoint"]
    Resources --> Files["Selected files / public web"]
    Reminders --> Windows["Windows scheduled notifications"]
    Backup --> Zip["Versioned ZIP"]
```

应用是单进程、单实例。进程中维护两个顶级窗口：主窗口和灵动岛窗口。关闭主窗口只隐藏；托盘“退出”结束进程。第二次启动把命令转发给已有实例并打开主窗口，不能创建第二套数据库连接与提醒计划。

## 5. 公共领域模型

所有 ID 使用 `Guid`，业务时间使用 `DateTimeOffset`。数据库保存 UTC 值；用户输入时的 Windows time zone ID 单独保存，用于解释和显示原始时刻。

### 5.1 枚举

```csharp
public enum Urgency { Critical = 0, High = 1, Normal = 2, Low = 3 }
public enum NodeStatus { Pending = 0, InProgress = 1, Completed = 2 }
public enum TaskLifecycle { Active = 0, Archived = 1 }
public enum ArchiveOutcome { Completed = 0, Cancelled = 1 }
public enum SortMode { Automatic = 0, Custom = 1 }
public enum ResourceKind { Url = 0, LinkedFile = 1, ManagedFile = 2 }
public enum DraftDecision { Accepted = 0, Modified = 1, Removed = 2 }
```

枚举数值持久化后不得重排或复用；新增值只能追加，并提供旧版本行为。

### 5.2 实体字段

#### `Task`（C# 类型名 `DeskTask`）

产品和数据库语义继续称为 Task；C# 聚合根使用 `DeskTask`，避免与 `System.Threading.Tasks.Task` 冲突。数据库表名仍为 `Tasks`，对外 DTO 使用 `TaskDetails`、`TaskSummary` 等用途明确的名称。

| 字段 | 类型 | 规则 |
| --- | --- | --- |
| `Id` | `Guid` | 主键 |
| `Title` | `string` | 必填，1–200 字符 |
| `Description` | `string?` | 纯文本摘要 |
| `NotesMarkdown` | `string?` | 禁止 raw HTML |
| `DeadlineUtc` | `DateTimeOffset?` | 可空 |
| `DeadlineTimeZoneId` | `string?` | 有 deadline 时必填 |
| `Urgency` | `Urgency` | 默认 `Normal` |
| `Lifecycle` | `TaskLifecycle` | 活跃或归档 |
| `ArchiveOutcome` | `ArchiveOutcome?` | 仅归档时存在 |
| `ArchivedAtUtc` | `DateTimeOffset?` | 与归档状态一致 |
| `ManualRank` | `decimal?` | 自定义排序使用 |
| `CreatedAtUtc` / `UpdatedAtUtc` | `DateTimeOffset` | 审计字段 |
| `Version` | `long` | 乐观并发版本 |

#### `TimelineNode`

包含 `Id`、`TaskId`、`Title`、`Description`、`PlannedStartUtc?`、`DueAtUtc?`、对应 time zone ID、`Status`、`Position`、创建/修改时间。`DueAtUtc` 不得早于 `PlannedStartUtc`；`Position` 在单任务内唯一且稳定。

#### `Reminder`

包含 `Id`、`TaskId`、`Offset`、计算后的 `ScheduledAtUtc`、Windows `Tag`/`Group`、`DeliveryState`、最后协调时间和可选失败类别。一个任务内 `Offset` 唯一；任务 deadline 变化时重新计算。

#### `Resource`

包含 `Id`、`TaskId`、`Kind`、`DisplayName`、`Url?`、`OriginalPath?`、`ManagedRelativePath?`、`MimeType?`、`SizeBytes?`、`Sha256?`、`LastKnownModifiedAtUtc?`、`AvailabilityState` 和审计时间。托管路径永远相对于应用资料库，不接受导入包中的绝对目标路径。

#### `PlanningSession` 与 `PlanningDraftNode`

`PlanningSession` 保存 provider host、模型 ID、用户任务输入、输出状态、开始/结束时间、修复次数、脱敏错误类别和最终确认时间。它不保存 Key、Authorization header 或资源正文。

`PlanningDraftNode` 保存模型返回字段、最终用户字段、顺序与 `DraftDecision`，用于还原“模型建议了什么、用户如何处理”。

阶段 5 的实现把 `OpenAiCompatiblePlanningAgent` 与 `SqlitePlanningWorkflow` 分离：前者只接收当前会话批准的资源读取结果并返回 `PlanProposal`，构造函数不接受 repository 或 mutation 服务；后者保存草案审计，并仅在用户调用 `ConfirmAsync` 时以单个 SQLite 事务写入正式任务、节点、资源关联、提醒和变更事件。Provider HTTP 禁止自动重定向，响应限制为 1 MiB；结构校验最多发起一次修复请求。

#### `TaskChangeEvent`

追加式事件，包含任务 ID、事件类型、发生时间、来源（User/AIProposal/System）、字段级脱敏差异和 correlation ID。资源正文、Markdown 全文和路径不得复制进事件；只记录字段名、摘要哈希或必要状态。

#### `AppSettings`

保存排序模式、开机启动选择、视觉/交互偏好、默认提醒提前量、provider Base URL、Model ID、请求超时、显式开发模式和 Key 的 Credential Locker resource identifier。不得保存 Key 本身。

## 6. 核心服务契约

接口定义在 Core，所有 I/O 方法异步并接收 `CancellationToken`。

```csharp
public interface ITaskService
{
    Task<TaskDetails> CreateAsync(ConfirmedTaskDraft draft, CancellationToken ct);
    Task<TaskDetails> UpdateAsync(TaskUpdate update, CancellationToken ct);
    Task CompleteAsync(Guid taskId, bool confirmIncompleteNodes, CancellationToken ct);
    Task CancelAsync(Guid taskId, CancellationToken ct);
    Task ReactivateAsync(Guid taskId, CancellationToken ct);
    Task ReorderAsync(IReadOnlyList<Guid> orderedTaskIds, CancellationToken ct);
}

public interface IPlanningAgent
{
    Task<PlanningAgentResult> ProposeAsync(PlanningRequest request, CancellationToken ct);
}

public interface IResourceContentReader
{
    Task<ResourceReadResult> ReadApprovedAsync(ApprovedResource resource, CancellationToken ct);
}

public interface IReminderScheduler
{
    Task ReconcileTaskAsync(Guid taskId, CancellationToken ct);
    Task ReconcileAllAsync(CancellationToken ct);
    Task<IReadOnlyList<MissedReminder>> FindMissedAsync(CancellationToken ct);
}

public interface IArchiveService
{
    Task<PagedResult<ArchivedTaskSummary>> SearchAsync(ArchiveQuery query, CancellationToken ct);
    Task<TaskDetails> GetAsync(Guid taskId, CancellationToken ct);
}

public interface IBackupService
{
    Task<BackupManifest> ExportAsync(string destinationPath, CancellationToken ct);
    Task<ImportPreview> PreviewImportAsync(string sourcePath, CancellationToken ct);
    Task<ImportResult> ImportAsync(ValidatedImport import, CancellationToken ct);
}

public interface IIslandWindowController
{
    Task ShowCollapsedAsync(CancellationToken ct);
    Task ShowExpandedAsync(bool activate, CancellationToken ct);
    Task ShowQuickDetailAsync(Guid taskId, bool activate, CancellationToken ct);
    Task SuspendForFullscreenAsync(CancellationToken ct);
}
```

实际实现可以增加查询接口和结果类型，但不得合并接口到一个拥有数据库、LLM、文件和窗口权限的“全能服务”。

## 7. 排序与状态规则

自动排序必须使用以下稳定 key：

```text
Urgency ascending enum value
HasDeadline descending
DeadlineUtc ascending (null last)
CreatedAtUtc ascending
Id ascending
```

切换到 Custom 时，在事务内按当前自动顺序分配间隔 rank。拖动优先用相邻 rank 中值；无法再安全插入时为整个列表重新归一化。Custom 查询按 `ManualRank`、`Id` 排序。

归档不是删除。`Complete` 和 `Cancel` 写入 outcome 并取消未来通知；`Reactivate` 清除当前 outcome、重新计划仍在未来的提醒，同时保留历史事件。

## 8. LLM 协议与权限

### 8.1 Provider 配置

用户配置 `BaseUrl`、`ApiKey`、`ModelId` 和请求超时。`BaseUrl` 必须是 HTTPS；只允许用户显式开启开发模式后使用 loopback HTTP mock。Key 从 Credential Locker 读取并只存在于请求生命周期内。

### 8.2 受限 agent

规划编排器只允许：

1. 对本次会话已授权资源调用 `read_approved_resource`；
2. 返回一次 `propose_task_plan` 结构化结果。

它没有 repository、任务 mutation、shell、文件写入、浏览器会话或任意 URL 工具。授权集合由应用生成，模型不能通过提供新路径或 URL 扩大集合。

### 8.3 `propose_task_plan` schema

```json
{
  "title": "string, 1..200",
  "summary": "string",
  "suggestedUrgency": "Critical | High | Normal | Low",
  "suggestedDeadline": "ISO-8601 offset date-time or null",
  "nodes": [
    {
      "tempId": "string unique within proposal",
      "title": "string",
      "description": "string",
      "plannedStart": "ISO-8601 offset date-time or null",
      "dueAt": "ISO-8601 offset date-time or null"
    }
  ],
  "warnings": ["string"]
}
```

反序列化使用拒绝未知枚举、缺失必填字段、重复 `tempId`、非法日期和非法时间顺序的严格设置。失败后把结构化验证错误发送给模型修复一次；第二次失败产生 `InvalidModelOutput`，不会进入正式任务事务。

正文发送必须先在 UI 显示已授权资源与截断状态。提取内容按资源设置上限并受总请求预算限制；截断必须写入模型上下文和用户可见警告，不能悄悄省略。

## 9. 数据库与事务

- 应用启动执行已提交 migration；迁移失败时进入只读保护模式。
- 连接打开后执行 `PRAGMA foreign_keys=ON` 和 `PRAGMA journal_mode=WAL`。
- UI 操作使用短生命周期 unit of work；不得在窗口生命周期持有 tracking `DbContext`。
- 创建/确认草案时，任务、节点、资源关联、提醒记录、规划决策与变更事件同事务提交。
- 外部副作用使用 transaction-outbox 风格协调：数据库先记录“待调度通知/待复制附件”，提交后执行；失败保留可重试状态。涉及托管文件导入时先写临时目录，数据库提交成功后原子移动，失败清理。
- SQLite 定期 checkpoint；应用升级或显式备份前使用 SQLite backup API 获取一致快照，不复制正在写入的裸数据库文件。

## 10. 文件与备份

应用数据使用 MSIX LocalState。托管附件布局：

```text
LocalState/
  data/deskmanager.db
  library/{resource-guid}/{sanitized-display-name}
  temp/import/{operation-guid}/
  logs/deskmanager-{date}.log
```

日志使用滚动和大小上限，并默认只保留短周期诊断信息。

备份 ZIP：

```text
manifest.json
data/tasks.json
data/timeline-nodes.json
data/reminders.json
data/resources.json
data/planning-history.json
data/change-events.json
library/{resource-guid}/...
```

`manifest.json` 包含 `formatVersion`、应用版本、导出时间、文件大小和 SHA-256。导入以只读流逐项验证，不把未验证条目解压到磁盘；限制条目数、单项大小、总展开大小和压缩比，校验所有路径与哈希后才生成一次性预览令牌。确认提交时，附件直接写入新的 GUID 路径，并与数据库事务共同失败清理。冲突内容创建新 GUID，并修复内部引用。

## 11. 窗口与系统集成

- 使用无边框 WinUI 顶级窗口承载灵动岛，`AppWindow` 管理位置和大小；Win32 adapter 管理 no-activate、tool-window、点击穿透和 z-order 细节。
- Collapsed 鼠标触发通过低成本全局光标位置采样或等价的非拦截机制完成，禁止用覆盖浏览器的透明窗口捕获 hover。
- 进入交互态后窗口恢复正常 hit test；离开或收起后恢复非拦截状态。
- 全屏检测比较前台窗口 bounds 与其显示器 bounds，并排除桌面、任务栏和本应用窗口。
- 主显示器、DPI、工作区或显示拓扑变化时重新定位；v1 不在副屏创建入口。
- 系统托盘使用 Windows Shell notification icon adapter；主窗口与灵动岛共享同一应用状态。
- 开机启动使用 MSIX `StartupTask`，只有首次引导获得用户选择后才请求启用。
- `IslandInteractionStateMachine` 在 Core 中只表达 250ms 展开、400ms 收起、Quick Detail/Escape、交互锁与全屏暂停；HWND、主显示器/DPI、`WS_EX_NOACTIVATE`、`WS_EX_TOOLWINDOW`、圆角 region 和全屏检测全部由 `DeskManager.Platform.Windows` 适配器实现。
- 系统恢复由 Windows 电源事件适配器转换为 Core 事件，composition root 只调用提醒协调接口；排序模式、首次引导和灵动岛暂停状态通过应用偏好接口持久化。
- 默认提醒提前量也由应用偏好接口持久化；主窗口只调用 Core 契约，不能直接读取设置表。资源打开由 Windows 平台适配器完成，UI 必须先展示 URL、链接文件实际路径或托管相对目标并获得确认；托管路径必须再次验证位于资料库根目录内。
- Markdown 使用禁用 HTML 的 Markdig pipeline 生成 AST，再渲染到原生 `RichTextBlock`。只把绝对 HTTP/HTTPS 链接映射为可点击元素，点击后展示实际目标并由平台适配器打开；不使用 WebView，也不执行 raw HTML、脚本或远程嵌入。

## 12. 通知调度

使用 `AppNotificationBuilder` 生成内容，并用 `ScheduledToastNotification`/`AddToSchedule` 注册。`Reminder.Id` 映射到稳定 Tag，任务 ID 映射 Group，从而能精确取消或替换。

计划通知的系统投递窗口有限；应用在启动和系统恢复时：

1. 读取所有已到期但未确认投递的 reminder；
2. 按任务取消旧 schedule，并从数据库逐条重建未来 schedule；
3. 将错过项按任务合并为一条摘要通知；
4. 标记协调结果，避免下一次重复提示。

禁用系统通知不删除 reminder。应用不以管理员权限运行，因为 Windows App SDK 通知不支持 elevated app。

## 13. 错误、日志与恢复

Core 使用稳定错误码，如 `ValidationFailed`、`ConcurrencyConflict`、`ResourceNotApproved`、`ProviderUnavailable`、`InvalidModelOutput`、`NotificationSchedulingFailed`、`BackupValidationFailed`。UI 把错误码映射为中文提示和下一步动作。

日志禁止存储敏感正文。允许字段：correlation ID、错误码、模块、操作名、耗时、provider host、model ID、HTTP status、资源类型和脱敏异常栈。用户可在设置中导出诊断包，导出前再次执行敏感字段过滤。

启动诊断只记录固定阶段类别、异常类型、HRESULT 与移除本机绝对路径后的短错误信息；单文件超过 64 KiB 时轮换。它不记录任务、资源、请求正文、Key 或 Authorization header。

## 14. 打包与版本兼容

- 使用 single-project MSIX，x64 为首个必测架构，Arm64 在 v1 发布前完成构建与基本验收。
- 本机测试包使用受信任开发证书签名；证书和私钥不进入仓库。
- 数据库 migration 与备份 `formatVersion` 独立于应用版本。
- 升级必须保留 LocalState；卸载是否保留数据由 Windows/MSIX 行为决定，应用内先提供显式备份入口。
- v1 不实现 Store、自动更新或云端崩溃遥测。
- Release 为 .NET 自包含；仓库不保存 PFX、私钥或证书密码。本机测试证书在构建会话中生成、签名后销毁私钥，只把公开 `.cer` 与签名包放入 `AppPackages`。正式发布必须替换为发布方受信任证书。
