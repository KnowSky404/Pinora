# 原生迁移基线 · 2026-12-12

本页保留 M0 的源码及证据快照。Owner 已接受 #105 为 M1，当前配置、OCR 和验证状态见[Windows 本地工作流](windows-local.md)。

保持 **Native First、Windows First**。Windows 使用 C#、.NET 10、WPF，平台能力通过 Win32／WinRT 接入。当前捕获使用 Win32 GDI，WGC 和 WinRT OCR 是后续候选接口。macOS 在 Windows 稳定后以 Swift、AppKit／SwiftUI 独立推进。沿用既有 [ADR](../decisions/0001-windows-native.md) 和 [阶段路线图](../roadmap.md)。

## Git 快照与回退点

| 引用 | 完整 SHA | 用途 |
| --- | --- | --- |
| `origin/main`、远端默认分支和唯一合并基点 | [`1df2a5407d04df4bd9cc209a084ea61541417d9f`](https://github.com/KnowSky404/Pinora/tree/1df2a5407d04df4bd9cc209a084ea61541417d9f) | Tauri 只读源码和回归用例 |
| `origin/next/native` | [`16c7c03ded2c0f42a2d6667705a37cb4241b16ec`](https://github.com/KnowSky404/Pinora/tree/16c7c03ded2c0f42a2d6667705a37cb4241b16ec) | 本次 PR 基线及原生源码回退点 |
| `v0.7.0` | [`0a1fa1e26a906bbaa807ba4a636a52c062309422`](https://github.com/KnowSky404/Pinora/releases/tag/v0.7.0) | 旧版稳定二进制回退 |
| `v0.7.1-pre.2` | [`9367eb666beda8b1178bf0f749bf320a334a3bf0`](https://github.com/KnowSky404/Pinora/releases/tag/v0.7.1-pre.2) | 旧版 Windows NSIS 预发布对照 |

开始时 `/workspace/Pinora` 只有一个工作树，位于干净的 `next/native`，HEAD 与远端一致。以该 HEAD 创建 `docs/native-migration-baseline`。比较结果为 `main` 独有 0 个提交、`next/native` 独有 8 个提交，271 个文件变化（+3,285/−102,101 行）。两棵树分别跟踪 217 和 73 个文件。旧 `src`、`src-tauri` 与 `crates` 已由既有提交 [`d6b5061`](https://github.com/KnowSky404/Pinora/commit/d6b50610467bbd698b50bf2bc6c69c377405ef93) 从 Native 工作树移除，仍可在 Tauri 基线完整检出。本 PR 仅更新文档。 [分支比较](https://github.com/KnowSky404/Pinora/compare/1df2a5407d04df4bd9cc209a084ea61541417d9f...16c7c03ded2c0f42a2d6667705a37cb4241b16ec)

## 版本与实际实现

| 范围 | 源码和打包版本 | 实际实现 |
| --- | --- | --- |
| Legacy | npm／Cargo 应用 `0.7.1-pre.2`，Tauri bundle 基础版本 `0.7.1`。Bun 1.4.3、Rust 1.93.0、React 19.3.1、Tauri Rust 2.12.5、JS API／CLI 2.12.4 | React 窗口经 IPC 连接 Rust，`crates/pinora-core` 提供裁剪合成、标注、配置和图像算法。Windows 使用 WGC／D3D 与 xcap 路径，NSIS 当前用户安装，依赖 WebView2。旧支持线为 Windows 10 1903+，或 macOS 12.3+ Apple Silicon |
| Native | `0.8.0-native.2`，SDK 10.0.405，自包含运行时 10.0.16，Inno Setup 7.1.1，`win-x64`，API 目标 `net10.0-windows10.0.26100.0` | Windows 11 x64 24H2／Build 26100 起。WPF 托盘、单实例、固定热键、每屏遮罩、物理像素裁剪、剪贴板、PNG、基础置顶贴图。Core 与 WPF/Win32 分离。捕获走 GDI DIB，该 M0 快照尚无持久设置和 OCR |

逐项契约及验收见[功能矩阵](matrix.md)，源码入口见 [Legacy 审计](audit.md)和 [Native 截图规格](../../specs/features/region-capture.md)。

旧设置以 `com.knowsky404.pinora` 为标识，已有从 `uk.knowsky.pinora` 迁移的逻辑。`settings.json`、`annotation-preferences.json`、`recent/index.json`、日志、登录启动和外部服务各有独立契约。远程 OCR 的 `ocr-profiles.json` 与系统凭据服务 `com.knowsky404.pinora.ocr` 分开。旧 Windows 本地 OCR 使用 `Windows.Media.Ocr`，按用户语言创建识别器，受系统语言包和最大边长约束，返回文本及像素边界。macOS 用 Vision。远端调用必须保留明确选择、图片传输和结果归属的边界。新版持久化与凭据策略确认前，继续隔离安装及数据目录。 [旧配置与 OCR 源码](https://github.com/KnowSky404/Pinora/tree/1df2a5407d04df4bd9cc209a084ea61541417d9f/src-tauri/src)

## CI、候选与渠道

- 旧 `main` 的 `Desktop packages` 监听 `v*` 标签，手动发布流程从 `main` 校验标签归属、构建 run、草稿及资产。旧 `scripts/distribution.py` 规划 Windows NSIS／便携与 Apple Silicon DMG、处理历史命名和版本例外。稳定 `v0.7.0` 公开提供 Setup、ZIP、DMG、`SHA256SUMS`。`v0.7.1-pre.1` 同样有三类包，`v0.7.1-pre.2` 仅有 Setup 和校验清单。 [历史发布](https://github.com/KnowSky404/Pinora/releases)
- Native PR CI 在 Ubuntu 24.04 运行锁定恢复、交叉编译、Core 测试和 Python 资产契约测试，在 Windows Server 2025 x64 运行 Windows 测试、打包及启动／卸载烟测。新版脚本要求三种 Windows 资产和 `SHA256SUMS`，复验 x64 PE、ZIP、版本、运行时、源提交和文件校验；构建与烟测还对照安装内容。完整候选保留 30 天。轻量下载的清单仍覆盖全套资产，独立下载时只对照其中 Lite 对应行。 [Native 分发契约](../distribution.md)
- Native 草稿当前要求来自 `main` 的成功 Native CI run、同源 SHA、设备验收链接和批准。当前 `main` 仍是 Tauri，因此 `next/native` 只具备候选流。将来启动 Native 正式发布需 Owner 单独决定分支和审批门禁。 [Native 草稿工作流](../../.github/workflows/release.yml)
- Scoop 实际清单在 `KnowSky404/scoop-bucket` 的 `bucket/pinora.json`，锁定旧 `0.6.4` 的 Windows x64 便携 ZIP。清单 SHA-256 `033ce90dbbb121af21be92c494e935f696d453525db7d9bf5d867695008df717` 与 GitHub 资产摘要一致。它依赖 `pinora.exe`、WebView2 和 `Pinora.Scoop` 登录项定向清理。Native 上线前单独验证包名、哈希、系统支持、升级、卸载和旧数据并存。 [Scoop 清单](https://github.com/KnowSky404/scoop-bucket/blob/c0d5c620ba766ef91755f5f60c4dd30e469f8f72/bucket/pinora.json) · [v0.6.4 资产](https://github.com/KnowSky404/Pinora/releases/tag/v0.6.4)
- `KnowSky404/homebrew-tap` 核对的提交只有 LICENSE 和 README，Pinora Cask 尚未出现在该清单树。已发旧 macOS DMG 继续走 GitHub Releases；未来 Cask 需要独立验证 arm64 DMG、校验和、Bundle ID、系统版本和卸载契约。 [Homebrew tap 快照](https://github.com/KnowSky404/homebrew-tap/tree/6ad3ce18beebab54c5ae3e5065f372ec86be4f1b)

## 验证与性能样本

| 树与环境 | 实际结果 |
| --- | --- |
| Legacy `1df2a54`，Linux 独立归档目录 | Python `unittest discover -s scripts -p 'test_*.py'` 共 13 项通过，`bash scripts/test-pr-check-scope.sh` 通过。Bun、Rust、旧版桌面与安装器本次未验证 |
| Native `16c7c03` 的相同应用和脚本树，Debian 13 x64 | 使用 10.0.405 锁定恢复和 Release 全量交叉编译通过，0 告警、0 错误。Core 7 项、Python 分发 11 项通过。初次恢复遇到 NuGet 缓存初始化错误，使用工作区已有缓存和独立临时目录后通过 |
| Native `16c7c03`，GitHub Actions | Linux 与 Windows x64 两个 job 成功，远端步骤记录 Windows 测试、候选构建、安装／启动／卸载烟测通过。完整候选归档 128,897,179 B，Lite 归档 2,042,704 B。归档下载端点返回 403，未能独立复验单包字节和 SHA-256。P0 后续已取得 PR #104 构建的另一份完整候选，并逐包复验。 [基线 CI run 48506302903](https://github.com/KnowSky404/Pinora/actions/runs/48506302903) · [PR 候选验收记录](../verification.md#pr-104-windows-候选校验) |
| Windows 11 实机 | 本环境为 Linux。混合 DPI、真实窗口及 GPU、端到端交互／性能、干净 Windows 11 安装和实际回退未验证 |

在上述 Linux Release 全量重建后运行 `dotnet run --project apps/windows/benchmarks/Pinora.Benchmarks -c Release --no-build`。环境为 Xeon Platinum 8573C，5 个可见逻辑 CPU，调度配额 4 核，.NET 10.0.16。每场景预热 5 次、采样 40 次。数据来自固定种子的 BGRA 缓冲区，计时范围仅为 `FrameCrop.Compose`。云机采样存在抖动，p95 仅记录本轮结果。

| 场景 | 中位数 | p95 | 托管分配／次 |
| --- | ---: | ---: | ---: |
| 1920 × 1080 | 5.71 ms | 32.16 ms | 8,295,806 B |
| 双 3840 × 2160，含负原点 | 19.57 ms | 183.11 ms | 66,355,372 B |

Windows 同机对照使用合成 RGB 方块，记录版本、源 SHA、包 SHA-256、Windows build、GPU/驱动、显示器布局与缩放。每个显示场景采 10 次冷／热启动和至少 30 次截图，报告中位数和 p95。比较触发到遮罩、固定选区输出、空闲 CPU/工作集/私有字节和多贴图关闭后 GDI/USER 句柄趋势。用外部计时统一旧版与新版的端点，使用 ETW 分解新版内部阶段。当前无 Windows 性能门限。 [采样规范](../performance.md)

## 优先级与 M1 进入条件

此处 P0/P1/P2 是迁移执行优先级，详细矩阵保留原阶段顺序。

| 优先级 | 交付 |
| --- | --- |
| P0 · M1 前 | 固定 Git/版本/候选证据及回退点。验证现有区域截图路径、跨屏坐标、复制／存盘／贴图、取消、资源回收及候选安装。记录同机端到端性能和旧版对照 |
| P1 · M1 基础截图 | 收敛 DPI 和首帧。基于数据评估 GDI/WGC、窗口定位与 UIA。补充选区编辑、放大取色、预设、延时、历史区域和热键设置，按现有矩阵逐项验收 |
| P2 · M1 后 | 保留后续覆盖范围，包括贴图导入及管理、动图、标注、滚动、离线／远程 OCR、条码、翻译、图床、近期存储、发行渠道和独立 macOS 实现。按现有阶段排序 |

M1 指路线图 Phase 1 的实施起点，P0 完成需同时满足以下条件。

1. 固定 `next/native` 源 SHA、版本、成功 CI run 和完整候选三项资产的 SHA-256。以该候选通过 Windows 11 x64 最低支持线的干净设备／VM 安装、解压启动、退出、卸载与旧版回退。轻量安装器分别覆盖缺少和已有 x64 .NET 10 Desktop Runtime。
2. 在有真实混合 DPI 多屏的 Windows 11 x64 设备上，记录 [Phase 0 验收](../verification.md) 中的热键冲突、跨屏及负坐标、取消清理、同源输出像素、贴图排除及恢复。影响主流程的数据或行为回归须解决。
3. 按[性能基准](../performance.md)记录首帧、输出、反复捕获和空闲恢复。以相同设备和采样口径比较 `v0.7.0`。保存样本、条件和原始摘要；根据实测设定门限。
4. 确认 M1 的功能范围、旧数据处置边界与兼容承诺。将延期项留在矩阵并记录依赖。当前真机验收和 Windows 端到端性能均未验证，M1 进入条件尚未齐备。

待确认的 Owner 决策包括旧版是否继续接收修复及维护期限、是否创建额外归档标签、GDI 与 WGC 的切换条件、旧配置是否提供显式导入、WinRT OCR 的语言覆盖及凭据重新授权、Windows 正式签名和更新策略、Native 发布来源与渠道切换时点。现有 Native Windows 支持范围沿用 ADR。
