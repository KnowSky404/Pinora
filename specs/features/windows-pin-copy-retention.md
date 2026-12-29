# Windows · 贴图标注复制与近期图片隔离 v1

基线 3a09b7f（RC.5）。C2 / R3。[已有约定](../../docs/usage.md#本次会话的近期图片)排除从贴图窗口复制的内容。普通复制使用 PinWindows.CopyImage，但在原位标注中复制会转给截图输出，可能加入近期并替换已有加密暂存条目。

| 验收项 | 贴图复制 | 编辑会话 | 近期和暂存 |
| --- | --- | --- | --- |
| P1 复制合成图 | X | X | 0 |
| P2 不留草稿 | X | X | X |
| P3 失败和关闭 | X | X | 0 |
| P4 保留其他输出 | 0 | 0 | X |

- P1 贴图编辑器按钮和 Ctrl+C 共用复制分支，等待现有 CopyImage 写入已渲染的画面，包含待提交标注，不含输入控件。保持编辑器开启，既不应用到原图，也不绕过遮盖。
- P2 贴图编辑复制不得进入截图输出或加载、添加、淘汰、重排近期图片。用合成图片、容量为 1 的已满列表及临时加密暂存核对 Revision、星标和恢复内容均不变。关闭编辑器保留原图。旧记录不自动删除。
- P3 失败后不回退到另一复制路径，可继续编辑并重试。正在写入时关闭编辑器须取消同一令牌，避免迟到复制。
- P4 新截图和白板仍按用户选择记入近期。贴图的另存、快存、OCR、扫码和上传保持原路径。应用贴图不触发复制。保留当前设置与文件格式。

High Priestess 从用户约定与两条输出路径识别偏差。Magician 在 pinora-transport / task/pin-copy-route 独占 PinEditing.cs 与现有 CanvasInputTests.cs。Chariot 在 pinora-settings / task/pin-copy-lifetime 只新增 PinCopyLifetimeTests.cs 负责 P3、P4 路由。Emperor 在 pinora-pin-privacy / fix/pin-copy-retention 负责真实近期及加密暂存回归、集成、版本与文档。各自提交，依赖既有 CopyImage 和 CopyCommand 接口，若不能并行由 Emperor 依次接续。Justice 只读复核最终本地和远端差异。
