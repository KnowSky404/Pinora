# Pinora

[English](README.en.md) · [使用指南](docs/usage.md)

本分支开发 **Pinora Preview**。当前候选为 `0.10.0-alpha.11`，尚未公开发布。[查看本轮变化](docs/windows-changes.md) · [Windows 0.9.0 正式版下载](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) · [正式版手册](https://github.com/KnowSky404/Pinora/wiki) · [正式版校验值](https://github.com/KnowSky404/Pinora/wiki/Windows-090)

用 Pinora 截取一块屏幕，标注要点，或把图片贴在桌面上对照。滚动长图、文字识别和扫码可以在本机完成，图片可导出为 PNG、JPEG 或无损 WebP。远程识别、远程翻译和上传图片都需要主动选择并确认。远程识别会发送识别窗口载入的整张图片，即使你只选了几个词。

> **仍在用 0.9.0？** 用 `Page Up` 回放旧图时，`Ctrl+Q` 可能直接快存当前选区，未框选时会保存整张旧图。先按 `Esc` 退出回放。编辑颜色或导出选项时，按 `Esc` 可能放弃整张标注。请用鼠标回到工具栏，调整效果后不要直接重做。点「应用」会清空重做记录。请在分享前检查实际输出。贴图的「复制原文」包含被遮住的文字。要复制图片，右键选「复制当前画面」或「复制可见区域」。

## 第一次截图

1. 从开始菜单打开 **Pinora Preview**，双击通知区域的预览版图标进入设置。安装完成时勾选「打开 Pinora 预览版」也能直接进入设置。
2. 在「快捷键」页顶部点「开始截图」，或按默认快捷键 `Ctrl+Shift+9`。设置窗口的可见部分会入镜。要临时隐藏设置并保留草稿，请右键单击预览版托盘图标，选择「区域截图」。拖出选区，松开鼠标后可拖动边角微调。按 `Esc` 取消框选。
3. 按 `C` 复制，`E` 标注，`S` 另存，`P` 贴到桌面，`O` 在本机识别文字。开始标注后，用 `Ctrl+C` 复制或 `Ctrl+S` 另存。处理敏感内容时，用「遮盖」工具拖出纯黑色块。分享前重新检查输出图片。

![框选后，尺寸旁提示 Enter 复制、E 标注，操作栏位于选区下方](docs/images/preview-selection-zh.png)

*预览版的默认框选界面，使用合成图。选区旁的尺寸和按键提示不会写入图片。*

### 同时使用两个版本

两版的设置和默认数据目录各自独立。默认截图键相同，剪贴板贴图键默认关闭。两版同时运行时，全局快捷键可能启动另一版。请先将鼠标停在托盘图标上查看生效的组合。若组合被占用，请双击预览版托盘图标，在「快捷键」页选另一个组合并保存。也可以从托盘截图。关闭设置后应用继续运行，退出请用托盘菜单。

[查看完整使用指南](docs/usage.md)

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
