# Windows Native 开发

安装 [global.json](../global.json) 固定的 .NET 10 SDK。Windows 开发机使用 Windows 11 x64（24H2 / Build 26100 起）。WPF 目标 `net10.0-windows10.0.26100.0` 指定 Windows API 基线，Win32 负责采集，Windows SDK 提供 WinRT OCR 投影。运行目标为 `win-x64`，Windows Server 2025 用于 CI 构建和自动化。

```sh
# Linux
dotnet restore apps/windows/Pinora.sln -p:EnableWindowsTargeting=true --locked-mode
dotnet build apps/windows/Pinora.sln -p:EnableWindowsTargeting=true -c Release --no-restore
dotnet test apps/windows/tests/Pinora.Core.Tests -c Release --no-build
python3 -m unittest discover -s scripts -p 'test_*.py'
```

```powershell
# Windows
dotnet restore apps/windows/Pinora.sln --locked-mode
dotnet build apps/windows/Pinora.sln -c Release --no-restore
dotnet test apps/windows/Pinora.sln -c Release --no-build
dotnet run --project apps/windows/src/Pinora.App -c Release
```

NuGet 依赖变化使用同一 SDK 重新生成并审查锁文件。编译器告警视为错误。应用默认启动到系统托盘。[模块依赖](architecture.md)与[截图契约](../specs/features/region-capture.md)是后续迭代依据。

## Windows 桌面 PoC

在交互式 Windows 会话中运行上述 Windows 命令。先从托盘退出其他 Pinora 实例，让测试进程能够注册 `Ctrl+Shift+9`。仅复跑桌面和投影测试可在 Release 构建后使用以下入口。

```powershell
dotnet test apps/windows/tests/Pinora.Windows.Tests -c Release --no-build --filter "FullyQualifiedName~Desktop|FullyQualifiedName~DisplayProjection"
```

- 工程依赖 .NET 10 Windows Desktop（WPF、系统托盘使用的 Windows Forms）、User32、GDI32、DWM 和系统 PNG／JPEG 编码器。测试使用锁定的 Microsoft.NET.Test.Sdk 与 xUnit。Windows SDK 目标包由固定 SDK 解析为 `Microsoft.Windows.SDK.NET.Ref 10.0.26100.57`，本机识别需要 Windows OCR 语言组件。WGC 仍待评估。
- 清单声明 `asInvoker`、`uiAccess=false`、`PerMonitorV2`。以普通用户在可交互、未锁定的桌面运行。热键占用会降级到托盘，捕获只读当前桌面，剪贴板写入、配置及图片保存由用户触发，保存目录需要写权限。安全桌面、受保护内容和部分硬件叠加层可能无法采集。
- Windows 测试会短暂创建托盘图标、注册全局键、显示测试窗并读取桌面像素。使用隔离测试桌面。热键测试向窗口投递测试消息，覆盖层测试在一台显示器上使用两块合成画面。真实键盘、系统托盘交互与多台显示器的逐屏缩放按[设备清单](verification.md)验收。

## CI 与候选

[Windows Native CI](../.github/workflows/ci.yml) 响应 PR、`main`/`next/**` push 和手动运行。Linux 对 Core 运行单测、Windows targeting 构建和分发规则测试。Windows runner 验证相同版本的 WPF 编译、核心/Windows 测试、两种安装包与 ZIP、安装内容和两种运行模式的进程启动。检查通过后上传保留 30 天的 Windows 候选，并提供仅含轻量安装器和校验清单的下载。

用 Windows PowerShell 7、Python 3.11+ 和 Inno Setup 7.1.1 在干净 Git 检出中重现候选。使用全新输出目录。

```powershell
$compilerDir = Join-Path $env:TEMP 'pinora-inno'
./scripts/install-inno.ps1 -Destination $compilerDir
./scripts/build-windows-candidate.ps1 -Compiler (Join-Path $compilerDir 'ISCC.exe')
./scripts/test-windows-candidate.ps1
```

烟测需要隔离 runner 或 VM，采用临时目录安装。正式设备测试与草稿批准流程见 [验收](verification.md)和[分发规范](distribution.md)。

