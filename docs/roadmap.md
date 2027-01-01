# Pinora 路线图

## Windows 0.10.0-alpha.11 · 待验收

本次聚合上一候选后的开发批次。优先验证一张图从开始截图、标注、取消再试到整理和识别的完整过程。主线六批维护修复均已单独同步。保留两个安装身份和既有数据格式。

[分线变更和集成证据](windows-changes.md) · [Windows 设备验收](verification.md) · [使用指南](usage.md)

## Windows 0.10 · 多屏与交互

- Alpha.11 [首次截图与入镜范围 S1–S4](../specs/features/windows-first-capture.md) 让用户在首次点击前看清设置是否入镜、延时和取消方法。
- Alpha.11 [主按钮的键盘焦点 F1–F4](../specs/features/windows-primary-focus.md) 区分当前焦点和默认操作，保障按钮按下时仍看得清文字。
- Alpha.11 [设置中的版本标识 D1–D4](../specs/features/windows-settings-edition.md) 从设置页识别当前安装的版本，区分本机应用与检查更新的范围。
- Alpha.11 [快捷键注册失败时的定位 H1–H4](../specs/features/windows-shortcut-registration.md) 保存时把焦点返回实际未注册的动作，保留草稿和原绑定。
- Alpha.11 [托盘命令可用性 U1–U4](../specs/features/windows-tray-availability.md) 在操作冲突发生前说明原因，按实际状态保留区域截图、恢复和退出。
- Alpha.11 [回放来源提示 R1–R4](../specs/features/windows-replay-origin.md) 在回放中从标注返回或清除快照时，逐屏说明当前来源和 F5 刷新方法。
- Alpha.11 [选区尺寸与操作提示 G1–G4](../specs/features/windows-selection-guidance.md) 在悬停窗口和框选完成时说明下一步操作，提示跟随 Enter 设置和焦点。
- Alpha.11 [贴图处理状态与输出 B1–B4](../specs/features/windows-pin-busy-title.md) 让复制和反色期间的窗口名称反映实际忙状态，保留失败重试和关闭取消。
- Alpha.11 [操作栏快捷键 S1–S4](../specs/features/windows-toolbar-shortcuts.md) 在菜单右侧和辅助功能中说明框选、编辑与贴图原位标注的固定操作键。
- Alpha.11 同步 [RC.2 色卡与贴图方向保护 L1–L4](../specs/features/windows-pin-card-protection.md)，额外验证整图缩略、继续编辑和完整输出。

- Alpha.10 同步 [RC10 的最大化贴图恢复](../specs/features/windows-maximized-pins.md)，检查工具栏主动聚焦和被动显示。

- Alpha.9 [键盘放置文字和编号 A1–A4](../specs/features/windows-keyboard-labels.md)补齐 B21 的无鼠标输入，按当前屏的可见图像定位。
- Alpha.9 [键盘轮选 V1–V4](../specs/features/windows-keyboard-label-selection.md)支持选回重叠的文字和编号，并保护遮盖下的内容。
- Alpha.9 支持用 [Tab 往返画布与工具栏 J1–J4](../specs/features/windows-annotation-tab.md)，覆盖贴图和跨屏截图。
- Alpha.9 的[缩略图恢复 P1–P4](../specs/features/windows-thumbnail-placement.md)保留移动后的位置与原尺寸。覆盖多次缩略、位置锁定、最大化和缩略内容的输出范围。
- Alpha.9 [整图缩略 T1–T4](../specs/features/windows-whole-thumbnail.md)复用完整显示图。局部仍只输出选区，保留显式恢复。
- Alpha.9 同步 [RC3 滚动截图窗口校验](../specs/features/windows-frozen-scroll-target.md)。用普通窗口和分层贴图核对两条渠道的相互遮挡。
- Alpha.9 限制[跨屏裁剪 D1–D3](../specs/features/windows-display-crop.md)的临时内存。逐字节核对重叠与空洞，测量双 4K 合成画面的分配和首次读回时延。混合缩放与热插拔留作设备验收。
- Alpha.9 同步 [RC4 本地加密文件清理](../specs/features/windows-archive-cleanup.md)。同目录、同标识下也只处理本渠道暂存。
- Alpha.9 同步 [RC6 的贴图复制保护](../specs/features/windows-pin-copy-retention.md)。贴图原位标注复制不影响近期图片及自动暂存。
- Alpha.9 同步 [RC5 的标注输入保护](../specs/features/windows-annotation-focus.md)，避免调节控件时提前完成输出。
- Alpha.9 约束[滚动方向与容量 R1–R4](../specs/features/windows-scroll-limits.md)，自动首步拒绝反向移动，达到上限后保留已确认的长图。
- Alpha.9 [暂停长图恢复 K1–K4](../specs/features/windows-scroll-recovery.md)在显示布局改变后保留已拼接的预览，停止后续采样。

