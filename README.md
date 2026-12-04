# Pinora

**简体中文** · [English](README.en.md)

Pinora 是面向 Windows 和 macOS 的本地截图工具，支持区域截图、标注、置顶贴图和离线文字识别。

## 下载

已发布的安装包见 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases)。平台和预览状态以各版本说明为准。

新版发布流程为 Windows x64 提供 NSIS 安装包和免安装 ZIP，为 Apple Silicon 提供 macOS DMG，并附带 SHA-256 校验清单。Scoop 和 Homebrew 接入计划、系统依赖及校验方法见[分发契约](docs/distribution.md)。

## 截图与隐私

默认使用系统本地 OCR。选用远程 OCR 或点击「上传到图床」时，Pinora 会把当前图片发送到你配置的服务。将远程 OCR 设为默认后，常用的识别操作也会发送图片。「测试模型」发送内置样图。MicroBin 上传结果可以通过生成的链接访问，数据保留由服务端决定。

反馈问题时，请用合成图片复现，并从截图和日志中移除账户、凭据和私人链接。

## 文档

- [使用与问题反馈](docs/specs/capture-user-flow.md)
- [开发与构建](docs/development.md)
- [功能与规格](docs/specs/README.md)

## 许可证

Pinora 自有源码采用 [AGPL-3.0-only](LICENSE)。第三方组件的许可说明见 [COPYRIGHT](COPYRIGHT)。
