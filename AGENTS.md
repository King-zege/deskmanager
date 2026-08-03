# AGENTS.md

本文件适用于整个仓库。任何 agent 或工程贡献者在读取任务后，应先阅读本文件和与改动相关的 `docs/` 文档。

## 1. 文档优先级与工作方式

1. 产品行为以 `docs/PRODUCT_SPEC.md` 为准。
2. 模块、数据与接口以 `docs/ARCHITECTURE.md` 为准。
3. 视觉、输入和无障碍参数以 `docs/DESIGN_SYSTEM.md` 为准。
4. 验证方法与完成标准以 `docs/TEST_PLAN.md` 为准。
5. 本文件定义跨模块的工程与安全底线。

发现文档冲突、缺失的重要行为或不可实施的验收标准时，不得自行选择一种解释后继续。先记录冲突，更新相关文档使其一致，再实现代码和测试。

## 2. 不可违反的架构边界

- UI（View、ViewModel、窗口控制器）不得直接访问 `DbContext`、SQLite、文件系统、HTTP 客户端或 Credential Locker；必须通过 `DeskManager.Core` 中的用例/服务接口。
- `DeskManager.Core` 不得引用 WinUI、EF Core、Win32、HTTP、文件解析器或打包 API。
- `DeskManager.Infrastructure` 实现 Core 接口；不得把 EF 实体、HTTP DTO 或 Win32 句柄泄漏成领域公共类型。
- 特殊窗口、系统托盘、点击穿透、全屏检测和主显示器定位集中在 Windows 平台适配层；业务逻辑不得依赖 HWND。
- LLM 输出永远是草案。只有用户确认后的应用服务事务可以创建或修改正式任务。
- 数据库 schema 变化必须使用可回滚、版本化的 EF Core migration；禁止在启动时执行未版本化 DDL。
- 行为或公共契约变化必须在同一改动中更新产品规格、架构或设计文档以及对应测试。

## 3. 安全与隐私底线

- API Key 仅存入 Windows Credential Locker。禁止写入 SQLite、JSON、日志、异常消息、遥测、备份、测试夹具、快照或源代码。
- 禁止记录完整 Authorization header、完整 LLM 请求正文、获授权资源正文或用户文件内容。诊断日志只记录请求 ID、provider host、模型 ID、耗时、状态和脱敏错误类别。
- 读取网页或文件正文前，必须检查本次规划会话中对应资源的显式授权。历史授权不得自动沿用到新会话。
- 网页读取仅允许公开 `http`/`https` URL；每次重定向都重新验证 scheme、host 和目标地址。拒绝凭据 URL、`file:`、loopback、link-local 和私有网段目标。
- 本地正文读取仅允许用户通过文件选择器明确添加的 TXT、Markdown、PDF、DOCX；不递归扫描目录，不跟随符号链接越过已选择文件。
- Markdown 原始 HTML 与脚本必须禁用；外部链接打开前显示实际目标，禁止应用内执行活动内容。
- ZIP 导入必须防止 Zip Slip、压缩炸弹、路径穿越和 schema 降级；冲突数据不得静默覆盖。
- 测试不得使用真实 API Key、私人 URL 或用户文件。使用本地 mock server 和合成夹具。

## 4. 编码与依赖规则

- C# 启用 nullable reference types、implicit usings 和 analyzers；警告按错误处理。
- 异步 I/O 使用 `async`/`await`，公共异步接口接收 `CancellationToken`；禁止 `.Result`、`.Wait()` 和 UI 线程阻塞。
- 使用构造函数依赖注入；禁止 service locator、全局可变 singleton 和 ViewModel 内部 `new` 基础设施实现。
- 领域时间使用 `DateTimeOffset`，持久化为 UTC，并单独保存 IANA/Windows 时区 ID；禁止以未标明时区的 `DateTime` 作为公共契约。
- 数据 ID 使用 `Guid`；排序必须有稳定的最终 tie-breaker，不依赖数据库未指定顺序。
- 数据写入通过应用服务的单个事务完成；审计事件与业务数据必须同事务提交。
- 新增第三方依赖前检查许可证、维护状态、Windows/.NET 兼容性和是否能被标准库替代，并在 `ARCHITECTURE.md` 记录用途。
- 不在 UI 层复制业务验证；共用验证进入 Core，并由 UI 映射为可操作的错误信息。

