# Windows 设备验收

M1 后新增选区调整、标注、导出、设置与 OCR 的[缺陷及现场清单](migration/windows-local.md)。下文保留历史候选记录。

## Phase 0 验收

本轮仅在 Debian 13 x64 复验候选资产。Windows 11 x64 真机验收逐项待执行。使用下方已核对的同一候选，记录测试日期、Windows edition／版本／build、CPU 架构、GPU 与驱动版本、显示器分辨率／刷新率／布局／缩放、HDR、运行时准备状态，以及每项结果和证据链接。每条记录绑定源 SHA、版本和实际使用的资产 SHA-256。

| 真机案例 | 通过条件 | PR #104 候选真机状态 |
| --- | --- | --- |
| 干净 Windows 11 x64（最低 24H2 / Build 26100） | 未预装 .NET Desktop Runtime 时，安装与解压 ZIP 均可启动。两者 tray 可见，退出后无进程，安装器卸载管理文件和快捷方式。旧 Tauri 和已保存图片仍可用 | 未验证 |
| 轻量安装器 | 在没有 x64 .NET 10 Desktop Runtime 的系统上提示依赖并停止。在装有 10.0.x 的设备上可安装、启动与卸载。从自包含版切换时先卸载旧版，清理已捆绑的运行时 | 未验证 |
| 双实例与热键 | 同会话仅一个 Pinora Native。占用 Ctrl+Shift+9 时托盘可发起。退出释放快捷键。高频触发仅有一套遮罩 | 未验证 |
| 捕获与取消 | 现代浏览器、普通桌面程序、普通视频与全屏应用捕获。Esc/右键/显示变化后无悬挂窗。单像素、全屏及反向框选准确 | 未验证 |
| 混合 DPI、多屏 | 100%/150%/200% 用例，屏放主屏左侧或上方，跨屏与空洞裁剪准确，无视觉位移 | 未验证 |
| 色彩与输出 | 用合成 RGB 方块比对 PNG 和剪贴板的尺寸、角落像素和通道。剪贴板占用和保存目录不可写时能够恢复 | 未验证 |
| 自身窗口与贴图 | 置顶、拖动、关闭，多贴图在截图中不出现并能恢复。不同 DPI 显示器之间移动，重复触发无残留窗口 | 未验证 |
| 资源与性能 | 使用[性能规范](performance.md)记录启动、响应、资源、连续截图和多贴图恢复。受保护内容、HDR、旋转和显示器切换分别记录 | 未验证 |
| 安装及回退 | 核对签名状态、SHA-256、独立安装目录、更新时退出。卸载不影响无关文件。用旧 Release 回退并检查原设置与已保存图像 | 未验证 |

## 原生骨架的 Windows 11 x64 复核

M0 后的骨架沿用上述九项设备清单。PR #104 的哈希属于历史候选。新构建需另记 run、实际检出 SHA 和包摘要。当前 Windows 11 x64 真机结果均为**未验证**。

1. 在普通权限的 24H2 设备上从托盘与物理键盘分别触发截图，重复触发只显示一组遮罩。预占热键后启动，确认托盘状态、截图与退出，释放后重启可用。
2. 副屏置于左侧或上方，分别用 100%／150%／200% 缩放。跨屏正反拖选，检查逐屏边缘、终点屏工具栏、单像素、空洞填黑和输出尺寸。对照合成色块核对通道。
3. 在拖选和等待输出选择时分别按 Esc、右键、切换缩放或拔插副屏。检查窗口释放、贴图恢复、重新截图和 UI 响应。高负载下按[性能规范](performance.md)采集首帧与资源曲线。

## PR #104 Windows 候选校验

2026-12-12 核对 PR #104 的通过记录。CI run `48919444241` 第 1 次尝试，PR head 为 `f74c20ea455488f1aa6ffa16a458f31169374b11`，Windows job 实际检出并构建 GitHub 生成的 PR 合并测试提交 `0fd7cdb51a11a3ee449266dcd718b5e47b580b02`。候选版本为 `0.8.0-native.2`，RID 为 `win-x64`，自包含运行时为 `10.0.16`。 [CI run](https://github.com/KnowSky404/Pinora/actions/runs/48919444241) · [Windows job](https://github.com/KnowSky404/Pinora/actions/runs/48919444241/job/150454671813)

