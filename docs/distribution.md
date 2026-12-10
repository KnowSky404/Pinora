# Windows 原生分发契约

正式支持处于服务期的 **Windows 11 x64，24H2 / Build 26100 起**。安装器最小系统版本、SDK API 编译目标和当前候选面向 Build 26100，产品支持依据见 [ADR](decisions/0001-windows-native.md)。Windows 10、ARM64、x86 和 Windows Server 尚未列入正式支持。现有 CI 使用 Windows Server 2025 x64 验证构建和自动化。

## 每个版本需要的资产

- `Pinora-{version}-windows-x64-setup.exe`
- `Pinora-{version}-windows-x64-portable.zip`
- `SHA256SUMS`

Setup 和 ZIP 取同一份 `dotnet publish` 输出、同一源提交和版本。发布 RID 为 `win-x64`，附带 .NET 10 和 Windows Desktop 运行时（当前补丁 10.0.16）及微软许可证通知，每个包包含完整多文件应用。原生安装器使用固定版本 Inno Setup 7.1.1 x64。源码及运行时通知在包内。默认不启用单文件、AOT 或裁剪。整个链路不包含其他平台包或外部分发门禁。

ZIP 解压后运行 `Pinora.exe`。Phase 0 无持久设置，也无需写入解压目录。后续持久设置默认使用隔离的 `%LOCALAPPDATA%\Pinora Native`，完全便携设置需另外定义。安装器按用户安装到 `%LOCALAPPDATA%\Programs\Pinora Native`，独立于 Tauri ID 与目录。升级前终止托盘进程。卸载删除已登记的安装文件与快捷方式。用户显式保存的截图和旧 Tauri 目录不在卸载范围。

构建时核对 EXE 版本、Setup 版本、x64 PE、必需桌面运行时、Win-x64 依赖描述、版本/源提交元数据、ZIP CRC 和 publish 文件哈希。Windows CI 安装并逐文件比较 payload，再测试安装版与 ZIP 的进程启动、退出及卸载。独立校验时执行 `python3 scripts/distribution.py verify <候选目录> --commit <完整SHA>`。下载包可用 `sha256sum -c SHA256SUMS` 或 Windows `Get-FileHash -Algorithm SHA256` 对照清单。

## 从候选到正式 Release

1. CI 为指定源提交生成候选，并上传通过自动验证的资产。
2. 在干净的 Windows 11 x64 设备验收同一候选，记录设备、提交、版本、SHA-256 和结果。
3. Owner 批准后，从 `main` 手动运行 [草稿工作流](../.github/workflows/release.yml)，输入该提交的成功 CI run 和设备验收链接。应为 `windows-native-release` 配置需要 Owner 审批的 GitHub environment。工作流绑定当前 main 的提交和 run attempt，复验三件 Windows 资产并生成 `windows-v{version}` 未发布草稿。
4. Owner 在 GitHub 中核对草稿源提交、设备证据、校验清单及签名状态，再手动发布。正式签名与更新政策在 Phase 5 完成。

历史 Tauri Release、标签、Scoop bucket 和 Homebrew tap 保留原渠道。Scoop 适配在 Windows 原生正式发布与实装后另做。Homebrew 由未来 macOS Native 单独设计。
