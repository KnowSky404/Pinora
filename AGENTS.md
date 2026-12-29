# Pinora Native

- 当前工作范围为独立 Windows 原生应用。首版支持处于服务期的 Windows 11 x64（24H2 / Build 26100 起）。The separate macOS implementation is scoped by the [macOS capture foundation spec](specs/features/macos-capture-foundation.md); Windows scope and release gates remain unchanged. 旧 Tauri 代码以 [Legacy 基线](docs/migration/legacy.md) 为参考。
- 在独立分支工作。核对 `origin/main`、已有检出和范围。保持提交可审查、可回退。应用标识、安装器和任何后续持久化变更先检查隔离、失败恢复及旧数据处置。
- Assign one lead for scope, integration and delivery. Classify C0–C3 complexity separately from R0–R3 risk. Delegate separable C2/C3 work by default when supported and authorized. Record a sequential fallback and keep all risk gates in force.
- Share one spec revision, base and stable acceptance IDs. For each assignment, record dependencies, worktree, allowed writes and handoff. Give each file one concurrent writer and have the lead review and verify the integrated result. Self-review cannot satisfy an independent review gate. Follow the [coordination guide](docs/development.md#spec-driven-coordination).
- [模块依赖](docs/architecture.md)适用于新增代码。核心代码保持与 WPF、Win32 解耦。捕获、交互与输出分别验证。图像使用物理像素，WPF 视图使用每屏 DIP。耗时操作离开 UI 线程，native 句柄和可取消会话须明确释放。
- 截图和处理默认在本机。不记录图像、凭据、用户路径或私人链接。后续外部服务用显式传输边界和 Windows 安全凭据存储。
- 使用 [global.json](global.json) 中固定 SDK 与 NuGet 锁文件。[CI](.github/workflows/ci.yml) 在 Linux 验证核心及 Windows 交叉编译，在 Windows x64 runner 验证 WPF 与候选包。记录实际测试树、命令、结果和缺失证据。Windows 11 真机交互、兼容性和性能按[验收清单](docs/verification.md)记录。
- 发布、签名及外部交付需要 Owner 授权。候选验证使用固定 [Windows 资产契约](docs/distribution.md)。保留历史 Release/Tag，不从旧标签触发 Native 发布，不覆盖旧资产，不直接改 Scoop 或 Homebrew。
- 对安装、发布门禁、隐私和持久化改动执行独立审查，记录实际 HEAD、覆盖范围、结论和处置。应用与规范、迁移状态、设备验收应随行为变更同步。
- For Windows releases, follow the [local release policy](docs/windows-release-policy.md) and run its SemVer and artifact preflight. Run the draft workflow only from verified main, using the exact current main (RC/GA) or develop (Alpha/Beta) CI artifact per [branch policy](docs/windows-branches.md), real Windows 11 device acceptance and Owner authorization. Keep published versions immutable and review release-gate changes independently.