完整归档 `pinora-windows-x64-1`（artifact ID `16592847677`，128,902,561 字节）已下载。归档 SHA-256 `e3f318f4a85ec6cdafd89e102b05cc9a98ee1e6acd6ca0ae59ff129167294a2f` 与 GitHub 记录一致。解包后以 `sha256sum --strict --check SHA256SUMS` 复验三个包，均通过。清单自身摘要也已记录，完整归档摘要覆盖清单字节。 [完整候选归档](https://github.com/KnowSky404/Pinora/actions/runs/48919444241/artifacts/16592847677)

| 文件 | 字节 | SHA-256 | 校验结果 |
| --- | ---: | --- | --- |
| `Pinora-0.8.0-native.2-windows-x64-portable.zip` | 73,846,292 | `8093e5c0d28d8726db01fec24a103943bc220c171c345fbad11f63624f999ce2` | 通过 |
| `Pinora-0.8.0-native.2-windows-x64-setup-lite.exe` | 2,961,728 | `4ad4a547136ffd7d75cfe9dd50e23f0221c8e9affb08bdb3f9e39bb7a2446f35` | 通过 |
| `Pinora-0.8.0-native.2-windows-x64-setup.exe` | 54,312,152 | `14194f27eafa79bdcf63af435f2307f63503181f6eccaa6d25e7d9deda67b547` | 通过 |
| `SHA256SUMS` | 338 | `a85bebced0323c0ba32a8df81875eecda8f6c1830ef748112ae6114e80294ffd` | 已记录 |

对同一解包目录执行分发契约验证，检查通过。便携包内记录的源 SHA、版本、RID 与运行时均匹配，同时检查了资产集合、Windows x64 PE、便携 ZIP CRC 和负载要求。

```sh
python3 scripts/distribution.py verify "$candidate_dir" --commit 0fd7cdb51a11a3ee449266dcd718b5e47b580b02
```

Windows runner 的两种安装器及便携版自动烟测已通过。页面顶部的真机项目仍待执行，安装回退与端到端性能也未验证。候选哈希复验已完成，P0 继续等待设备证据，M1 和发布门禁维持关闭。

## 验证记录

- Tauri 基线的 13 项 Python 测试与 scope shell 测试通过。
- Linux Debian 13 x64 锁定恢复与 Release 交叉编译通过，0 警告、0 错误。Core 测试 7 项通过，Windows 资产契约测试 9 项通过。WPF 和分发工作流分别通过源码编译、PowerShell 语法检查及 actionlint。
- 原生 Windows runner 验证范围为编译、WPF 编码/文件测试、打包和自动化启动/卸载。真机清单保留为发布前证据。

### Linux 核心性能

环境为 Debian 13 x64、Xeon Platinum 8573C（5 vCPU）、.NET Runtime 10.0.16 Release。每组 40 次采样。此处仅测量从已冻结的托管缓冲区裁剪，Windows 桌面延迟、GPU 路径和资源增长见真机清单。

| 场景 | 中位 | p95 | 托管分配 |
| --- | ---: | ---: | ---: |
| 1920 × 1080 | 4.30 ms | 17.50 ms | 8,294,828 B/次 |
| 两屏 3840 × 2160 合成 | 19.96 ms | 73.04 ms | 66,355,396 B/次 |

### 精确选区与取色（Windows 11 未验证）

在负原点与混合 DPI 桌面测试 Size 的五种比例、溢出、空洞、跨屏移动及 Esc 还原。循环 13 个裁剪后切换显示布局，检查区域失效。用纯色格图核对六种格式、屏幕边缘中心像素和剪贴板被占后的重试。代码回退点为 #106 合并提交 `6c2bd8b`。
