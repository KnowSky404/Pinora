# 当前 SPEC 与功能总表

当前功能对齐范围与设备验收见 [Snipaste 功能对齐规格](snipaste-parity.md)。PR 顺序、依赖和进度见 [Snipaste 功能对齐计划](snipaste-parity-plan.md)。

活动窗口的选择方式与原生验收见 [活动窗口截图](active-window-capture.md)。

最新补齐约定见 [v0.4.0](feature-completion-v040.md)。**代码已实现不等于所有平台已验收**，设备清单与证据分别见 [风险与验收](../risks-and-acceptance.md)、[验证记录](../verification.md)。较新的 SPEC 覆盖较旧的交互，不把历史文本当成互相独立的新需求。

手工测试与缺陷报告统一使用[截图操作流程与手测状态](capture-user-flow.md)中的状态编号。

| 功能                                                                   | 当前实现                                                            | 生效约定                                                                                                                                                                                      |
| ---------------------------------------------------------------------- | ------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| 桌面冻结快照、区域选择、多屏坐标、预算、错误恢复                       | 已实现；设备验收待完成                                              | [Phase 1](phase-1-mvp.md)；后续覆盖单屏/整桌面按钮、截图前隐藏自身及主窗预览                                                                                                                  |
| 主窗口导航、两组快捷键、托盘、基础设置                                 | 已实现                                                              | [桌面体验](desktop-experience.md)、[近期图片](capture-workflow-recent-images.md)                                                                                                              |
| 近期图片自动暂存、单项/全部清理、安全迁移及恢复默认                    | 已实现                                                              | [近期图片](capture-workflow-recent-images.md)、[设置和生命周期](capture-settings-and-cleanup.md)                                                                                              |
| 松手后调整选区、键盘、蒙版、原位工具栏、可见桌面采集                   | 已实现                                                              | [截图流程](capture-user-flow.md)、[贴图交互](capture-polish.md)、[v0.3.2](pin-rendering-toolbar-v032.md)                                                                                      |
| 捕获设备复用、入口反馈、窗口握手及版本升级                             | 已实现；设备响应和覆盖升级待验收                                    | [设备复用](capture-device-reuse.md)、[启动](capture-startup-v023.md)、[按钮入口](button-capture-entry.md)、[桌面打磨](desktop-polish-v0.2.0.md)、[画质与升级](capture-quality-annotations.md) |
| 同源 PNG/向量编辑、文字、直线/箭头、方框、椭圆、马赛克/模糊、undo/redo | 已实现                                                              | [统一编辑](capture-editor-unification.md)、[v0.4.0](feature-completion-v040.md)                                                                                                               |
| 单保存按钮、PNG/JPG 设置、完成复制、透明像素保护                       | 已实现；系统剪贴板/对话框待设备验收                                 | [统一编辑](capture-editor-unification.md)、[v0.3.2](pin-rendering-toolbar-v032.md)                                                                                                            |
| 多贴图、拖动/缩放、双击空白关闭、中心提示、四向栏                      | 已实现                                                              | [v0.3.2](pin-rendering-toolbar-v032.md)                                                                                                                                                       |
| 贴图透明度、工作区/贴图边缘吸附、悬停识别窗口框选                      | 已实现；原生效果待设备验收                                          | [v0.4.0](feature-completion-v040.md)                                                                                                                                                          |
| Windows UI 元素自动选框与父级切换                                      | 已接入；Windows MSAA 快速命中原生效果待设备验收，macOS 保持窗口识别 | [UI 元素自动选框](ui-element-selection.md)                                                                                                                                                    |
| OCR 全文/片段/像素边界、结果编辑及复制                                 | 系统原生离线引擎已接入；实际识别效果待设备验收                      | [v0.4.0](feature-completion-v040.md)                                                                                                                                                          |
| 可选远程 OCR 与图床                                                    | 已接入，需用户配置服务，默认 OCR 为本地系统引擎                     | [远程 OCR](../development.md#远程-ocr)、[图床](../development.md#图床)                                                                                                                        |
| 签名、公证、自动更新                                                   | 未实现；需要证书及分发配置，不属本次基本功能                        | [架构](../architecture.md)                                                                                                                                                                    |
| macOS 可靠锁屏失效、混合 DPI、Spaces、权限及安装升级                   | 仍有平台限制/待设备验收，不能标为全量完成                           | [风险与验收](../risks-and-acceptance.md)                                                                                                                                                      |

旧文档中“无标注/OCR 实现”“两种格式各一按钮”“结果就绪立即释放背景”等段落仅反映相应版本历史；以上链接及 v0.4.0 定义当前实现。未知未来配置版本继续拒绝覆盖，不能凭空推测迁移。截图历史仅恢复扁平图片，不宣称可恢复标注向量。

当前 v0.4.1 修复定义：[截图稳定性、紧凑操作栏与覆盖升级](editor-reliability-v041.md)。

后续 v0.4.2 根据设备日志修正比例校验的依据，见 [原生 WebView 边界](viewport-native-bounds-v042.md)。

- [v0.4.3 文字、打码与 OCR 操作体验](editor-text-redaction-v043.md)

- [截图识别性能与自动保存降级](capture-responsiveness.md)

- [操作栏设计规范](design.md)

- [截图菜单、贴图边框和步骤标记](capture-annotation-pre.md)

- [滚动截图](scroll-capture.md)

- [截图文字工具与翻译](text-tools.md)

- [画笔、形状与文字外观](snipaste-text-appearance.md)
