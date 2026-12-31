# Pinora

[English](README.en.md) · [Wiki](https://github.com/KnowSky404/Pinora/wiki) · [使用指南](docs/usage.md)

Pinora 是一款本地优先的 Windows 原生截图工具。你可以调整选区、滚动拼接长图、添加标注，或将图片置顶作为参考。支持本机文字和条码识别，可导出 PNG、JPEG 和无损 WebP。

> [!IMPORTANT]
> **使用 0.9.0 分享图片前，请先检查输出。** [0.9.1 的修复](docs/windows-changes.md)尚未发布，仍待设备验收。
>
> - **标注**　用「遮盖」挡住敏感内容。在颜色或导出输入框里按 `Esc` 可能放弃整张图的标注。请用鼠标选择工具，在本机粘贴或重新打开成品，确认遮盖仍在。
> - **贴图**　「复制原文」包含被遮住的文字。右键单击贴图，选择「复制当前画面」或「复制可见区域」。也可以关闭菜单后在贴图上按 `Ctrl+C`，先松开 `C`。
> - **回放**　`Ctrl+Q` 可能直接保存整张旧图。要离开历史回放，请按 `Esc`。

## 下载 Windows 版

[Pinora 0.9.0 正式版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) 支持仍在服务期内的 **Windows 11 x64**，最低为 24H2（内部版本 26100）。

| 选择 | 下载 | 运行要求 |
| --- | --- | --- |
| 自包含安装版（推荐） | [Pinora-0.9.0-windows-x64-setup.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup.exe) | 自带运行时 |
| 轻量安装版 | [Pinora-0.9.0-windows-x64-setup-lite.exe](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup-lite.exe) | 需先安装 [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |
| 自包含便携版 | [Pinora-0.9.0-windows-x64-portable.zip](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-portable.zip) | 自带运行时，完整解压后运行 `Pinora.exe` |

**安装器和应用未签名**，Windows 可能提示发布者未知。运行前，请在下载目录用 PowerShell 核对 [SHA256SUMS](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/SHA256SUMS) 中的同名文件摘要。不一致时请勿运行。以下命令以推荐安装版为例。

```powershell
Get-FileHash -Algorithm SHA256 .\Pinora-0.9.0-windows-x64-setup.exe
```

## 升级

- 从 `0.8.0-pre.13` 或 `0.9.0-rc.14` 升级，可从托盘打开「关于」，点击「检查更新」，或直接使用上方链接。更新需手动下载安装。升级到 0.9.0 后，检查更新只显示后续正式版。
- 保存工作并从托盘退出。安装版用同类型安装包覆盖原目录。自包含安装版改用轻量版前，请先卸载自包含版。详见[安装与升级](https://github.com/KnowSky404/Pinora/wiki/Installation)。
- 便携版解压到新目录，与安装版共用截图偏好。若同时安装 Pinora Preview，请使用独立且互不嵌套的安装目录。

## 快速使用

1. 启动 Pinora，从托盘选择**区域截图**，或按默认快捷键 `Ctrl+Shift+9`。
2. 拖出选区，拖动边角调整大小。按 `C` 复制、`E` 标注、`S` 保存、`O` 识别文字或 `P` 置顶贴图。按 `Esc` 取消截图。
3. 双击托盘图标打开设置。关闭设置后应用继续运行，可从托盘菜单退出。

## 隐私

截图和处理默认在本机完成。近期图片列表和自动加密暂存默认关闭，可手动保存本机加密快照。远程服务需要主动选择并确认。远程 OCR 会发送**整张图片**，即使只选中了几个字。远程翻译发送全部待译文字，MicroBin 上传预览中的完整 PNG。

## 文档与旧版

- [功能矩阵](docs/migration/matrix.md) · [已知差异](docs/migration/windows-local.md) · [验收记录](docs/verification.md)
- [历史版本与旧 Tauri 安装包](https://github.com/KnowSky404/Pinora/releases) · [旧版数据与恢复](docs/migration/legacy.md)
- [开发与构建](docs/development.md) · [架构与决策](docs/architecture.md) · [路线图](docs/roadmap.md) · [原生迁移基线、审计与验收](docs/migration/baseline.md)
- [Windows 分发契约](docs/distribution.md) · [分支与发布步骤](docs/windows-branches.md) · [版本策略](docs/windows-release-policy.md) · [分线变更记录](docs/windows-changes.md)

许可为 [AGPL-3.0-only](LICENSE)。
