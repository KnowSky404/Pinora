# Windows 原生分发契约

正式支持处于服务期的 **Windows 11 x64，24H2 / Build 26100 起**。安装器最小系统版本、SDK API 编译目标和当前版本面向 Build 26100，产品支持依据见 [ADR](decisions/0001-windows-native.md)。Windows 10、ARM64、x86 和 Windows Server 尚未列入正式支持。现有 CI 使用 Windows Server 2025 x64 验证构建和自动化。

[Windows 0.9.0 正式版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0)提供自包含安装版、轻量安装版、便携版和校验清单。请核对[正式版四项 SHA-256 与构建记录](wiki/Windows-090.md)。[RC.14 原始记录](wiki/Windows-RC14.md)仅适用于候选版。两版使用相同的安装身份，详见[安装与升级](wiki/Installation.md)。

## 每个版本需要的资产

- `Pinora-{version}-windows-x64-setup.exe`（自包含安装器）
- `Pinora-{version}-windows-x64-setup-lite.exe`（轻量安装器）
- `Pinora-{version}-windows-x64-portable.zip`（自包含便携包）
- `SHA256SUMS`

两个安装器与便携包使用同一源提交、版本和 `win-x64` RID。自包含 Setup 和 ZIP 取同一份 `dotnet publish` 输出，附带 .NET 10 和 Windows Desktop 运行时（当前补丁 10.0.16）及微软许可证通知。轻量 Setup 使用 framework-dependent 输出，共享系统已安装的 **x64 .NET 10 Desktop Runtime（10.0.x）**。缺少运行时会提示用户安装运行时或选用自包含版。[Microsoft .NET 10 下载](https://dotnet.microsoft.com/download/dotnet/10.0)

原生安装器使用固定版本 Inno Setup 7.1.1 x64。应用许可与所分发组件的许可通知随包附带。默认不启用单文件、AOT 或裁剪。整个链路不包含其他平台包或外部分发门禁。

ZIP 解压后运行 `Pinora.exe`。用户保存的截图偏好位于 `%LOCALAPPDATA%\Pinora Native\capture.json`。安装版和 ZIP 共用该文件，卸载后保留。应用显示名为 Pinora，NuGet PackageId、应用清单、运行进程和开始菜单快捷方式的应用标识为 `com.knowsky404.pinora`。新装默认使用 `%LOCALAPPDATA%\Programs\com.knowsky404.pinora`。两种安装器共用既有 Inno AppId，沿用原安装路径和同一卸载记录。不要改写旧数据目录、凭据目标、加密用途或自启动所有权。与旧 Tauri 安装互相隔离。

RC2 要求 Pinora 与 Pinora Preview 的安装目录彼此独立。两者不可相同、互为父子目录或通过目录联接指向同一路径。即使预览版程序缺失，也保留其登记目录。安装前无法核对预览版位置时，先检查原有安装或修复登记。已有嵌套请先备份，退出两版，从 Windows 已安装应用卸载旧 RC 后再处理 Preview，勿直接删除目录。

两种安装器在确认页读取当前用户的同一 AppId 卸载记录。无记录时显示新装，同版时说明覆盖，其他版本显示原版本和目标版本，缺少原版本时提示未知。安装写入完成后释放启动保护，完成页可选以原用户身份运行 `Pinora.exe --open-settings`，默认不勾选。静默安装、失败或取消不执行此操作。普通启动仍只进入托盘。

交互升级检测到本会话中的旧应用时，根据通知窗口定位进程，打开句柄后核对已登记安装目录的可执行文件路径。默认拒绝强制结束。确认后通过该句柄结束并等待退出，再检查实例锁。静默安装、无法核验的进程、不同目录升级和运行中卸载均不会强制关闭应用。新版在安装写入期间阻止重新启动。升级成功后仅移除指向本次安装的旧开始菜单链接。从自包含版换到轻量版时，先卸载自包含版以清理已捆绑的运行时。卸载删除已登记的安装文件与快捷方式。用户显式保存的截图和旧 Tauri 目录不在卸载范围。

构建时核对 EXE 版本、Setup 版本、x64 PE、必需桌面运行时、Win-x64 依赖描述、版本/源提交元数据、ZIP CRC 和 publish 文件哈希。Windows CI 分别安装并逐文件比较两种安装包的 payload，验证轻量版依赖共享运行时、从自包含版直接覆盖安装会被拦截，以及两种安装版和 ZIP 都能启动与退出。两种安装版均测试卸载。独立校验时执行 `python3 scripts/distribution.py verify <候选目录> --commit <完整SHA>`。下载包可用 `sha256sum -c SHA256SUMS` 或 Windows `Get-FileHash -Algorithm SHA256` 对照清单。

## 安装升级回归

在干净的 Windows 测试环境完成候选构建后，使用 `./scripts/test-windows-candidate.ps1 -Native9Directory <旧安装包目录>`。目录放置来自 [native.9](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.8.0-native.9) 的两种原名 EXE。另可单独运行 `-Native7Directory` 或 `-Native8Directory` 验证更早版本。三个参数互斥，省略时检查全新安装。

脚本按版本和类型比对固定 SHA-256 后启动旧安装器。覆盖安装前创建无关测试文件，覆盖后检查内容并临时移出安装目录，严格比对发布文件后再放回，卸载后再次核对内容。整个过程只在本次测试的临时目录内创建和移动该文件。已有安装注册项时拒绝执行。启动烟测不读取用户偏好，仍需在隔离设备验证用户设置和历史数据。

## 双线安装与卸载回归

由仓库 Owner 在 Actions 选择 [Windows channel coexistence (DEV)](../.github/workflows/windows-channels.yml)，手动选择最新 main。此工作流不会创建发布或修改仓库。仅使用一次性 Windows 托管 runner，不要在开发机运行安装脚本。

1. 分别找到 main、develop 当前 SHA 下成功的 Windows Native CI 完整包。核对运行、attempt、来源和资产后，独立计算每个包内 `SHA256SUMS` 文件自身的 SHA-256，例如 `(Get-FileHash ./SHA256SUMS -Algorithm SHA256).Hash.ToLowerInvariant()`。不要使用 ZIP 的摘要或某个安装器的摘要。
2. 在 main、develop 两个字段中分别输入 `运行编号:64位小写摘要`。不填旧版时测试两线同版重装。要做跨版本升级，同时填写 previous_main 和 previous_develop，各选同线更早版本的已合入 push 包，格式相同。只在工作流定义与固定运行时一致时比较。
3. 查看[四项检查](windows-branches.md)的日志，记录各自版本、SHA、运行、attempt、归档和摘要。若准备期间分支推进或构建重跑，核对最新产物后重新执行。四组安装顺序都通过后，继续按[设备清单](verification.md)复查实际 Windows 11 共存、数据、托盘与卸载。

## 从候选到正式 Release

版本策略与本地预检见 [Windows release policy](windows-release-policy.md)。其中也记录了当前候选与门禁迁移的顺序。

1. CI 为指定源提交生成候选，并上传通过自动验证的资产。
2. 在干净的 Windows 11 x64 设备验收同一候选，记录设备、提交、版本、SHA-256 和结果。
3. Owner 批准后，从 `main` 手动运行 [草稿工作流](../.github/workflows/release.yml)，输入该提交的成功 CI run、验收时的 candidate_attempt、设备验收链接与验收记录中的 SHA256SUMS 文件摘要，并确认该候选已通过真机验收。应为 `windows-native-release` 配置需要 Owner 审批的 GitHub environment。选择 candidate_branch（main 对应 RC/GA，develop 对应 Alpha/Beta）。工作流绑定该分支最新提交和 run attempt，按[双线规则](windows-branches.md)复验完整资产与摘要并生成未发布草稿。
4. Owner 在 GitHub 中核对草稿源提交、设备证据、校验清单及签名状态，再手动发布。正式签名与更新政策在 Phase 5 完成。

历史 Tauri Release、标签、Scoop bucket 和 Homebrew tap 保留原渠道。Scoop 适配在 Windows 原生正式发布与实装后另做。Homebrew 由未来 macOS Native 单独设计。