## Windows 0.10 · 截图入口、编辑与输出

- Alpha.11 [按住 F2 时的取色与重试 FC1–FC6](../specs/features/windows-color-key-release.md) 保持取色、切换放大镜、重选和图库改名的单次触发，忙后可重试。
- Alpha.11 同步 [RC.6 输入框返回与遮盖保护 EF1–EF5](../specs/features/windows-field-escape.md)，保留预览版的画布焦点处理和导出摘要，补齐长按与明确复制后的像素检查。
- Alpha.11 [历史回放的键盘提示 K1–K4](../specs/features/windows-replay-accessibility.md) 覆盖 11 个图标的键盘聚焦、辅助信息和已知冲突。
- Alpha.11 [最近图片空状态与存储提示 V1–V4](../specs/features/windows-recent-empty-state.md) 用双语空状态说明如何看到下一张图片，区分关闭窗口和停用记录，优先提示自动暂存异常。
- Alpha.11 [自动暂存警示与清理确认 Q1–Q4](../specs/features/windows-cache-warning.md) 让已选图片旁的暂存警示持续可见，清理前说明写入挂起或旧文件残留的风险。
- Alpha.11 同步 [RC.5 先松修饰键时的输出和删除 O1–O6](../specs/features/windows-command-key-release.md)，检查跨窗口长按、贴图原文和图库移除。
- Alpha.11 [从最近图片连续识别文字 O1–O4](../specs/features/windows-recent-ocr-return.md) 关闭本机识别后继续查看同一图库，保留筛选、名称草稿和预览位置。
- Alpha.11 同步 [RC.4 历史图片回放按键 H1–H4](../specs/features/windows-history-replay-keys.md)，复查意外组合、长按、聚焦按钮和历史局部输出。
- Alpha.11 [加星和改名后的图库选择 R1–R4](../specs/features/windows-recent-metadata-selection.md) 支持一边整理图片一边加星、改名或继续多选，避免误操作其他图片。
- Alpha.11 [标注时的全局快捷键冲突 A1–A5](../specs/features/windows-editor-shortcut-conflicts.md) 标注按钮、菜单、选择提示和取消另存的状态栏按同一规则显示可用按键。
- Alpha.11 [另存取消后的提示 C1–C4](../specs/features/windows-save-cancel-hint.md) 取消文件选择后说明原图仍可编辑，提示可用的复制与保存操作。
- Alpha.11 [绘图颜色输入框的 Esc 键 P1–P4](../specs/features/windows-ink-escape.md) 在绘图色值输入框按 Esc 后回到原画布，保留遮盖、输入和折线。
- Alpha.11 [导出输入框的 Esc 键 E1–E4](../specs/features/windows-export-escape.md) 在导出输入框按 Esc 时保留已有遮盖、折线和输入，回到画布后可继续编辑。
- Alpha.11 同步 [RC.3 重做与待应用标注 H1–H4](../specs/features/windows-annotation-redo.md)，保留正在编辑的草稿和效果确认，复查多屏轮选与长按输出。
- Alpha.11 [折线换工具与输出按键 P1–P4、B1](../specs/features/windows-annotation-keys.md) 在切换工具时保留有效折线，避免长按连续复制或保存。
- Alpha.11 同步 [主线标注焦点修复 A1–A4](../specs/features/windows-annotation-delete.md)，复查属性编辑、删除、撤销及输出像素。
- Alpha.11 [截图与标注快捷键 K1–K4](../specs/features/windows-capture-guide.md) 从设置页说明框选与标注两阶段的常用按键和生效偏好。
- Alpha.11 [最近图片排序与选择 G1–G4](../specs/features/windows-recent-selection.md) 支持在单选、多选或空选时调整排列顺序，保留预览位置和未保存的名称。

