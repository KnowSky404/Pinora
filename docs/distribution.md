# Pinora 分发契约

此契约适用于采用新版构建流程的 [Pinora Release](https://github.com/KnowSky404/Pinora/releases)。旧版附件沿用原来的资产清单。Scoop 和 Homebrew 的接入需要在各自仓库完成，并通过真实安装验证后再公布安装命令。

| 资产                                        | 平台                                                           | 系统依赖                                                                   |
| ------------------------------------------- | -------------------------------------------------------------- | -------------------------------------------------------------------------- |
| `Pinora-<version>-windows-x64-setup.exe`    | Windows x64，Windows 10 1903（build 18362）及以上或 Windows 11 | Windows Graphics Capture、Microsoft Edge WebView2 Evergreen Runtime        |
| `Pinora-<version>-windows-x64-portable.zip` | 同上                                                           | 同上。用户需先安装 WebView2 Runtime                                        |
| `Pinora-<version>-macos-arm64.dmg`          | Apple Silicon，macOS 12.3 及以上                               | 系统 WKWebView、Vision OCR。随包的系统翻译辅助程序仅在 macOS 26 及以上运行 |
| `SHA256SUMS`                                | 所有选中的平台                                                 | 每个二进制资产一行                                                         |

正式标签为 `v<version>`，版本号使用 `MAJOR.MINOR.PATCH`。预发布保留完整后缀，例如 `-pre.N`。标签、`package.json` 和 Rust 包版本一致，macOS Bundle 元数据使用对应的三段数字版本。正式下游包只更新到 GitHub 上同时满足 `draft=false`、`prerelease=false` 和新版完整四件资产的版本。特定预发行可以只构建 Windows。回填或改写历史附件不属于此流程。

下载模板中的 `VERSION` 为已发布的准确版本号，不含 `v`。

```text
https://github.com/KnowSky404/Pinora/releases/download/vVERSION/Pinora-VERSION-windows-x64-setup.exe
https://github.com/KnowSky404/Pinora/releases/download/vVERSION/Pinora-VERSION-windows-x64-portable.zip
https://github.com/KnowSky404/Pinora/releases/download/vVERSION/Pinora-VERSION-macos-arm64.dmg
https://github.com/KnowSky404/Pinora/releases/download/vVERSION/SHA256SUMS
```

`SHA256SUMS` 为 ASCII 文本，使用 LF。每行依次是 64 位小写十六进制 SHA-256、两个空格和完整文件名。清单覆盖该版本全部分发二进制，GitHub Release API 的 `asset.digest` 同时覆盖二进制和清单。下载全部资产并在同一目录验证。

```sh
sha256sum -c SHA256SUMS      # Linux
shasum -a 256 -c SHA256SUMS # macOS
```

```powershell
# PowerShell，在已下载的资产目录运行
Get-Content -LiteralPath SHA256SUMS | ForEach-Object {
    if ($_ -notmatch '^([0-9a-f]{64})  (Pinora-[0-9A-Za-z.-]+\.(exe|zip|dmg))$') {
        throw "Invalid checksum entry: $_"
    }
    $hash, $file = $Matches[1], $Matches[2]
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ine $hash) {
        throw "Checksum mismatch: $file"
    }
}
```

## Windows 与 Scoop

Portable ZIP 根目录结构如下。

```text
pinora.exe
COPYRIGHT
LICENSE
licenses/LICENSE-tauri-nsis
licenses/image-webp-MIT.txt
licenses/rxing-APACHE-2.0.txt
licenses/xcap-APACHE-2.0.txt
```

界面、图标和 OCR 测试样图已嵌入主程序。当前 Windows bundle 没有外部 sidecar。Tauri 的 Windows 构建静态链接 Visual C++ Runtime，截图、剪贴板和系统 OCR 使用 Windows API。系统 OCR 需要合适的 Windows OCR 语言组件。ZIP 直接打包同一次 NSIS 构建使用的主程序和 Tauri 配置中的资源。便携版运行不需要管理员权限，也不执行 NSIS 的 WebView2 引导安装、卸载注册、菜单快捷方式或 AppUserModelID 安装步骤。

便携版启动前用 WebView2 加载器检查可用版本，并在无法获取版本时显示原生错误和安装地址。请通过微软页面选择 **Evergreen Runtime**，按当前用户安装或由管理员统一部署。完成后重新打开 Pinora。窗口可用性仍受系统策略和 WebView2 本身状态影响。 [Microsoft WebView2 下载](https://developer.microsoft.com/microsoft-edge/webview2/)

设置和快捷键保存在 `%APPDATA%\com.knowsky404.pinora`，默认近期图片位于其 `recent` 子目录，日志和 WebView2 数据位于 `%LOCALAPPDATA%\com.knowsky404.pinora`。远程 OCR 模型索引保存在用户设置目录，服务密钥及图床配置继续使用 Windows 凭据管理器。升级或普通卸载保留这些数据，NSIS 原有的显式删除数据选项仍可用。旧标识目录 `uk.knowsky.pinora` 的迁移沿用既有规则。自定义图片目录按原设置保留。独立解压运行的 ZIP 也使用这些用户目录。

应用在 HKCU 的 `Software\Microsoft\Windows\CurrentVersion\Run` 中登记登录启动。NSIS 使用 `Pinora`，Scoop 使用 `Pinora.Scoop`。Scoop 的命令为 `"<Scoop 根目录>\apps\pinora\current\pinora.exe" --launch-at-login`。应用验证 `current` 是目录重解析点且指向当前运行版本，保留命令中的链接路径。Windows 的 Run 命令限制为 260 个 UTF-16 代码单元。使用 `NO_JUNCTION`、从非活动版本启动或直接解压到任意目录时，应用内开机启动不可用。更换安装根目录前先在旧安装中关闭开机启动。

### Scoop Manifest 字段

以下字段由下游从已发布的稳定版本填充。表中的模板和规则用于集成，未填充的字段不构成可发布 Manifest。

| 字段                      | 值或规则                                                                                     |
| ------------------------- | -------------------------------------------------------------------------------------------- |
| manifest 文件名           | `pinora.json`                                                                                |
| `version`                 | 通过稳定发布筛选的三段数字版本                                                               |
| `description`             | Local screenshot, annotation, pinning and OCR tool                                           |
| `homepage`                | `https://github.com/KnowSky404/Pinora`                                                       |
| `license`                 | `AGPL-3.0-only`                                                                              |
| `architecture.64bit.url`  | Windows Portable ZIP 下载模板                                                                |
| `architecture.64bit.hash` | 清单中对应 ZIP 的 SHA-256，与 Release Asset Digest 核对                                      |
| `shortcuts`               | `[["pinora.exe", "Pinora (Scoop)"]]`                                                         |
| `bin`                     | 可选 `"pinora.exe"`，提供命令行 shim                                                         |
| `persist`、`extract_dir`  | 省略                                                                                         |
| `notes`                   | 提示 Evergreen Runtime，更新或卸载前从托盘退出                                               |
| `checkver` / `autoupdate` | 先验证稳定发布和完整资产，再更新版本、ZIP URL 和哈希                                         |
| 安装钩子                  | 由 Scoop 创建 `current` 和快捷方式。不开启自动登录登记，不迁移或删除用户数据                 |
| `post_uninstall`          | 仅在明确执行卸载时清理同一路径的 Scoop 启动项。下面的参考钩子需在下游按支持的 Scoop 版本验证 |

Scoop 更新也会调用 `post_uninstall`。参考钩子使用 Scoop 当前调度脚本的 `$subCommand` 与卸载流程中的 `$appDir` 区分动作。它在删除版本目录后按命令文本确认归属，因此不需要已拆除的 junction。Scoop 脚本变量及真实卸载行为仍需验证。若支持的 Scoop 版本无法可靠提供动作参数，可先要求用户在应用内关闭该项。 [Scoop 调度入口](https://github.com/ScoopInstaller/Scoop/blob/master/bin/scoop.ps1) · [卸载](https://github.com/ScoopInstaller/Scoop/blob/master/libexec/scoop-uninstall.ps1) · [更新](https://github.com/ScoopInstaller/Scoop/blob/master/libexec/scoop-update.ps1)

```powershell
if ($subCommand -eq 'uninstall' -and $appDir) {
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $approved = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run'
    $exe = [IO.Path]::GetFullPath((Join-Path $appDir 'current\pinora.exe'))
    $command = '"{0}" --launch-at-login' -f $exe
    $name = 'Pinora.Scoop'
    if ((Get-ItemPropertyValue -LiteralPath $run -Name $name -ErrorAction SilentlyContinue) -ieq $command) {
        Remove-ItemProperty -LiteralPath $run -Name $name -ErrorAction Stop
        if (Get-ItemProperty -LiteralPath $approved -Name $name -ErrorAction SilentlyContinue) {
            Remove-ItemProperty -LiteralPath $approved -Name $name -ErrorAction Stop
        }
    }
}
```

### Windows 渠道切换

NSIS 与 Scoop 共用应用标识、用户配置、系统凭据和每登录会话的单实例锁。已经运行的进程持有全局快捷键和托盘，新快捷方式可能唤醒该进程。包管理器按安装路径寻找正在运行的进程，更新前请确认 Pinora 已从托盘退出。使用一个渠道负责升级和开机启动，可减少版本混淆。Scoop 的快捷方式用不同名称避免覆盖 NSIS 快捷方式。

迁移时先在原渠道关闭开机启动，从托盘退出，卸载原渠道并保留用户数据，安装目标渠道，打开确认快捷键、近期图片和 OCR 配置，再按需开启开机启动。使用旧版 NSIS 时，尤其应先关掉原启动项。若旧路径已失效，由用户先核对注册表命令的完整路径和渠道归属，再手动移除该条目。

## macOS 与 Homebrew

DMG 根目录的 `Pinora.app` 安装到 `/Applications/Pinora.app`。根目录的 `Applications` 链接指向 `/Applications`。Bundle ID 是 `com.knowsky404.pinora`，`CFBundleShortVersionString` 和 `CFBundleVersion` 为三段数字版本。CI 验证 Bundle 元数据以及 ARM64 主程序的 Mach-O 最低版本。Apple Translation 随包辅助程序也为 ARM64，系统版本达到 26 时才由应用调用。

首次截图时按系统提示为 Pinora 授予屏幕录制权限，必要时关闭并重启应用。全局快捷键由系统注册，遇到冲突时更改按键。OCR 在系统 Vision 上运行。升级时保留 Bundle ID 和安装路径能减少权限变更引起的重复授权，TCC 仍依据系统和代码身份判断。应用使用当前用户的 `~/Library/LaunchAgents/com.knowsky404.pinora.plist` 管理登录启动，后台打开时带 `--launch-at-login`。用户数据在 `~/Library/Application Support/com.knowsky404.pinora`，凭据在钥匙串，WebKit 数据由系统管理。

当前发行没有 Developer ID 签名和 Apple 公证。构建工具或系统使用的临时签名不能提供 Developer ID 身份。浏览器或包管理器下载带 quarantine 的应用后，Gatekeeper 可能阻止启动。请通过保留系统默认安全设置的下载、安装和第一次启动验证实际结果。下游应等待可接受且经过验证的安装体验后再上线，未来正式签名和公证需获授权并使用受保护的发布凭据。 [Apple 的 Gatekeeper 说明](https://support.apple.com/102445)

### Homebrew Cask 字段

| 字段            | 值或规则                                                                                                               |
| --------------- | ---------------------------------------------------------------------------------------------------------------------- |
| token           | `pinora`                                                                                                               |
| `version`       | 通过稳定发布筛选的三段数字版本                                                                                         |
| `sha256`        | 清单中 DMG 的 SHA-256，与 Release Asset Digest 核对                                                                    |
| `url`           | macOS ARM64 下载模板。插入实际版本                                                                                     |
| `name` / `desc` | `Pinora` / Local screenshot, annotation, pinning and OCR tool                                                          |
| `homepage`      | `https://github.com/KnowSky404/Pinora`                                                                                 |
| `depends_on`    | 分别声明 `depends_on arch: :arm64` 和 `depends_on macos: :monterey`。精确下限见下方                                    |
| `app`           | `"Pinora.app"`                                                                                                         |
| `uninstall`     | `quit: "com.knowsky404.pinora"`，保留用户数据。移除前在应用内关闭开机启动                                              |
| `zap`           | 仅经用户明确清理时使用。按已验证的路径移除本应用设置及专属缓存。自定义图片目录、钥匙串、TCC 权限和旧标识数据需另行处理 |
| `livecheck`     | 仅稳定 Release，更新前验证完整资产清单和哈希                                                                           |

Homebrew 建议在 `depends_on macos:` 声明系统大版本。Pinora 的 12.3 小版本下限仍由 Bundle 声明和 Launch Services 执行。如果目标 Homebrew 支持 12.0–12.2，可在 Cask 中增加安装前检查。下列片段需随 Cask 通过 `brew audit --cask` 和边界验收。Homebrew 自身的系统支持范围独立于 Pinora。 [Homebrew Cask Cookbook](https://docs.brew.sh/Cask-Cookbook#depends_on-macos)

```ruby
preflight do
  raise "Pinora requires macOS 12.3 or newer" if MacOS.version < MacOSVersion.new("12.3")
end
```

Pinora 当前没有应用内自动更新。通过 Homebrew 安装后由 Homebrew 负责升级。切换至 Cask 前，关闭登录启动、退出 Pinora、移除原来的 `Pinora.app`，保留用户配置，再安装 Cask。对普通 `uninstall` 和显式 `zap` 分别验收，避免把手动安装和 Cask 同时放在相同的目标路径。

## 验收与回退

| 证据               | 内容                                                                                                                                                                     |
| ------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| 本地自动测试       | `python3 -B scripts/test_distribution.py` 验证 ZIP 白名单和字节一致性、模拟 DMG 元数据、资产集、清单、草稿恢复、摘要、来源与已发布保护                                   |
| Windows 原生 CI    | NSIS 完整性和主程序比对、解压 Portable 启动窗口和 WebView2、隔离注册表与真实 junction 测试                                                                               |
| macOS 原生 CI      | 只读验证并挂载 DMG、核对 Bundle、签入的许可资源、主程序及翻译辅助程序架构和部署版本                                                                                      |
| Windows 设备待验收 | 非管理员启动；缺失/修复 WebView2；截图、标注、贴图、系统 OCR；Scoop 安装/升级/卸载，含空格根目录、登录后台启动、同渠道升级续用、跨渠道配置与凭据保留、卸载清理归属       |
| macOS 设备待验收   | Apple Silicon 12.3 和当前系统；下载后的 Gatekeeper、安装至 `/Applications`、截图授权与重启、快捷键、标注、贴图、Vision OCR、登录启动、升级和权限保留、普通卸载与显式清理 |
| Hosted CI 待验收   | 对应集成版本的 Windows 和 macOS 包构建、真实 GitHub Draft 资产与摘要回读、人工发布前验证                                                                                 |

本地测试使用合成文件和模拟 GitHub API。包验证通过仍需单独记录实际设备结果。若候选包验证失败，保留既有已发布资产，停止下游更新。修复后从已集成源码构建新候选，并重做受影响验证。失败草稿只允许同一来源、同一构建补齐缺件，已有上传资产的摘要不符时停止交付并保留证据。若安装失败，可退出并卸载新渠道，保留用户目录，再使用已验证的历史安装包；切回前核对旧版本对当前数据格式的兼容情况。