## 5. UI、窗口与无障碍规则

- 悬停展开不得激活窗口或抢走前台应用焦点；只有明确点击、触摸或键盘操作才允许激活。
- 收起态的鼠标检测不得使用会吞掉浏览器顶部点击的透明覆盖窗口。
- 真正全屏前台窗口出现时暂停灵动岛；普通最大化窗口不视为全屏。
- 动画只改变 compositor 友好的属性（如 opacity、translation、scale）；禁止用高频布局重排模拟过渡。
- 状态与紧急度不得只通过颜色表达。所有交互必须有键盘路径、可访问名称和清晰焦点状态。
- 透明、动画或高对比度系统设置关闭相关效果时，必须使用 `DESIGN_SYSTEM.md` 规定的回退，不得强制覆盖用户偏好。

## 6. LLM 规划规则

- 对外工具仅暴露 `read_approved_resource` 与 `propose_task_plan` 所需能力，不提供任务仓储、文件写入、shell、浏览器控制或任意 URL 抓取工具。
- 结构化输出必须按 `ARCHITECTURE.md` 的 schema 做严格验证；日期、枚举、节点顺序和文本长度不合法时拒绝进入正式模型。
- 首次验证失败可自动发起一次修复请求；第二次失败后停止调用并转入可编辑的失败草案。
- 用户对草案的保留、删除、修改和排序都写入审计记录；正式任务只保存最终确认内容和必要审计元数据。

## 7. 数据与迁移规则

- SQLite 启用 foreign keys 和 WAL；所有 migration 必须包含升级测试，破坏性变更必须提供数据搬迁策略。
- 托管附件使用稳定 GUID 路径和 SHA-256 校验；展示名称不得直接作为磁盘路径。
- 删除或替换托管附件前检查引用数。归档不得删除附件。
- 备份 manifest 必须包含 format version、导出时间、应用版本、条目清单和校验值；凭据永不导出。
- 导入先验证、再预览、最后事务性提交。失败时数据库和附件资料库都必须回到导入前状态。

## 8. 测试与完成门禁

工程建立后，在仓库根目录运行：

```powershell
dotnet restore DeskManager.sln
dotnet format DeskManager.sln --verify-no-changes
dotnet build DeskManager.sln -warnaserror --no-restore
dotnet test DeskManager.sln --no-build
```

若仓库配置了 secret scanner，必须同时通过；CI 应使用 `gitleaks` 或等价工具，并对输出做脱敏。提交完成前还需：

- 检查 `git diff`，确认没有凭据、私人路径、生成物或无关改动；
- 为行为变化增加或更新测试，并在 `docs/TEST_PLAN.md` 中保持可追踪性；
- 对窗口、触摸、透明效果或无障碍变化执行对应的 Windows 11 手工矩阵；
- 不以“本机看起来正常”代替自动化与规格验收。

当前仓库只有规格文档，上述 `dotnet` 命令将在解决方案搭建后生效。在此之前，文档任务至少检查 Markdown 链接、标题结构、术语和跨文档契约一致性。

## 9. 推荐实现顺序

1. 建立 Core 领域模型、验证和排序规则。
2. 建立 SQLite persistence、migration 与事务测试。
3. 建立主窗口的任务/时间轴/归档流程。
4. 建立资源、备份、Credential Locker 和提醒。
5. 建立受限 LLM 草案流程。
6. 最后实现特殊灵动岛窗口、手势和 Composition 动画，并在真实 Windows 11/DPI 组合上验收。

此顺序不改变产品优先级；它用于尽早稳定数据与安全边界，减少特殊窗口开发对核心行为的干扰。
