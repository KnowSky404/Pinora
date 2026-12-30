# Pinora

[English](README.en.md) · [Wiki](https://github.com/KnowSky404/Pinora/wiki) · [使用指南](docs/usage.md)

Pinora 是一款本地优先的 Windows 原生截图工具。你可以调整选区、滚动拼接长图、添加标注，或将图片置顶作为参考。支持本机文字和条码识别，可导出 PNG、JPEG 和无损 WebP。

## 下载 Windows 版

Pinora 0.9.0 支持仍在服务期内的 **Windows 11 x64（24H2 / 内部版本 26100 起）**。从 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 选择对应版本。应用和安装器均未签名，请在运行前核对该版本的 `SHA256SUMS`。

- **自包含安装版** 自带运行时，推荐大多数用户使用。
- **轻量安装版** 需要先安装 [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)。
- **便携版** 自带运行时。完整解压 ZIP 到独立目录，再运行 `Pinora.exe`。

从 PRE.13 或 RC.14 升级时，先保存工作并从托盘退出，再使用同类型安装包。详见[安装与升级](https://github.com/KnowSky404/Pinora/wiki/Installation)。

## 快速使用

1. 启动 Pinora，从托盘选择**区域截图**，或按默认快捷键 `Ctrl+Shift+9`。
2. 拖出选区，拖动边角调整大小。按 `C` 复制、`E` 标注、`S` 保存、`O` 识别文字或 `P` 置顶贴图。按 `Esc` 取消截图。
3. 双击托盘图标打开设置。关闭设置后应用继续运行，可从托盘菜单退出。

## 隐私

截图和处理默认在本机完成。近期图片列表和自动加密暂存默认关闭，也可手动保存本机加密快照。远程 OCR、远程翻译和 MicroBin 上传需要主动选择并确认。远程 OCR 发送识别窗口中的**整张图片**，即使只选中了几个字。远程翻译发送全部待译文字，上传发送预览中的完整 PNG。

## 文档与旧版

- [功能矩阵](docs/migration/matrix.md) · [已知差异](docs/migration/windows-local.md) · [验收记录](docs/verification.md)
- [历史版本与旧 Tauri 安装包](https://github.com/KnowSky404/Pinora/releases) · [旧版数据与恢复](docs/migration/legacy.md)
- [开发与构建](docs/development.md) · [架构与决策](docs/architecture.md) · [路线图](docs/roadmap.md) · [原生迁移基线、审计与验收](docs/migration/baseline.md)
- [Windows 分发契约](docs/distribution.md) · [分支与发布步骤](docs/windows-branches.md) · [版本策略](docs/windows-release-policy.md) · [分线变更记录](docs/windows-changes.md)

许可为 [AGPL-3.0-only](LICENSE)。
