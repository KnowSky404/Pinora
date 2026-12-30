# 安装与升级

[Pinora 0.9.0](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) 是 Windows 正式版。请在「设置 → 系统 → 系统信息」确认系统为仍在服务期内的 Windows 11 x64（24H2 / 内部版本 26100 起）。本次没有 Windows 10、ARM64、x86 或 macOS 安装包。

## 选一个包

| 下载 | 适合谁 | 使用方式 |
| --- | --- | --- |
| [自包含安装版](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup.exe) | 大多数用户 | 自带运行时，按安装向导操作 |
| [轻量安装版](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-setup-lite.exe) | 已有运行时的用户 | 先确认已装 [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)，再运行安装器 |
| [便携版 ZIP](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/Pinora-0.9.0-windows-x64-portable.zip) | 想直接解压试用的用户 | 自带运行时，完整解压到独立目录，运行 `Pinora.exe` |

便携版与同通道安装版共用当前用户的截图偏好。若需完全隔离的试用环境，请使用单独的 Windows 测试账户。

## 运行前核对文件

应用和两个安装器均未签名，Windows 可能提示发布者未知。在下载目录打开 PowerShell，以下命令会显示推荐安装版的 SHA-256。下载了其他包时请换成对应的文件名。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\Pinora-0.9.0-windows-x64-setup.exe).Hash.ToLowerInvariant()
```

逐位核对 [SHA256SUMS](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0/SHA256SUMS) 中同名文件的摘要，也可查看[正式版校验页](https://github.com/KnowSky404/Pinora/wiki/Windows-090)。不一致时请勿运行。摘要可以核对文件内容，无法验证发布者身份。

## 从旧版本升级

1. 从托盘打开「关于」，查看当前版本。使用 **PRE.13** 或 **RC.14** 时，可点「检查更新」后到 GitHub 下载正式版，也可直接使用本页的下载链接。
2. 选择与原来相同的包型，按上面的步骤核对 **0.9.0** 文件。先保存需要的贴图和编辑结果，再从托盘选「退出 Pinora」。
3. 从 RC.14 升级沿用当前用户的设置目录。使用安装版时，沿用向导选中的原目录，核对「覆盖安装」右侧的版本是 `0.9.0`。自包含安装版改用轻量版前，请先卸载自包含版。便携版请完整解压到新目录。
4. 启动后，在「关于」确认版本。右键单击托盘图标，选「区域截图」，按[第一次截图](https://github.com/KnowSky404/Pinora/wiki/Quick-Start)完成一次标注和保存。

**已安装 Pinora Preview？** 请把 Pinora 正式版装在独立目录。两版目录不能相同、互相嵌套或通过目录联接指向同一位置。两版的设置和凭据分开管理，不会自动复制。旧 Tauri 应用的数据也不会自动迁移。

正式版的「检查更新」只提示更新的 Windows 正式版。点击后才会查询 GitHub，下载和安装由你决定。

## 卸载或回退

先另存重要图片，按[隐私说明](https://github.com/KnowSky404/Pinora/wiki/Privacy)处理暂存、快照和凭据，再退出。从 Windows「已安装的应用」卸载安装版。便携版只需移走自己解压的程序文件。卸载会保留截图偏好和自行保存的文件。

如需回退，请从[历史发行页](https://github.com/KnowSky404/Pinora/releases)选择之前使用的原生 Windows 版本，按该版清单重新校验。若要回到 [RC.14](https://github.com/KnowSky404/Pinora/wiki/Windows-RC14)，请使用该候选版对应的文件和摘要。旧版未必能读取新设置。遇到日历兼容问题时，先切回公历再打开近期图片。