- Alpha.10 同步 [RC14 的日期兼容 D1–D3](../specs/features/windows-recent-calendar.md)，核对不同系统日历下的近期图片搜索。
- Alpha.10 [无损 WebP 分段编码 W1–W3](../specs/features/windows-webp-strips.md)限制临时像素分配，对比旧编码字节和独立解码结果。
- Alpha.10 按[贴图变换 T1–T3](../specs/features/windows-pin-transform-tiles.md)限制旋转、镜像与过滤的中间分配。
- Alpha.10 在[直接贴图失败时保留原图 F1–F4](../specs/features/windows-pin-output-recovery.md)，满额后仍可改用其他输出。
- Alpha.10 [近期图片顺序与替换 H1–H4](../specs/features/windows-recent-replacement.md)核对完整会话影响，保持已有存储格式。
- Alpha.10 同步 [RC9 的同名文件保护](../specs/features/windows-save-target.md)，确认覆盖时保留编辑器打开时的格式和 JPEG 质量。

- Alpha.10 同步 [RC8 导出输入修复](../specs/features/windows-export-field-focus.md)，复核跨屏标注和工具栏导航。
- Alpha.8 从[体验候选 B26](windows-beta.md)中选取导出尺寸与格式提示。按[验收项 E1–E3](../specs/features/windows-export-summary.md)核对透明白板、带边距的截图、三种编码格式与超限提示。保留直接复制的原有操作。
- Alpha.10 同步 [RC12 贴图取色 C1–C3](../specs/features/windows-current-pin-color.md)，复核整图缩略、按键逐帧与视口外复制。
- Alpha.8 的[GIF 静态副本 G1–G4](../specs/features/windows-gif-frame-copy.md)对应 B25。逐帧选择后可直接新建静态贴图，保留播放窗口。原窗口转换要明确确认。
- Alpha.8 在字体控件和标注设置里明确[字体记忆范围 B24](windows-beta.md)。保留现有按工具记忆的字号和本次编辑的字体。
- Alpha.8 的[首次使用 B23](windows-beta.md)通过托盘悬停提示实际截图入口，启动时合并报告冲突。重试恢复后更新菜单和提示。首次独立完成复制的成功率待试用。

## Windows 0.10 · 远程服务与代理

- Alpha.11 [远程翻译原文检查 I1–I4](../specs/features/windows-translation-input.md) 在进入确认前指出不可发送的原文，保留独立测试样例的能力。
- Alpha.11 [本机翻译重试 T1–T4](../specs/features/windows-translation-retry.md) 保留上次译文和选段，参数变更时清除旧结果。

- Alpha.10 同步 [RC13 的样图测试 S1–S3](../specs/features/windows-retain-ocr-result.md)，在测试 OCR 模型时保留有效识别结果，不将截图和已有文字放入样例请求。
- Alpha.10 在 [MicroBin 复查 Q1–Q4](../specs/features/windows-receipt-controls.md) 中保留取消后的回执，并在复查前允许修改自动复制选择。
- Alpha.9 同步 [RC7 的附件起点校验](../specs/features/windows-microbin-prefix.md)，通过 SOCKS5 与 HTTPS 代理分别复查错误范围，保持一次图片提交。
按[方案和验收矩阵](windows-remote-services.md)分批交付。仅 develop 引入新功能，main 维护 0.9 正式版。

