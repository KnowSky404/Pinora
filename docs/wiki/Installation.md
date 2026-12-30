# 安装与升级

[Pinora 0.9.0-rc.14](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) 是 Windows 预发布版。请在「设置 → 系统 → 系统信息」确认系统为仍在服务期内的 Windows 11 x64（24H2 / 内部版本 26100 起）。本次没有 Windows 10、ARM64、x86 或 macOS 安装包。

## 选一个包

| 下载 | 适合谁 | 使用方式 |
| --- | --- | --- |
| [自包含安装版](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-setup.exe) | 大多数用户 | 自带运行时，按安装向导操作 |
| [轻量安装版](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-setup-lite.exe) | 已有运行时的用户 | 先确认已装 [x64 .NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)，再运行安装器 |
| [便携版 ZIP](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/Pinora-0.9.0-rc.14-windows-x64-portable.zip) | 想直接解压试用的用户 | 自带运行时，完整解压到独立目录，运行 `Pinora.exe` |

便携版与同通道安装版共用当前用户的截图偏好。若需完全隔离的试用环境，请使用单独的 Windows 测试账户。

## 运行前核对文件

应用和两个安装器均未签名，Windows 可能提示发布者未知。在下载目录打开 PowerShell，以下命令会显示推荐安装版的 SHA-256。下载了其他包时请换成对应的文件名。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\Pinora-0.9.0-rc.14-windows-x64-setup.exe).Hash.ToLowerInvariant()
```

逐位核对 [SHA256SUMS](https://github.com/KnowSky404/Pinora/releases/download/windows-v0.9.0-rc.14/SHA256SUMS) 中的同名文件，也可查看[验收记录](https://github.com/KnowSky404/Pinora/wiki/Windows-RC14)。不一致时请勿运行。摘要可以核对文件内容，无法验证发布者身份。

## 从旧版本升级

1. **旧 PRE 版无法自动发现 RC**。从本页手动下载与原来同类型的包。先保存需要的贴图、编辑和截图，再从托盘退出 Pinora。
2. 安装版沿用原目录，确认向导列出的原版本和目标版本。自包含安装版改用轻量版前，请先卸载自包含版。便携版解压到新目录。
3. 若已安装 Pinora Preview，两版安装目录必须独立，不能相同或互相嵌套。两版设置和凭据分开管理。旧 Tauri 应用的数据不会自动迁移。
4. 启动后在托盘找到 Pinora，右键选「区域截图」。[第一次截图](https://github.com/KnowSky404/Pinora/wiki/Quick-Start)会带你完成一次标注和保存。

## 卸载或回退

先另存重要图片，按[隐私说明](https://github.com/KnowSky404/Pinora/wiki/Privacy)处理暂存、快照和凭据，再退出。从 Windows「已安装的应用」卸载安装版。便携版只需移走自己解压的程序文件。卸载会保留截图偏好和自行保存的文件。

如需回退，请从[历史发行页](https://github.com/KnowSky404/Pinora/releases)选择之前使用的原生 Windows 版本，按该版清单重新校验。旧版未必能读取新设置。遇到日历兼容问题时，先切回公历再打开近期图片。
