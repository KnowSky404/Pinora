# Pinora

本分支用于开发 **Pinora Preview**，与主线分开安装和更新。主线用户请前往 [Windows 0.9.0 正式版](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) 下载，参见[使用手册](https://github.com/KnowSky404/Pinora/wiki)和[校验值](https://github.com/KnowSky404/Pinora/wiki/Windows-090)。

Pinora 是一款本地优先的桌面截图、图像标注和置顶贴图工具。项目正在重构为独立的 Windows 原生应用。当前 Windows 候选支持区域截图、调整选区、滚动拼接、图像标注、PNG／JPEG／无损 WebP 导出、贴图、历史快照、本地 OCR 和条码识别。远程识别、翻译与图床需主动选择并确认。

从托盘选择「Capture region」或按 `Ctrl+Shift+9`，拖出区域，再选择 Copy、Edit、Save、OCR 或 Pin。按 Esc 取消，从托盘可退出。参见[使用指南](docs/usage.md)。

| 首版支持 | 工具链 | 候选包 |
| --- | --- | --- |
| Windows 11 x64，24H2 / Build 26100 起，处于服务期 | .NET 10 SDK 与 WPF，Windows SDK API 目标 10.0.26100.0 | 自包含安装器与 ZIP，或使用系统 .NET 10 Desktop Runtime（x64）的轻量安装器 |

[功能矩阵](docs/migration/matrix.md)和[已知差异](docs/migration/windows-local.md)列出兼容边界。当前候选和设备验证见[验收记录](docs/verification.md)。已发布的 Tauri 版本可在 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 获取，历史数据和恢复说明见 [Legacy 基线](docs/migration/legacy.md)。

- [开发与构建](docs/development.md)
- [架构与决策](docs/architecture.md)
- [路线图](docs/roadmap.md)
- [原生迁移基线、审计与验收](docs/migration/baseline.md)
- [Windows 分发契约](docs/distribution.md)
- [English README](README.en.md)

许可为 [AGPL-3.0-only](LICENSE)。

## Windows 开发与发布

[分支选择与发布步骤](docs/windows-branches.md) · [版本策略](docs/windows-release-policy.md) · [分线变更记录](docs/windows-changes.md) · [路线图](docs/roadmap.md)