- Alpha.2 统一远程识别、翻译和分享配置，支持默认连接与分服务覆盖，验证代理故障和本机翻译隔离。
- Alpha.3 开发验证覆盖无服务凭据 HEAD、固定翻译样例、分阶段错误提示和按需脱敏日志。真机验收单独记录。
- Alpha.4 为手动检查 GitHub 更新增加独立连接策略。保持默认系统网络，复用远程服务的代理与失败保护。
- Alpha.5 支持无认证 SOCKS5，验证代理端解析目标域名、隧道内证书检查和失败不直连。
- Alpha.6 为 HTTPS 代理增加可选 Basic 认证。按代理与账户隔离密码，验证代理与目标服务两层 TLS。
- Alpha.7 为远程 OCR 和翻译分别保留默认配置，另加两个命名位置。工作窗按需载入，切换后需重选凭据。
- Alpha.7 新建配置也可复用已有地址，并从用途与完整接口均匹配的本地配置中选择模型。跨用途只填地址。
- Alpha.10 首次进入服务页时在后台读取配置。加载中可以修改其他设置，离开后不抢焦点，关闭后停止后续读取。
- Alpha.10 将 B16 的[选段复制](../specs/features/windows-remote-result-copy.md)延伸到远程识别和翻译。复制范围只取决于结果框，发送前确认保持独立。
- Alpha.10 的[分享配置 U1–U4](../specs/features/windows-sharing-profile.md)沿用远程识别和翻译的冲突保护。
- Alpha.10 在[本机重试](../specs/features/windows-ocr-retry.md)期间保留已有工作。核对取消、超时、空结果与迟到识别。
- Beta 前继续验证系统代理、凭据、DNS 和设备升级。

## Windows 0.10.0-alpha.1 · 建线基线

按[双线流程](windows-branches.md)建立 develop。首轮只处理 Preview 共存、更新渠道和发布预检。完成标准为两条线均可独立构建、错误渠道被拒绝、真机共存与卸载验收通过。后续功能逐项开 PR。进展见[分线记录](windows-changes.md)。

## Windows 0.9.1 · 维护候选

RC.6 修复[输入框返回与遮盖保护 EF1–EF5](../specs/features/windows-field-escape.md)。在导出参数和绘图颜色输入框按 Esc，先回到画布，避免误放弃遮盖。保留以下维护补丁。

RC.5 修复[先松修饰键时的输出和删除 O1–O6](../specs/features/windows-command-key-release.md)问题，保留此前的兼容修复。RC.4 修复[历史图片回放按键 H1–H4](../specs/features/windows-history-replay-keys.md)误触发快存、复制或贴图的问题，包含 RC.3 的[重做丢弃标注修改 H1–H4](../specs/features/windows-annotation-redo.md)、RC.2 的[色卡与贴图方向保护 L1–L4](../specs/features/windows-pin-card-protection.md)和 RC.1 的[标注焦点修复 A1–A4](../specs/features/windows-annotation-delete.md)。新包的 Windows 11 交互、安装、升级与回退待验。0.9.0 仍是公开正式版。

## Windows 0.9.0 · 正式版

[Windows 0.9.0](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0) 是原生 Windows 线首个正式版。它沿用 RC.14 的功能和数据格式。见[安装与升级](https://github.com/KnowSky404/Pinora/wiki/Installation)、[变更记录](windows-changes.md)和[构建与验证](https://github.com/KnowSky404/Pinora/wiki/Windows-090)。

维护线后续兼容修复使用新的补丁版本。后续设备测试和签名工作按[设备清单](verification.md)和[发布规则](windows-release-policy.md)跟进。

### 功能基线 · 0.9.0-rc.14

[下载与发行说明](https://github.com/KnowSky404/Pinora/releases/tag/windows-v0.9.0-rc.14) · [Windows 11 26H2 真机反馈与构建记录](https://github.com/KnowSky404/Pinora/blob/6afff4dfa4d2738789ef0c141aa17de4d1db7b2b/docs/wiki/Windows-RC14.md)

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
