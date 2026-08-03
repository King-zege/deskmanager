# DeskManager

DeskManager 是一个面向 Windows 11 的本地优先个人任务管理工具。它以屏幕顶部的“灵动岛”作为低干扰入口，用于快速查看任务、deadline、紧急程度和时间轴进度；复杂编辑、AI 任务拆分、资料管理与归档检索在完整主窗口中完成。

当前仓库已按 `AGENTS.md` 第 9 节建立 Core、SQLite、WinUI 主窗口、资源/备份/凭据/提醒、受限 LLM 草案流程和特殊灵动岛窗口。自动化门禁、x64/Arm64 Release 构建和签名 MSIX 生成均可在命令行执行；真实触摸、多 DPI、Arm64 启动与干净 VM 安装矩阵仍需在对应设备上执行，不能由本机自动化结果替代。

## v1 定位

- 平台：Windows 11，主显示器，单机单用户。
- UI：WinUI 3 + XAML，使用 Desktop Acrylic、Composition 动画和原生触摸输入。
- 运行时：.NET 10 LTS + Windows App SDK 2.2 稳定版。
- 数据：SQLite 为主存储，ZIP（JSON + 托管附件）用于备份与恢复。
- AI：用户配置 OpenAI-compatible endpoint；AI 只生成待审核草案，不能直接修改正式任务。
- 分发：本机开发与签名 MSIX；v1 不上架 Microsoft Store。

## 文档导航

| 文档 | 用途 |
| --- | --- |
| [AGENTS.md](AGENTS.md) | Agent 与工程贡献者必须遵循的架构、安全和质量规则 |
| [产品规格](docs/PRODUCT_SPEC.md) | 用户流程、功能行为、边界条件和产品验收标准 |
| [技术架构](docs/ARCHITECTURE.md) | 技术栈、模块边界、数据模型、服务接口和安全设计 |
| [设计系统](docs/DESIGN_SYSTEM.md) | 灵动岛尺寸、材质、圆角、颜色、动效和无障碍规范 |
| [测试计划](docs/TEST_PLAN.md) | 单元、集成、窗口、触摸、性能、安全和打包验收 |

文档发生冲突时，按以下顺序处理：产品行为以 `PRODUCT_SPEC.md` 为准；技术实现以 `ARCHITECTURE.md` 为准；视觉与交互参数以 `DESIGN_SYSTEM.md` 为准；工程执行规则以 `AGENTS.md` 为准。若冲突跨越这些边界，必须先更新并统一文档，再实现代码。

## 解决方案结构

```text
DeskManager.sln
src/
  DeskManager.App/             # WinUI 3、窗口、View 与 ViewModel
  DeskManager.Core/            # 领域模型、用例与公共接口
  DeskManager.Infrastructure/  # SQLite、LLM、文件、资源、备份与提醒编排
  DeskManager.Platform.Windows/# Credential Locker、通知与 Windows 平台适配
tests/
  DeskManager.Core.Tests/
  DeskManager.Infrastructure.Tests/
  DeskManager.App.Tests/
docs/
```

## 开发环境与构建入口

开发机需要：

- Windows 11 x64 或 Arm64；
- Visual Studio 2022（含 Windows App SDK / WinUI 工作负载）或兼容的最新稳定工具链；
- .NET 10 SDK；
- Windows 11 SDK；
- 用于正式安装的受信任 MSIX 签名证书；仅生成包时可使用临时测试证书，私钥不得进入仓库。

工程建立后，从仓库根目录使用以下质量门禁：

```powershell
dotnet restore DeskManager.sln
dotnet format DeskManager.sln --verify-no-changes
dotnet build DeskManager.sln -warnaserror --no-restore
dotnet test DeskManager.sln --no-build
```

具体规则、例外处理和文档同步要求见 [AGENTS.md](AGENTS.md)。

## 官方设计与平台依据

- [Apple Live Activities](https://developer.apple.com/design/human-interface-guidelines/live-activities?changes=l_8)
- [Apple Materials](https://developer.apple.com/design/human-interface-guidelines/materials)
- [Windows App SDK](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/)
- [Windows System Backdrops](https://learn.microsoft.com/en-us/windows/apps/develop/ui/system-backdrops)
- [.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy)

## v1 明确不包含

账户、云同步、多人协作、跨平台客户端、登录态网页读取、图片 OCR、表格正文解析、Microsoft Store 上架、自动更新，以及允许 LLM 执行本地文件或任务变更的自治工具。