离线扫码使用 [ZXing.Net 0.16.11](https://www.nuget.org/packages/ZXing.Net/0.16.11) 的托管解码器。依赖固定在平台项目和各消费项目的 NuGet 锁文件中，无新增 UI 框架。Apache-2.0 许可以 `ZXing.Net-LICENSE.txt` 随应用发布。扫码与 Windows OCR 都无需网络、凭据或摄像头权限。

## Spec-driven coordination

This guide adopts the base, native-Windows and distribution profiles for coordination. The documentation profile applies to this guidance. The source is Manifest `274c622dcc3a506d1fc68bd3301c6f2e333af6c0`. Use these local rules during ordinary development. [Multi-agent standard](https://github.com/KnowSky404/Manifest/blob/274c622dcc3a506d1fc68bd3301c6f2e333af6c0/docs/MULTI_AGENT_DEVELOPMENT.md) · [Development workflow](https://github.com/KnowSky404/Manifest/blob/274c622dcc3a506d1fc68bd3301c6f2e333af6c0/docs/AI_NATIVE_DEVELOPMENT_WORKFLOW.md) · [Initialization](https://github.com/KnowSky404/Manifest/blob/274c622dcc3a506d1fc68bd3301c6f2e333af6c0/docs/PROJECT_INITIALIZATION.md) · [Profiles](https://github.com/KnowSky404/Manifest/blob/274c622dcc3a506d1fc68bd3301c6f2e333af6c0/docs/PROJECT_PROFILES.md)

The [optional Tarot operator profiles](https://github.com/KnowSky404/Manifest/blob/274c622dcc3a506d1fc68bd3301c6f2e333af6c0/docs/TAROT_PROTOCOL.md) layer role names and routing over this standard. They do not install agents, require a model, substitute for observed tool capability, change repository write scopes or authorize a merge, PRE delivery, or publication. Account-level prompts stay with the operator; record actual execution and fallback against the task's original gates.

Assign one lead for scope, task readiness, integration and delivery, including solo work. Record coordination complexity (C0–C3) and risk (R0–R3) separately in the existing spec, issue or PR and reassess both when scope changes. Apply all risk-based review and acceptance gates to the actual change.

| Complexity | Execution |
| --- | --- |
| C0 | One clear edit. The lead works alone. |
| C1 | One bounded module. The lead can delegate a focused investigation or check. |
| C2 | Several components. Delegate separable implementation or verification by default where supported and authorized. |
| C3 | System migration or cross-platform change. Sequence milestones by dependency and delegate independent work within each milestone where supported and authorized. |

Use only roles the work needs. One person or agent can hold compatible roles. The lead normally delegates one level deep within the original authorization.

| Role | Pinora responsibility |
| --- | --- |
| Lead, product and architecture | Agree on observable behavior and non-goals, name the owner of each shared contract, and settle integration and risk. Record material design decisions in the spec or an ADR. |
| Windows UI | Own assigned WPF presentation and interaction files in `Pinora.App`. Specify DPI projection to DIPs, focus, shortcuts, AutomationIds and rendered states where affected. |
| Capture and Core | Own assigned capture workflows, Windows platform adapters or `Pinora.Core` files. Keep the capture and output contract in physical pixels and preserve Core's independence from WPF and Win32. |
| Packaging | Own assigned installer, portable package or verification inputs. Keep the version, source SHA, package identity and checksum evidence aligned with the existing release policy. |
| QA and reviewers | Derive regression and failure cases from the spec. Record Linux/Core, hosted Windows/WPF and package checks separately from real Windows 11 interaction or device acceptance. Apply independent and security review as required. |

### Task handoff and integration

1. Before material implementation, agree on one spec revision, base SHA and shared interfaces. State scope, non-goals, constraints, data units and failure behavior where relevant. Assign stable acceptance IDs for observable outcomes. Small tasks can keep their criteria in the issue or PR. If a shared contract changes, pause dependent work, update the revision and revalidate affected tasks and evidence.
2. For each assignment, record its ID, owner, dependencies, acceptance IDs, branch/worktree or read-only workspace, allowed file writes (or none), deliverable and verification. Start only ready work. Give each file one concurrent writer, including shared contracts, lockfiles, generated files and workflow definitions. Use separate worktrees for concurrent writers and serialize overlaps across worktrees. Have the lead coordinate staging and commits when a checkout must be shared.
3. At handoff, return the commit or patch, changed scope, verification commands and results, findings and blockers. The lead reviews the actual diff and affected context, integrates in dependency order, and verifies the combined tree against the actual base and final revision. For each acceptance ID, record its evidence and pass, fail or pending verdict. Record reviewer, reviewed HEAD, scope, conclusion and disposition for independent or required reviews.
4. If independent tasks or workers are unavailable, or cost or coordination outweighs the benefit, record the constraint and continue eligible work sequentially in dependency order. Record unavailable checks as pending and required gates as blocked until the required evidence is available. An author's second pass remains self-review. A C0/R3 change reviewed only by its author stays blocked until there is independent review or an Owner-approved equivalent.

For rollout, compare similar tasks using elapsed time, first-pass CI and acceptance, conflicts, review rounds and missed criteria. Keep [Windows device evidence](verification.md) linked to its actual source and artifact. The [Windows release policy](windows-release-policy.md) governs release preflight and authorization.
