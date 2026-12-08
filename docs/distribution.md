# 下载与校验

请从 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 下载同一版本的安装包和 `SHA256SUMS`。预发行版的平台范围以该版本资产为准。

| 平台                | 选择                  | 要求                                                                  |
| ------------------- | --------------------- | --------------------------------------------------------------------- |
| Windows x64         | NSIS 安装包或便携 ZIP | Windows 10 1903 或更新版本，Microsoft Edge WebView2 Evergreen Runtime |
| macOS Apple Silicon | DMG                   | macOS 12.3 或更新版本。系统翻译功能需要 macOS 26 或更新版本           |

便携版需要先安装 [WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。切换安装渠道或更新前，从托盘退出 Pinora。升级与常规卸载保留用户设置，安装器的显式删除选项需另行确认。Scoop 与 Homebrew 接入需在对应渠道完成真实安装验证后才能发布。

在 Linux 运行 `sha256sum -c SHA256SUMS`，在 macOS 运行 `shasum -a 256 -c SHA256SUMS`。在 Windows PowerShell 用 `Get-FileHash -LiteralPath <安装包路径> -Algorithm SHA256` 并与清单核对。发行资产的完整规则由 [分发脚本](../scripts/distribution.py) 和 [发布工作流](../.github/workflows/release.yml) 定义。
