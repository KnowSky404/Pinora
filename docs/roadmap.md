# Pinora 路线图

## Windows 0.10 · Preview 开发线

独立的 [develop 路线图](https://github.com/KnowSky404/Pinora/blob/develop/docs/roadmap.md)跟踪多屏与交互工作。0.9.0 定版时该线为 [0.10.0-alpha.10](https://github.com/KnowSky404/Pinora/tree/9afdac76c48e877563e69110e500fd0e4e9d36aa)，独立构建、验收和发布。

## Windows 0.9.1 · 维护候选

RC.6 修复[输入框返回与遮盖保护 EF1–EF5](../specs/features/windows-field-escape.md)。在导出参数和绘图颜色输入框按 Esc，先回到画布，避免误放弃遮盖。保留以下维护补丁。

RC.5 修复[先松修饰键时的输出和删除 O1–O6](../specs/features/windows-command-key-release.md)问题，保留此前的兼容修复。RC.4 修复[历史图片回放按键 H1–H4](../specs/features/windows-history-replay-keys.md)误触发快存、复制或贴图的问题，包含 RC.3 的[重做丢弃标注修改 H1–H4](../specs/features/windows-annotation-redo.md)、RC.2 的[色卡与贴图方向保护 L1–L4](../specs/features/windows-pin-card-protection.md)和 RC.1 的[标注焦点修复 A1–A4](../specs/features/windows-annotation-delete.md)。新包的 Windows 11 交互、安装、升级与回退待验。0.9.0 仍是公开正式版。

## Windows 0.9.0 · 正式版

[Windows 0.9.0](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) 是原生 Windows 线首个正式版。它沿用 RC.14 的功能和数据格式。见[安装与升级](wiki/Installation.md)、[变更记录](windows-changes.md)和[构建与验证](wiki/Windows-090.md)。

维护线后续兼容修复使用新的补丁版本。后续设备测试和签名工作按[设备清单](verification.md)和[发布规则](windows-release-policy.md)跟进。

### 功能基线 · 0.9.0-rc.14

[下载与发行说明](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) · [Windows 11 26H2 真机反馈与构建记录](wiki/Windows-RC14.md)

以 [Beta 集成提交 91430ca](https://github.com/KnowSky404/Pinora/commit/91430cab04feeea7ea0eac36b01c312126fd7956) 为功能基线。[Beta 工作清单](windows-beta.md)保留为历史记录。RC 阶段冻结功能，仅处理阻断发布的问题及必要的兼容性修复。

- RC14 修复[部分区域日历下无法重开近期图片](../specs/features/windows-recent-calendar.md)。合法旧版时间不应阻止筛选和打开列表。
- RC13 修复[远程样图测试清空识别结果](../specs/features/windows-retain-ocr-result.md)。确认样图测试、连接失败或取消不应要求重新发送原图。
- RC12 修复[贴图 F2 复制旧颜色](../specs/features/windows-current-pin-color.md)。GIF 换帧、反色和指针离开后不得继续复制上次取样。
- RC11 修复[置顶贴图遮挡截图交付窗口](../specs/features/windows-visible-capture-dialogs.md)。长图编辑、另存和失败恢复期间必须能看到并操作窗口。
- RC10 修复[最大化贴图隐藏后无法还原](../specs/features/windows-maximized-pins.md)。恢复贴图不得中断选区交付或抢走输入焦点。
- RC9 修复[另存或导出静默覆盖同名文件](../specs/features/windows-save-target.md)。选择新路径后若有其他写入，保留其内容，未经明确确认不替换。
- RC8 修复[导出输入误删折线顶点](../specs/features/windows-export-field-focus.md)。编辑导出参数时退格不得误删草稿，回车不得提前提交折线。
- RC7 修复 [MicroBin 附件起点误判](../specs/features/windows-microbin-prefix.md)。不得把文件中间的 PNG 字节标识当成文件头并复制链接。
- RC6 修复[贴图编辑复制意外留存](../specs/features/windows-pin-copy-retention.md)。在贴图中复制标注结果，不得新增近期图片、挤掉星标图或写入自动暂存。
- RC5 修复[滑块焦点误触输出](../specs/features/windows-annotation-focus.md)。调节线宽和马赛克强度时，Enter 不得把尚未处理完的截图复制到剪贴板或提前结束贴图标注。
- RC4 修复[加密文件清理误报](../specs/features/windows-archive-cleanup.md)。关闭或迁移暂存时，无法确认旧文件已删除就提示用户检查原位置。手动快照和分组沿用各自的失败提示。
- RC3 修复[滚动截图首帧归属](../specs/features/windows-frozen-scroll-target.md)。窗口在冻结期间或开始滚动前被替换，应停止并提示重新截图。
- RC2 修复与 Preview 共存时的安装目录检查。保持现有功能、安装身份和数据格式。验证 Beta、RC1 原地升级与回退，复查两版的安装顺序和卸载。

## 阶段规划

| 阶段 | 交付重点及完成依据 |
| --- | --- |
| 0 · Windows Native 底座 | Tauri 审计、基线、ADR、Windows 11 x64 项目、托盘至区域截图与三项输出、自动测试、候选和性能设施。记录真机待测 |
| 1 · 基础截图 | 首先收敛 DPI/跨屏正确性和首帧延迟。验证 WGC/Direct3D 与窗口捕获。补足调整选区、窗口和 UIA、放大镜、取色、延时、历史区域及自定义热键 |
| 2 · 贴图 | 导入与剪贴板、缩放旋转翻转、透明度、穿透、颜色/文字、GIF、分组、栈序及恢复。验证多窗口资源 |
| 3 · 标注 | 数据模型、渲染、矩形椭圆线条箭头画笔文字、马赛克/模糊、样式、撤销重做、导出与合成。提取旧基线回归样例 |
| 4 · 扩展功能 | 滚动拼接、本地与远程 OCR、二维码/条码、翻译、图床、近期图片、输出格式/样式与设置，明确数据及网络边界 |
| 5 · 发行 | Windows 11 x64 设备覆盖、性能和稳定性阈值、签名/升级/安装验收、正式 GitHub Release，随后 Scoop |
| 6 · macOS Native | Windows 稳定后，独立规划 Swift、AppKit/SwiftUI、ScreenCaptureKit/Vision 和单独发布 |

具体行为、优先级与迁移取舍见[功能矩阵](migration/matrix.md)。
