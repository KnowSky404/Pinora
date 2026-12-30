# Pinora 0.9.0-rc.14 · Windows x64 验收记录

2026 年 12 月 30 日，项目负责人反馈已在 **Windows 11 26H2** 真机测试本次 RC，未发现问题，并同意公开预发布。本记录只适用于下列提交和第 1 次构建产物。

## 验收范围

- 实机反馈为总体通过。具体安装包类型、Windows 内部版本号、运行时、显示器配置和逐项操作结果未单独提供。安装、升级、回退以及其他包型均不据此记为逐项通过。
- [Windows 托管作业](https://github.com/KnowSky404/Pinora/actions/runs/52627801256/job/162858291100)在 Windows Server 2025 上通过 178 项核心测试、400 项 Windows 测试和 40 项脚本测试，并检查两种安装器和便携版的启动。另有[跨版本升级](https://github.com/KnowSky404/Pinora/actions/runs/52628661820)和[同版重装](https://github.com/KnowSky404/Pinora/actions/runs/52628665465)的双通道自动化记录。
- 文件摘要来自下列 CI 原包，经独立复算。未采集用户设备上的文件摘要。应用和两个安装器均未签名。

## 构建身份

| 项目 | 记录 |
| --- | --- |
| 主线提交 | [`2805c078b5cc1b75ab8bfcc9cf7d76a220635d96`](https://github.com/KnowSky404/Pinora/commit/2805c078b5cc1b75ab8bfcc9cf7d76a220635d96) |
| 工作流 | [Windows Native CI · 52627801256 · attempt 1](https://github.com/KnowSky404/Pinora/actions/runs/52627801256/attempts/1) |
| 原始归档 | [三包与清单 18190217134](https://github.com/KnowSky404/Pinora/actions/runs/52627801256/artifacts/18190217134) · [轻量包与清单 18188908910](https://github.com/KnowSky404/Pinora/actions/runs/52627801256/artifacts/18188908910) |
| 版本标签 | `windows-v0.9.0-rc.14` |

## 文件校验

| 文件 | SHA-256 |
| --- | --- |
| `Pinora-0.9.0-rc.14-windows-x64-setup.exe` | `c309046575dfba973b985f354a17aa4219bd7f5f41315c45953a7502d2473d5c` |
| `Pinora-0.9.0-rc.14-windows-x64-setup-lite.exe` | `90319e8c28bdfff0c1a64e40fc9eaa2e66d9fcf28d3823cc99ab4da53df65e93` |
| `Pinora-0.9.0-rc.14-windows-x64-portable.zip` | `515078799ce28241e382017464016d98829f1ae00aff2d1ed0fca3c919726755` |
| `SHA256SUMS` 文件本身 | `3d3025244055a25ca70bbe60034bf5afd6ab3bbb95e42d8e42affd7795a5e85c` |

CI 归档有保留期限。安装时请核对文件名和摘要。不同提交、重新构建或其他版本的文件需单独验收。
