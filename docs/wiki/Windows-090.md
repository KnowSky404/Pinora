# Pinora 0.9.0 · Windows x64 校验与验收记录

适用于 `windows-v0.9.0` 的下列构建。应用和两个安装器均未签名。请核对下载文件的完整名称和 SHA-256，不一致时请勿运行。

## 文件校验

| 文件 | SHA-256 |
| --- | --- |
| `Pinora-0.9.0-windows-x64-portable.zip` | `8713f805f9565258d7256b619323d346cd112de6f9e6c5621cdc48414270b7c6` |
| `Pinora-0.9.0-windows-x64-setup-lite.exe` | `51ae38e2a38b2c03dd8b43fa1dd7183a14c61d1cdfb561561a982f404a209fbb` |
| `Pinora-0.9.0-windows-x64-setup.exe` | `4665209886c6d9ab0773c7c727be4fafc678956e7cbf7b91fd5cae4f6f7041bd` |
| `SHA256SUMS` | `f70f7cd7ffc3b80b26552cbb4c715e31954c40f9b596a40f52b6971058d658a5` |

最后一行是清单文件本身的摘要。可以在下载目录中用 PowerShell 计算推荐安装版的校验值。

```powershell
(Get-FileHash -Algorithm SHA256 -LiteralPath .\Pinora-0.9.0-windows-x64-setup.exe).Hash.ToLowerInvariant()
```

## 验收范围

- **Windows 11 设备**。项目负责人在 Windows 11 26H2 真机测试 [RC.14](https://github.com/KnowSky404/Pinora/wiki/Windows-RC14) 后反馈未发现问题。
- **本次发布决定**。2026 年 12 月 30 日，项目负责人明确批准 0.9.0 GA 沿用 RC.14 的设备验收结果，仅适用于下列主线构建和本页列出的文件摘要。0.9.0 新包未另做 Windows 11 真机复验。后续版本仍按原发布流程验收。
- **版本差异**。与已测候选相比，除说明文档外，仅版本源由 `0.9.0-rc.14` 变为 `0.9.0`。便携包的文件列表一致。三个托管组件共 3,940 个方法体，其 IL 字节逐一相同，版本和构建标识随定版更新。
- **Windows Server 2025 自动化**。[Windows 作业](https://github.com/KnowSky404/Pinora/actions/runs/52677099399/job/163021971977)通过 178 项核心测试、400 项 Windows 测试和 40 项脚本测试，验证了两个安装器和便携版的启动。另有[RC.14 升级至 0.9.0](https://github.com/KnowSky404/Pinora/actions/runs/52677847968)、[0.9.0 同版重装](https://github.com/KnowSky404/Pinora/actions/runs/52677852165)的自动化记录，两组各验证 4 种与 Preview 共存的安装及卸载顺序。这些检查不代表在用户设备上逐项实测。

## 构建身份

| 项目 | 记录 |
| --- | --- |
| 主线提交 | [`d8fe5314ec49d894a00a3a04e832b64dae1f43bb`](https://github.com/KnowSky404/Pinora/commit/d8fe5314ec49d894a00a3a04e832b64dae1f43bb) · [PR #314](https://github.com/KnowSky404/Pinora/pull/314) |
| 工作流 | [Windows Native CI · 52677099399 · 第 1 次运行](https://github.com/KnowSky404/Pinora/actions/runs/52677099399/attempts/1) |
| 原始归档 | [完整包 18209974486](https://github.com/KnowSky404/Pinora/actions/runs/52677099399/artifacts/18209974486) · [轻量包 18209824887](https://github.com/KnowSky404/Pinora/actions/runs/52677099399/artifacts/18209824887) |

CI 归档有保留期限。请按版本从 [GitHub Releases](https://github.com/KnowSky404/Pinora/releases) 下载，使用同版清单核对。
